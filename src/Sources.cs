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
            public Lyrics Song; public DateTime Written; public string Fingerprint;
        }
        readonly Dictionary<string,Entry> index = new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,MatchResult> known = new Dictionary<string,MatchResult>();
        // A different master may share all three credits. Use the player's duration, not
        // Lyrics.Duration, which for LRC usually ends at the last sung syllable.
        internal static string CacheKey(Track t) => t.Key + "\n" +
            Math.Round(t.Duration * 1000).ToString(System.Globalization.CultureInfo.InvariantCulture);
        static readonly string Cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Packages\AppleInc.AppleMusicWin_nzyj5cx40ttqa\AC\INetCache");
        readonly object gate = new object();
        static readonly HttpClient client = new HttpClient(new HttpClientHandler {
            UseCookies = false, AllowAutoRedirect = false, SslProtocols = SslProtocols.Tls12,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { MaxResponseContentBufferSize = 1024 * 1024, Timeout = TimeSpan.FromSeconds(4) };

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

        Entry[] Current(Track t, CancellationToken token)
        {
            lock(gate) {
                token.ThrowIfCancellationRequested();
                // Never read unrelated HTTP cache entries. Bound work for very large libraries.
                var recent = Files(Cache).Where(f => f.Length > 10 && f.Length < 4194304)
                    .OrderByDescending(f=>f.LastWriteTimeUtc).Take(500).ToArray();
                var live = new HashSet<string>(recent.Select(f=>f.FullName), StringComparer.OrdinalIgnoreCase);
                foreach (var key in index.Keys.Where(k=>!live.Contains(k)).ToArray()) index.Remove(key);
                foreach(var file in recent) {
                    token.ThrowIfCancellationRequested();
                    try {
                        if(index.TryGetValue(file.FullName, out var old) && old.Written == file.LastWriteTimeUtc) continue;
                        using var reader = new StreamReader(new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete), Encoding.UTF8);
                        var song = Lyrics.ParseApple(reader.ReadToEnd());
                        if(song == null) continue;
                        index[file.FullName] = new Entry { Song=song, Written=file.LastWriteTimeUtc,
                            Fingerprint=Online.Key(string.Join(" ",song.Lines.Select(l=>l.Text))) };
                    }
                    catch { /* Apple may still be writing. Try again at the next scan. */ }
                }
                return index.Values.Where(e => t.Duration > 0 && Math.Abs(e.Song.Duration-t.Duration) < 1.35)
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

        static Entry Local(Entry[] choices, Track t)
        {
            if (choices.Length == 0) return null;
            string key = Online.Key(t.Title);
            var estimated = DateTime.UtcNow.AddSeconds(-Math.Min(t.Position,86400));
            var recent = choices.Where(e => Math.Abs((e.Written-estimated).TotalSeconds) < 12 ||
                (DateTime.UtcNow-e.Written).TotalSeconds < 9).ToList();
            if (recent.Count == 1) return Richest(choices,recent[0]);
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
            if (!refresh && t.Duration>0) lock(gate) if(known.TryGetValue(key, out var saved) && (network || saved.Source==Apple)) return saved;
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
