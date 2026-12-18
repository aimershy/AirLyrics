using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    internal sealed class Preferences
    {
        public string Locale = "zh-CN";
        public int Size = 34, Theme = 0;
        public double Spacing = 2;
        public string FontName = "";
        public double LineGap = 8;
        public double GlobalAdvance = 0;
        public bool AutoSync = true;
        public bool AutoLoadApple = true;
        public bool LockOnStart = false, Second = true, OnlineEnabled = true, Panel = false, Highlight = true, Translation = true;
        public double? Left, Top;
        public Dictionary<string, double> Adjustments = new Dictionary<string, double>();
        public Dictionary<string, string> LocalFiles = new Dictionary<string, string>();
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AirLyrics");
        static readonly string FileName = Path.Combine(Folder, "settings.json");
        public static string Hash(string key)
        {
            using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-", "").Substring(0, 32);
        }
        public static Preferences Load()
        {
            try {
                var p = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(FileName));
                if(p.Adjustments == null || p.LocalFiles == null) return new Preferences();
                p.Size = Math.Min(60, Math.Max(18, p.Size));
                p.Spacing = double.IsNaN(p.Spacing) ? 2 : Math.Max(0, Math.Min(8, Math.Round(p.Spacing*2)/2));
                if(string.IsNullOrWhiteSpace(p.FontName) || p.FontName.Length>255) p.FontName="";
                p.LineGap = double.IsNaN(p.LineGap) ? 8 : Math.Max(0,Math.Min(48,Math.Round(p.LineGap)));
                p.GlobalAdvance = double.IsNaN(p.GlobalAdvance) ? 0 : Math.Max(-20,Math.Min(20,Math.Round(p.GlobalAdvance,2)));
                if (p.Theme < 0 || p.Theme >= Palette.Count) p.Theme = 0;
                if (Array.IndexOf(Language.Codes,p.Locale)<0) p.Locale="zh-CN";
                return p;
            } catch { return new Preferences(); }
        }
        public bool Save()
        {
            try {
                Directory.CreateDirectory(Folder);
                var tmp = FileName + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
                if (File.Exists(FileName)) File.Replace(tmp, FileName, null);
                else File.Move(tmp, FileName);
                return true;
            } catch { return false; }
        }
    }

    internal sealed class MatchResult
    {
        public Lyrics Song;
        public string Source;
        public readonly int TimedLines;
        public bool WordSync => TimedLines>0;
        public MatchResult(Lyrics song, string source) {
            Song=song; Source=source;
            TimedLines=song?.Lines.Count(x=>x.Words.Count>0)??0;
        }
        public string Detail => Song == null ? Source : Source + (WordSync ? "  ·  逐字时间" : "  ·  估算扫色");
        public string Label(bool highlight,string locale="zh-CN") {
            string src=Language.Text(Source,locale);
            return Song==null ? src : src+"  ·  "+Language.Text(!highlight ? "高亮已关" : WordSync ? "逐字时间" : "估算扫色",locale);
        }
    }

    internal sealed class Sources
    {
        const string Apple = "Apple Music";
        class Entry {
            public Lyrics Song; public DateTime Written; public long Size; public string Fingerprint;
        }
        readonly Dictionary<string,Entry> index = new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,(DateTime Written,long Size,string Id)> olderIds =
            new Dictionary<string,(DateTime,long,string)>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,MatchResult> known = new Dictionary<string,MatchResult>();
        // A different master may share all three credits. Use the player's duration, not
        // Lyrics.Duration, which for LRC usually ends at the last sung syllable.
        internal static string CacheKey(Track t) => t.Key + "\n" +
            Math.Round(t.Duration * 1000).ToString(System.Globalization.CultureInfo.InvariantCulture);
        readonly string cacheRoot, linksFile;
        readonly int recentLimit;
        Dictionary<string,long> appleLinks;
        const int MaxLinks = 8192;
        readonly object gate = new object();
        static readonly HttpClient client = new HttpClient(new HttpClientHandler {
            UseCookies = false, AllowAutoRedirect = false, SslProtocols = SslProtocols.Tls12,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { MaxResponseContentBufferSize = 1024 * 1024, Timeout = TimeSpan.FromSeconds(4) };

        internal Sources() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Packages\AppleInc.AppleMusicWin_nzyj5cx40ttqa\AC\INetCache"),
            Path.Combine(Preferences.Folder,"apple-ids.json")) {}

        internal Sources(string cacheRoot, string linksFile, int recentLimit=500)
        {
            this.cacheRoot=cacheRoot;
            this.linksFile=linksFile;
            this.recentLimit=recentLimit;
        }

        // The persistent index contains only hashed recording keys and numeric Apple IDs.
        // The lyrics themselves must still be present in Apple's cache on every lookup.
        Dictionary<string,long> AppleLinks()
        {
            if(appleLinks!=null)return appleLinks;
            appleLinks=new Dictionary<string,long>();
            try {
                var file=new FileInfo(linksFile);
                if(!file.Exists || file.Length>1024*1024 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    return appleLinks;
                var data=new JavaScriptSerializer { RecursionLimit=4 }
                    .Deserialize<Dictionary<string,long>>(File.ReadAllText(linksFile));
                if(data!=null)foreach(var pair in data.Take(MaxLinks))
                    if(pair.Value>0 && Regex.IsMatch(pair.Key,@"\A[0-9A-F]{32}\z"))
                        appleLinks[pair.Key]=pair.Value;
            }
            catch { /* A missing or damaged index must not prevent a normal search. */ }
            return appleLinks;
        }

        static bool Fits(Track t,Lyrics song) =>
            t!=null && t.Duration>0 && song!=null && song.Duration>0 && Math.Abs(song.Duration-t.Duration)<1.35;

        // Apple sometimes uses the end of the last sung line for TTML duration.
        // Only corroborated text or a verified catalog link may use this window.
        static bool FitsVerified(Track t,Lyrics song)
        {
            if(Fits(t,song))return true;
            if(t==null || song==null || t.Duration<=0 || song.Duration<=0 || song.Lines.Count==0)return false;
            double tail=t.Duration-song.Duration;
            return tail>0 && tail<=Math.Min(90,t.Duration*.35) &&
                Math.Abs(song.Lines.Max(l=>l.End)-song.Duration)<1.35;
        }

        string RememberedId(Track t)
        {
            lock(gate) return AppleLinks().TryGetValue(Preferences.Hash(CacheKey(t)),out var saved)
                ? saved.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        }

        // Called explicitly only after the caller has corroborated this association.
        // A hit based on recency alone in Local() never records anything by itself.
        internal void RememberApple(Track t, MatchResult match)
        {
            if(match?.Source!=Apple || !FitsVerified(t,match.Song) || string.IsNullOrWhiteSpace(t.Title) ||
                !long.TryParse(match.Song.Id,System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,out long id) || id<=0 ||
                match.Song.Id!=id.ToString(System.Globalization.CultureInfo.InvariantCulture))return;
            lock(gate) {
                if(!index.Any(item=>item.Value.Song==match.Song && FitsVerified(t,item.Value.Song) &&
                    File.Exists(item.Key)))return;
                string key=Preferences.Hash(CacheKey(t));
                var links=AppleLinks();
                if(links.TryGetValue(key,out var prior) && prior==id)return;
                var updated=new Dictionary<string,long>(links) { [key]=id };
                if(updated.Count>MaxLinks)updated.Remove(links.Keys.First());
                string temp=linksFile+"."+Guid.NewGuid().ToString("N")+".tmp";
                try {
                    Directory.CreateDirectory(Path.GetDirectoryName(linksFile));
                    File.WriteAllText(temp,new JavaScriptSerializer().Serialize(updated),new UTF8Encoding(false));
                    if(File.Exists(linksFile))File.Replace(temp,linksFile,null);
                    else File.Move(temp,linksFile);
                    appleLinks=updated;
                }
                catch { /* The verified in-memory result remains usable without disk access. */ }
                finally { try { if(File.Exists(temp))File.Delete(temp); } catch {} }
            }
        }

        public static Lyrics LoadFile(string file)
        {
            if (string.IsNullOrWhiteSpace(file)) return null;
            try {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if(ext != ".lrc" && ext != ".ttml") return null;
                if(new FileInfo(file).Length > 4*1024*1024) return null;
                string text;
                try { text = File.ReadAllText(file, new UTF8Encoding(false,true)); }
                catch (DecoderFallbackException) { text = File.ReadAllText(file, Encoding.GetEncoding(936)); }
                return ext == ".lrc" ? Lyrics.ParseLrc(text) : Lyrics.ParseTtml(text);
            } catch { return null; }
        }

        static IEnumerable<FileInfo> Files(string directory)
        {
            var folder = new DirectoryInfo(directory);
            DirectoryInfo[] dirs;
            FileInfo[] files;
            try {
                if(!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) yield break;
                files = folder.GetFiles("syllable-lyrics*.json").Concat(folder.GetFiles("ttmlLyrics*.json")).ToArray();
                dirs = folder.GetDirectories();
            } catch { yield break; }
            foreach(var item in files)
                if(!item.Attributes.HasFlag(FileAttributes.ReparsePoint)) yield return item;
            foreach(var d in dirs) foreach(var item in Files(d.FullName)) yield return item;
        }

        Entry[] Current(Track t, CancellationToken token,bool forPanel=false)
        {
            lock(gate) {
                token.ThrowIfCancellationRequested();
                // Never read unrelated HTTP cache entries. Bound work for very large libraries.
                string saved=RememberedId(t),wanted=saved;
                var files = Files(cacheRoot).Where(f => f.Length > 10 && f.Length < 4194304)
                    .OrderByDescending(f=>f.LastWriteTimeUtc).ToArray();
                var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int olderBudget=500;
                for(int i=0;i<files.Length;i++) {
                    token.ThrowIfCancellationRequested();
                    var file=files[i];
                    // Only a confirmed link warrants looking past the ordinary recent-file
                    // window. Skip unrelated old IDs on subsequent scans of the same files.
                    bool older=i>=recentLimit;
                    if(older && wanted==null)break;
                    if(older && olderIds.TryGetValue(file.FullName,out var seen) && seen.Id!=wanted &&
                        seen.Written==file.LastWriteTimeUtc && seen.Size==file.Length)continue;
                    try {
                        if(!index.TryGetValue(file.FullName,out var entry) ||
                            entry.Written!=file.LastWriteTimeUtc || entry.Size!=file.Length) {
                            if(older && olderBudget--<=0)break;
                            using var reader = new StreamReader(new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete), Encoding.UTF8);
                            var song=Lyrics.ParseApple(reader.ReadToEnd());
                            if(older)olderIds[file.FullName]=(file.LastWriteTimeUtc,file.Length,song?.Id);
                            if(song==null || (older && song.Id!=wanted))continue;
                            entry=index[file.FullName]=new Entry { Song=song, Written=file.LastWriteTimeUtc,Size=file.Length,
                                Fingerprint=Online.Key(string.Join(" ",song.Lines.Select(l=>l.Text))) };
                        }
                        if(older && entry.Song.Id!=wanted)continue;
                        live.Add(file.FullName);
                        if(entry.Song.Id==wanted && FitsVerified(t,entry.Song))wanted=null;
                    }
                    catch { /* Apple may still be writing. Try again at the next scan. */ }
                }
                foreach(var key in index.Keys.Where(k=>!live.Contains(k)).ToArray())index.Remove(key);
                if(olderIds.Count>files.Length+500)olderIds.Clear();
                return index.Values.Where(e => Fits(t,e.Song) ||
                    ((forPanel || (saved!=null && e.Song.Id==saved)) && FitsVerified(t,e.Song)))
                    .OrderBy(e=>Math.Abs(e.Song.Duration-t.Duration)).ThenByDescending(e=>e.Written).ToArray();
            }
        }

        static Entry Richest(Entry[] choices,Entry e)
        {
            if(e==null || string.IsNullOrEmpty(e.Song.Id))return e;
            return choices.Where(c=>c.Song.Id==e.Song.Id)
                .OrderByDescending(c=>c.Song.Lines.Count(x=>x.Words.Count>0))
                .ThenByDescending(c=>c.Written).FirstOrDefault()??e;
        }

        Entry Local(Entry[] choices, Track t)
        {
            if (choices.Length == 0) return null;
            string saved=RememberedId(t);
            if(saved!=null) {
                var verified=choices.FirstOrDefault(e=>e.Song.Id==saved && FitsVerified(t,e.Song));
                if(verified!=null)return Richest(choices,verified);
            }
            string key = Online.Key(t.Title);
            var estimated = DateTime.UtcNow.AddSeconds(-Math.Min(t.Position,86400));
            var recent = choices.Where(e => Math.Abs((e.Written-estimated).TotalSeconds) < 12 ||
                (DateTime.UtcNow-e.Written).TotalSeconds < 9).ToList();
            if (saved==null && recent.Count == 1) return Richest(choices,recent[0]);
            if (key.Length >= 3) {
                var candidates = choices.Where(e=>e.Fingerprint.Contains(key)).ToList();
                if(candidates.Count == 1 || (candidates.Count>1 && candidates[0].Song.Id.Length>0 &&
                    candidates.Select(x=>x.Song.Id).Distinct().Count()==1)) return Richest(choices,candidates[0]);
            }
            return null;
        }

        sealed class Response { public Item[] results { get; set; } }
        sealed class Item {
            public long trackId { get; set; }
            public string trackName { get; set; }
            public string artistName { get; set; }
            public string collectionName { get; set; }
            public double trackTimeMillis { get; set; }
        }
        static async Task<Entry> CheckApple(Entry[] choices, Track t, CancellationToken token)
        {
            if(choices.Length == 0 || t.Title.Length > 512) return null;
            bool cn = Regex.IsMatch(t.Title,@"[\u3400-\u9fff]");
            string term = cn ? t.Title : (t.Title + " " + t.Artist);
            string url = "https://itunes.apple.com/search?country=" + (cn ? "hk" : "us") +
                "&entity=song&limit=25&term=" + Uri.EscapeDataString(term);
            using var req = new HttpRequestMessage(HttpMethod.Get,url);
            req.Headers.UserAgent.ParseAdd("AirLyrics/1.0");
            using var data = await client.SendAsync(req,token);
            data.EnsureSuccessStatusCode();
            var json = Encoding.UTF8.GetString(await data.Content.ReadAsByteArrayAsync());
            var records = new JavaScriptSerializer().Deserialize<Response>(json)?.results;
            if (records == null) return null;
            string name = Online.Key(t.Title), singer = Online.Key(t.Artist), album = Online.Key(t.Album);
            var hits = records.Where(x=> Online.Key(x.trackName)==name && Math.Abs(x.trackTimeMillis/1000-t.Duration)<1.6 &&
                ((singer.Length>0 && Online.Key(x.artistName)==singer) || (album.Length>0 && Online.Key(x.collectionName)==album)));
            foreach(var item in hits) {
                var candidate = choices.FirstOrDefault(c=>c.Song.Id==item.trackId.ToString());
                if(candidate != null) return Richest(choices,candidate);
            }
            return null;
        }

        // A cue points into the normalized, continuous text. This lets one long line
        // match a shorter line followed by more lines, or a word in a joined line.
        sealed class Transcript
        {
            public readonly string Text;
            public readonly List<(int At, double Time, string Key)> Cues = new List<(int,double,string)>();
            public readonly Dictionary<string,string> Translations = new Dictionary<string,string>();
            public int Rows, TimedCharacters;

            public Transcript(Lyrics song, bool includeWords)
            {
                var text = new StringBuilder();
                foreach(var line in song.Lines) {
                    string key = Online.Key(line.Text);
                    if(key.Length==0) continue;
                    int start = text.Length;
                    text.Append(key);
                    Rows++;
                    if(line.Words.Count>0)TimedCharacters+=key.Length;
                    if(line.Translation.Length>0 && !Translations.ContainsKey(key))
                        Translations[key]=line.Translation;
                    Cues.Add((start,line.Words.FirstOrDefault()?.Start ?? line.Start,key));
                    if(!includeWords) continue;
                    int at=0, previous=0;
                    foreach(var word in line.Words) {
                        if(word.Index<=previous || word.Index>=line.Text.Length) continue;
                        at += Online.Key(line.Text.Substring(previous,word.Index-previous)).Length;
                        previous = word.Index;
                        if(at>0 && at<key.Length) Cues.Add((start+at,word.Start,null));
                    }
                }
                Text = text.ToString();
                Cues.Sort((a,b)=>a.Time.CompareTo(b.Time));
            }

            public HashSet<string> Pairs()
            {
                var grams=new HashSet<string>();
                for(int i=1;i<Text.Length;i++)grams.Add(Text.Substring(i-1,2));
                return grams;
            }

            public List<(double Time, double Delta)> Differences(Transcript other)
            {
                var differences=new List<(double Time, double Delta)>();
                int left=0;
                foreach(var line in Cues) {
                    // Check only nearby occurrences, so a repeated chorus cannot be
                    // attached to a different verse. Discard ambiguous local repeats.
                    while(left<other.Cues.Count && other.Cues[left].Time<line.Time-3) left++;
                    double? offset=null;
                    for(int i=left;i<other.Cues.Count;i++) {
                        var cue=other.Cues[i];
                        if(cue.Time>line.Time+3) break;
                        int n=Math.Min(8,Math.Min(Text.Length-line.At,other.Text.Length-cue.At));
                        if(line.Key!=cue.Key && (n<3 ||
                            string.CompareOrdinal(Text,line.At,other.Text,cue.At,n)!=0)) continue;
                        double delta=line.Time-cue.Time;
                        if(offset.HasValue && Math.Abs(offset.Value-delta)>.05) { offset=null; break; }
                        offset=delta;
                    }
                    if(offset.HasValue) differences.Add((line.Time-offset.Value,offset.Value));
                }
                differences.Sort((a,b)=>a.Time.CompareTo(b.Time));
                return differences;
            }
        }

        static double Median(IEnumerable<double> values)
        {
            var sorted=values.OrderBy(x=>x).ToArray();
            return (sorted[(sorted.Length-1)/2]+sorted[sorted.Length/2])/2;
        }

        // Map the candidate's time t to the reference clock as t + offset + drift*t.
        // A different cut of a song can match the text without sharing its timeline.
        static bool TryAlignment(MatchResult reference, MatchResult candidate,
            out Transcript before, out Transcript after, out double offset, out double drift, bool fitDrift=true)
        {
            before=after=null;
            offset=drift=0;
            if(reference.Song.Lines.Sum(l=>l.Text.Length)>20000 || candidate.Song.Lines.Sum(l=>l.Text.Length)>20000)
                return false;
            before=new Transcript(reference.Song,false);
            after=new Transcript(candidate.Song,true);
            var a=before.Pairs();
            var b=after.Pairs();
            int shorter=Math.Min(a.Count,b.Count), longer=Math.Max(a.Count,b.Count);
            a.IntersectWith(b);
            if(shorter<3 || a.Count<shorter*.62 || a.Count<longer*.45)return false;

            var points=before.Differences(after);
            int count=points.Count, rows=Math.Min(before.Rows,after.Rows);
            if(count<Math.Min(3,rows) || count<rows*.35 || (count==1 && before.Text!=after.Text))
                return false;
            double median=Median(points.Select(p=>p.Delta));
            double span=points[count-1].Time-points[0].Time;
            if(fitDrift && count>=6 && span>=40) {
                // Median pairwise slope over widely separated anchors. Bound the cost
                // even for transcripts with thousands of lines; score on every match.
                int n=Math.Min(count,40);
                var sample=Enumerable.Range(0,n).Select(i=>points[i*(count-1)/(n-1)]).ToArray();
                double slope=Median(from p in sample from q in sample
                    where q.Time-p.Time>=span*.3 select (q.Delta-p.Delta)/(q.Time-p.Time));
                if(Math.Abs(slope)*span>=.20) {
                    double intercept=Median(points.Select(p=>p.Delta-slope*p.Time));
                    var errors=points.Select(p=>Math.Abs(p.Delta-intercept-slope*p.Time)).ToArray();
                    double typical=Median(errors);
                    double fixedError=Median(points.Select(p=>Math.Abs(p.Delta-median)));
                    if(typical<=.12 && typical<fixedError*.65 && errors.Count(e=>e<=.25)>=count*.80) {
                        if(Math.Abs(slope)>.015)return false;
                        offset=intercept;
                        drift=slope;
                        return true;
                    }
                }
            }
            int consistent=points.Count(p=>Math.Abs(p.Delta-median)<=.35);
            if(consistent<count*.70 || consistent<Math.Min(3,rows))return false;
            if(Math.Abs(median)>=.10)offset=median;
            return true;
        }

        static MatchResult AlignedCopy(MatchResult data, Transcript donor, double offset, double scale)
        {
            // The accepted slope is close to one, so starts, ends and rests stay ordered.
            double Move(double time)=>Math.Max(0,time*scale+offset);
            var aligned=new Lyrics { Id=data.Song.Id,Duration=Move(data.Song.Duration) };
            foreach(var line in data.Song.Lines) {
                var copy=new Line { Start=Move(line.Start), End=Move(line.End),
                    Text=line.Text, Translation=line.Translation };
                if(copy.Translation=="" && donor.Translations.Count>0 &&
                    donor.Translations.TryGetValue(Online.Key(copy.Text),out var translation))
                    copy.Translation=translation;
                foreach(var w in line.Words) copy.Words.Add(new Word {
                    Index=w.Index,Length=w.Length,Start=Move(w.Start),End=Move(w.End)
                });
                aligned.Lines.Add(copy);
            }
            return new MatchResult(aligned,data.Source);
        }

        internal static MatchResult CalibrateAgainstApple(MatchResult current, MatchResult native) =>
            CalibrateAgainstApple(current,native,out _,out _);

        internal static MatchResult CalibrateAgainstApple(MatchResult current, MatchResult native,
            out double shift, out double scale)
        {
            shift=0; scale=1;
            if(current?.Song==null || native?.Song==null || native.Source!=Apple ||
                current.Source==Apple || current.Source=="本地文件")return current;
            if(!TryAlignment(native,current,out var apple,out var online,out double offset,out double drift))
                return current;
            shift=offset; scale=1+drift;
            if(!current.WordSync && native.WordSync)
                return AlignedCopy(native,online,0,1);
            if(shift==0 && drift==0)return current;
            // Preserve the network transcript's word coverage even when the native
            // cache contains only line stamps or incomplete word annotations.
            return AlignedCopy(current,apple,shift,scale);
        }

        internal static MatchResult StableUpgrade(MatchResult current, MatchResult next) =>
            StableUpgrade(current,next,double.PositiveInfinity);

        internal static MatchResult StableUpgrade(MatchResult current, MatchResult next, double position, bool fitDrift=true)
        {
            if(next?.Song==null || current==next || current?.Source=="本地文件")return current;
            if(current?.Song==null)return next;
            if(!next.WordSync && (current.WordSync || current.Source==Apple || next.Source!=Apple))return current;
            if(current.WordSync && (current.Source==Apple || next.Source!=Apple))return current;
            if(!TryAlignment(current,next,out var before,out var after,out double shift,out double drift,fitDrift))
                return current;
            if(current.WordSync && after.TimedCharacters < before.TimedCharacters*.85)return current;
            // Before either source has displayed its first lyric, prefer Apple's own
            // timing over an estimated external line clock. Keep all verification above.
            if(next.Source==Apple && next.WordSync && !current.WordSync && current.Source!=Apple &&
                position>=0 && position<before.Cues[0].Time && position<after.Cues[0].Time)
                shift=drift=0;
            return AlignedCopy(next,before,shift,1+drift);
        }

        internal static MatchResult MergeWords(MatchResult original,Lyrics timed) =>
            original?.Song==null || timed==null ? original :
                StableUpgrade(original,new MatchResult(timed,"网易云音乐"));

        public async Task<MatchResult> AddWords(Track track,MatchResult current,bool refresh,CancellationToken token,bool fitDrift=true)
        {
            if(current?.Song==null || current.WordSync || current.Source=="本地文件" || current.Source=="网易云音乐")
                return current;
            string key=CacheKey(track);
            MatchResult cached=null;
            if(!refresh && track.Duration>0) lock(gate) known.TryGetValue(key,out cached);
            if(cached?.WordSync==true)return StableUpgrade(current,cached,double.PositiveInfinity,fitDrift);
            try {
                var extra=await CloudLyrics.FindWordsAsync(track.Title,track.Artist,track.Album,track.Duration,token);
                token.ThrowIfCancellationRequested();
                var raw=new MatchResult(Lyrics.ParseLrc(extra),"网易云音乐");
                var better=StableUpgrade(current,raw,double.PositiveInfinity,fitDrift);
                if(better!=current && track.Duration>0) lock(gate) {
                    if(known.Count>=60)known.Clear();
                    known[key]=raw; // A correction belongs to this comparison, never to the cache.
                }
                return better;
            }
            catch { token.ThrowIfCancellationRequested();return current; }
        }

        // UIA row names may contain time labels. Confirm several independent
        // phrases in the existing cache, without relying on translated titles.
        internal MatchResult MatchPanel(Track t,string[] rows,CancellationToken token,string previousId=null)
        {
            if(rows==null || rows.Length<3 || t.Duration<=0)return null;
            var visible=rows.Where(r=>!string.IsNullOrWhiteSpace(r)).Select(Online.Key)
                .Where(r=>r.Length>=4).Distinct().Take(16).ToArray();
            if(visible.Length<3)return null;
            var choices=Current(t,token,true);
            Entry found=null;
            foreach(var entry in choices) {
                token.ThrowIfCancellationRequested();
                if(string.IsNullOrEmpty(entry.Song.Id))continue;
                var lines=entry.Song.Lines.Select(l=>Online.Key(l.Text)).Where(s=>s.Length>=4).ToArray();
                var matches=new HashSet<string>();
                int next=0;
                foreach(var row in visible) {
                    int at=Array.FindIndex(lines,next,line=>row.Contains(line));
                    if(at<0)continue;
                    matches.Add(lines[at]);
                    next=at+1;
                }
                if(matches.Count<3 || matches.Sum(x=>x.Length)<14)continue;
                if(!Fits(t,entry.Song) && (matches.Count<4 || matches.Count<visible.Length*.65 ||
                    matches.Sum(x=>x.Length)<20))continue;
                if(found!=null && entry.Song.Id!=found.Song.Id)return null;
                found=entry;
            }
            return found==null || found.Song.Id==previousId ? null : new MatchResult(Richest(choices,found).Song,Apple);
        }

        public MatchResult Recheck(Track t,CancellationToken token)
        {
            var found=Local(Current(t,token),t);
            return found==null? null : new MatchResult(found.Song,Apple);
        }
        public async Task<MatchResult> Resolve(Track t, string manual, bool network, bool refresh, CancellationToken token)
        {
            var imported=LoadFile(manual);
            if(imported!=null) return new MatchResult(imported,"本地文件");
            var choices=Current(t,token);
            var best=Local(choices,t);
            if(best!=null) return new MatchResult(best.Song,Apple);
            string key=CacheKey(t);
            if (!refresh && t.Duration>0) lock(gate) if(known.TryGetValue(key, out var saved)) {
                if(saved.Source!=Apple && network)return saved;
                if(saved.Source==Apple) {
                    var live=choices.FirstOrDefault(e=>e.Song.Id==saved.Song.Id);
                    if(live!=null)return new MatchResult(Richest(choices,live).Song,Apple);
                }
            }
            token.ThrowIfCancellationRequested();
            if(!network) return new MatchResult(null, "请在 Apple Music 打开歌词，或右键导入 LRC");
            var errors = 0;
            try { best = await CheckApple(choices,t,token); }
            catch { token.ThrowIfCancellationRequested(); }
            MatchResult result = best == null ? null : new MatchResult(best.Song, Apple);
            if(result == null) {
                // Alternate lyric providers run only after the player's own cache misses.
                bool chinese=Regex.IsMatch(t.Title,@"[\u3400-\u9fff]");
                foreach(bool cloud in new[] { chinese,!chinese }) {
                    token.ThrowIfCancellationRequested();
                    try {
                        string lrc = cloud
                            ? await CloudLyrics.FindAsync(t.Title,t.Artist,t.Album,t.Duration,token)
                            : await Online.FindAsync(t.Title,t.Artist,t.Album,t.Duration,token);
                        var song=Lyrics.ParseLrc(lrc);
                        if(song !=null) { result=new MatchResult(song,cloud ? "网易云音乐" : "AMLL"); break; }
                    }
                    catch { token.ThrowIfCancellationRequested(); errors++; }
                }
            }
            if(result == null) return new MatchResult(null,errors==2 ? "联网失败，右键重试或导入 LRC" : "暂无同步歌词，可打开苹果音乐歌词或右键导入 LRC");
            token.ThrowIfCancellationRequested();
            if(t.Duration>0) lock(gate) {
                if(known.Count>=60) known.Clear();
                known[key]=result;
            }
            return result;
        }
    }
}
