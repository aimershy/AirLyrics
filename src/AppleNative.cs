using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    internal sealed partial class Sources
    {
        readonly AppleWordCache wordCache,lineCache;
        readonly object cacheGate=new object();
        volatile bool cacheEnabled=true;

        // The overlay orders changes to this setting and runs disk work off the UI thread.
        internal void SetWordCache(bool enabled)
        {
            lock(cacheGate) {
                storeGeneration++;
                storeRevision++;
                cacheEnabled=enabled;
                if(!enabled) {
                    wordCache?.Clear();
                    lineCache?.Clear();
                }
            }
        }

        // Notifications are hints only. The overlay coalesces them and continues its
        // low-frequency checks when the directory is missing or the buffer overflows.
        internal FileSystemWatcher WatchApple(Action changed)
        {
            FileSystemWatcher watcher=null;
            try {
                if(!Directory.Exists(cacheRoot) || File.GetAttributes(cacheRoot).HasFlag(FileAttributes.ReparsePoint))
                    return null;
                watcher=new FileSystemWatcher(cacheRoot,"*lyrics*.json") {
                    IncludeSubdirectories=true,
                    NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size
                };
                watcher.Created+=(s,e)=>changed();
                watcher.Changed+=(s,e)=>changed();
                watcher.Renamed+=(s,e)=>changed();
                watcher.Error+=(s,e)=>changed();
                watcher.EnableRaisingEvents=true;
                return watcher;
            } catch { watcher?.Dispose();return null; }
        }

        // One request per recording, never shared across a skip. A catalog result
        // supplies IDs only. It cannot create a transcript or certify a duration-only hit.
        internal sealed class NativeLookup
        {
            internal readonly string PreviousId;
            internal readonly bool Online;
            internal Func<Track,string,CancellationToken,Task<string>> Search=SearchCatalog;
            internal Func<Track,bool,CancellationToken,Task<MatchResult>> Fallback {get;set;}
            internal string[] Ids;
            internal string ExactId;
            internal Lyrics Retained,LastSaved;
            internal string ReadId;
            internal int ReadRevision=-1;
            internal NativeLookup(bool online,string previousId=null) {
                Online=online;PreviousId=previousId;
            }
        }

        static async Task<string> SearchCatalog(Track t,string region,CancellationToken token)
        {
            string url="https://itunes.apple.com/search?country="+region+
                "&entity=song&limit=35&term="+Uri.EscapeDataString(t.Title+" "+t.Artist);
            using var req=new HttpRequestMessage(HttpMethod.Get,url);
            req.Headers.UserAgent.ParseAdd("AirLyrics/1.12");
            using var data=await client.SendAsync(req,token).ConfigureAwait(false);
            data.EnsureSuccessStatusCode();
            return Encoding.UTF8.GetString(await data.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
        }

        static Item[] CatalogRows(string json)
        {
            var rows=new JavaScriptSerializer {MaxJsonLength=1024*1024,RecursionLimit=12}
                .Deserialize<Response>(json)?.results;
            return rows?.Where(x=>x!=null && x.trackId>0 && x.trackTimeMillis>0).ToArray() ?? Array.Empty<Item>();
        }

        internal static string[] CatalogIds(Track t,string json) =>
            MatchCatalog(t,CatalogRows(json),Array.Empty<Item>()).Ids;

        static (string[] Ids,bool Exact) MatchCatalog(Track t,Item[] first,Item[] second)
        {
            string title=Online.Key(t.Title),artist=Online.Key(t.Artist),album=Online.Key(t.Album);
            if(title=="" || artist=="")return (Array.Empty<string>(),false);
            bool SameAlbum(Item x)=>album!="" && Online.Key(x.collectionName)==album;
            bool InTime(Item x)=>t.Duration>0 && Math.Abs(x.trackTimeMillis/1000-t.Duration)<1.6;
            // A compilation can establish a localized artist credit, but never
            // supply the track ID or timing of a different album's recording.
            long Credit(Item[] rows) {
                var ids=rows.Where(x=>x.artistId>0 && Online.Key(x.artistName)==artist &&
                    Online.Key(x.trackName)==title).Select(x=>x.artistId).Distinct().Take(2).ToArray();
                return ids.Length==1 ? ids[0] : 0;
            }
            bool Matches(Item x,Item[] other,long credit) => InTime(x) && Online.Key(x.trackName)==title &&
                (Online.Key(x.artistName)==artist || (SameAlbum(x) && x.artistId>0 &&
                    (x.artistId==credit || other.Any(y=>y.trackId==x.trackId && InTime(y) &&
                        y.artistId==x.artistId && Online.Key(y.artistName)==artist))));
            long firstCredit=Credit(first),secondCredit=Credit(second);
            var hits=first.Where(x=>Matches(x,second,secondCredit))
                .Concat(second.Where(x=>Matches(x,first,firstCredit))).ToArray();
            var exact=hits.Where(SameAlbum).ToArray();
            var ids=(exact.Length>0 ? exact : hits).Select(x=>x.trackId.ToString(CultureInfo.InvariantCulture))
                .Distinct().ToArray();
            return (ids,exact.Length>0);
        }

        internal static async Task<string[]> FindCatalogIds(Track t,NativeLookup request,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if(!request.Online)return Array.Empty<string>();
            async Task<Item[]> Read(string region) {
                try {
                    var json=await request.Search(t,region,token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    return CatalogRows(json);
                } catch {token.ThrowIfCancellationRequested();return Array.Empty<Item>();}
            }
            // The player can show a Chinese title with a Latin artist credit.
            // Match the credit's script first. Send only the same title and artist
            // on the one optional fallback, never album, duration or local IDs.
            bool hk=IsHan(t.Artist);
            var first=await Read(hk?"hk":"us").ConfigureAwait(false);
            var match=MatchCatalog(t,first,Array.Empty<Item>());
            if(!match.Exact && !(Online.Key(t.Album)=="" && match.Ids.Length==1) &&
                (hk || IsHan(t.Title) || IsHan(t.Album))) {
                var second=await Read(hk?"us":"hk").ConfigureAwait(false);
                match=MatchCatalog(t,first,second);
            }
            request.ExactId=match.Exact && match.Ids.Length==1 ? match.Ids[0] : null;
            return match.Ids;
        }

        MatchResult Verified(Track t,NativeLookup request,Entry[] choices,string id,CancellationToken token,bool exactRelease=false)
        {
            token.ThrowIfCancellationRequested();
            var native=Richest(choices,choices.FirstOrDefault(e=>e.Song.Id==id))?.Song;
            var match=native==null ? null : new MatchResult(native,Apple,true);
            if(match!=null && request.LastSaved!=native)RememberApple(t,match);
            lock(cacheGate) {
                token.ThrowIfCancellationRequested();
                if(!cacheEnabled || wordCache==null)return match;
                if(request.ReadId!=id || request.ReadRevision!=storeRevision) {
                    request.ReadId=id;
                    request.ReadRevision=storeRevision;
                    var saved=wordCache.Load(id);
                    if(!FitsCatalog(t,saved,id,exactRelease))saved=lineCache.Load(id);
                    request.Retained=FitsCatalog(t,saved,id,exactRelease) ? saved : null;
                }
                if(match!=null && request.LastSaved!=native) {
                    request.LastSaved=native;
                    if(match.WordSync)StoreWords(native);
                    // Retain only the verified, unmodified document. The overlay may
                    // subsequently fill in timings from another provider.
                    else if(request.Retained?.Lines.Any(WordQuality.HasWords)!=true &&
                        FitsCatalog(t,native,id) && lineCache.Save(id,native))storeRevision++;
                }
                if(request.Retained!=null && (match==null ||
                    request.Retained.Lines.Count(WordQuality.HasWords)>match.TimedLines))
                    return new MatchResult(request.Retained,Apple,true);
            }
            return match;
        }

        // A weak local result is eligible only at the original strict duration,
        // never at the wider end-of-vocals window, and is never written to disk.
        MatchResult Tentative(Entry[] choices,Track t,string previousId)
        {
            var strict=choices.Where(e=>Fits(t,e.Song) && e.Song.Id!=previousId).ToArray();
            if(strict.Length==0)return null;
            var title=Online.Key(t.Title);
            var named=strict.Where(e=>title.Length>=3 && e.Fingerprint.Contains(title)).ToArray();
            var start=DateTime.UtcNow.AddSeconds(-Math.Min(t.Position,86400));
            var fresh=strict.Where(e=>Math.Abs((e.Written-start).TotalSeconds)<10 ||
                Math.Abs((DateTime.UtcNow-e.Written).TotalSeconds)<7).ToArray();
            var candidates=named.Length>0 ? named : fresh;
            if(candidates.Length==0 || (candidates.Length>1 && (string.IsNullOrEmpty(candidates[0].Song.Id)
                || candidates.Select(e=>e.Song.Id).Distinct().Count()!=1)))return null;
            var song=Richest(strict,candidates[0]).Song;
            lock(gate)if(long.TryParse(song.Id,out var id) && AppleLinks().ContainsValue(id))return null;
            return new MatchResult(song,Apple);
        }

        internal async Task<MatchResult> Probe(Track t,NativeLookup request,MatchResult reference,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if(t.Duration<=0 || reference?.Source=="本地文件")return null;
            string saved=RememberedId(t);
            var choices=Current(t,token,out bool needsId,request);
            if(saved!=null)return Verified(t,request,choices,saved,token,exactRelease:true);
            // A preloaded file can outlive the player's copy. Only at playback,
            // and only with online search enabled, resolve the catalog number
            // from title + artist. No batch uploads or enumeration of private IDs.
            if(choices.Length==0 && (request.Ids==null ? !request.Online || (!needsId && !HasPrivateLyrics())
                    : request.Ids.Length!=1))return null;

            if(request.Online && request.Ids==null && !string.IsNullOrWhiteSpace(t.Title) &&
                !string.IsNullOrWhiteSpace(t.Artist) && t.Title.Length<=512 && t.Artist.Length<=512) {
                request.Ids=Array.Empty<string>();
                try {
                    var ids=await FindCatalogIds(t,request,token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    request.Ids=ids;
                } catch {token.ThrowIfCancellationRequested();}
                choices=Current(t,token,out _,request);
            }
            if(request.Ids?.Length>0) {
                if(request.Ids.Length==1) {
                    string id=request.Ids[0];
                    var match=Verified(t,request,choices,id,token,exactRelease:request.ExactId==id);
                    token.ThrowIfCancellationRequested();
                    if(match!=null && match.Song==request.Retained && match.Song.Id==id &&
                        long.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out var number) && number>0)
                        PersistLink(t,number);
                    return match;
                }
                // Merely having one of several same-name versions on disk
                // cannot disambiguate them. Require a second timed transcript.
                choices=choices.Where(e=>request.Ids.Contains(e.Song.Id)).ToArray();
                if(choices.Length==0)return null;
            }
            if(reference?.Song!=null && !reference.AppleText) {
                var transcript=MatchTranscript(t,reference.Song.Lines.Select(l=>l.Text).ToArray(),
                    token,request.PreviousId,choices);
                if(transcript!=null && TryAlignment(transcript,reference,out _,out _,out _,out _))
                    return Verified(t,request,choices,transcript.Song.Id,token);
                return null;
            }
            if(request.Ids?.Length>1)return null;
            return Tentative(choices,t,request.PreviousId);
        }

        public MatchResult Recheck(Track t,CancellationToken token) =>
            Probe(t,new NativeLookup(false),null,token).GetAwaiter().GetResult();

        // A report entry has no current playback timeline. Only a verified link
        // or one exact catalog release may identify it. Never run the fallback.
        internal async Task<SavedLyrics> RetryCache(Track t,NativeLookup request,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            int generation=Volatile.Read(ref storeGeneration);
            bool Enabled()=>cacheEnabled && wordCache!=null && generation==Volatile.Read(ref storeGeneration);
            if(!Enabled() || t==null || !(t.Duration>0 && t.Duration<=86400) ||
                string.IsNullOrWhiteSpace(t.Title) || string.IsNullOrWhiteSpace(t.Artist))return SavedLyrics.None;
            t=new Track {Title=t.Title,Artist=t.Artist,Album=t.Album??"",Duration=t.Duration};
            var saved=BatchCache(t,token);
            if(saved!=SavedLyrics.None)return saved;

            // Use a fresh lookup even if the caller reused a request. A previous
            // recording's ID or decrypted data must never carry over to this one.
            var lookup=new NativeLookup(false);
            if(RememberedId(t)==null) {
                if(request?.Online!=true || request.Search==null || t.Title.Length>512 ||
                    t.Artist.Length>512 || Online.Key(t.Album)=="")return SavedLyrics.None;
                if(!HasPrivateLyrics() && Current(t,token,out bool needsId).Length==0 && !needsId)
                    return SavedLyrics.None;
                if(!Enabled())return SavedLyrics.None;
                var query=new Track {Title=t.Title,Artist=t.Artist};
                lookup=new NativeLookup(true) {Search=(_,region,ct)=>request.Search(query,region,ct)};
                lookup.Ids=await FindCatalogIds(t,lookup,token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(lookup.Ids.Length!=1 || lookup.Ids[0]!=lookup.ExactId)return SavedLyrics.None;
            }
            if(!Enabled())return SavedLyrics.None;
            await Probe(t,lookup,null,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            // A displayable match is insufficient if either disk write failed.
            return Enabled() ? BatchCache(t,token) : SavedLyrics.None;
        }

        public async Task<MatchResult> Resolve(Track t,string manual,bool network,bool refresh,
            CancellationToken token,NativeLookup request=null)
        {
            token.ThrowIfCancellationRequested();
            var imported=LoadFile(manual);
            if(imported!=null)return new MatchResult(imported,"本地文件");
            request=request??new NativeLookup(network);
            var native=await Probe(t,request,null,token).ConfigureAwait(false);
            if(native!=null && (native.VerifiedApple || !network))return native;
            var tentative=native;
            if(!network)return new MatchResult(null,"请在 Apple Music 打开歌词，或右键导入 LRC");

            using var fallback=CancellationTokenSource.CreateLinkedTokenSource(token);
            var other=(request.Fallback??External)(t,refresh,fallback.Token);
            try {
                // An unresponsive lyric service must not hold up a newly written
                // Apple file. Only one local probe runs at a time for this request.
                foreach(int delay in new[]{800,1800,3500,5000}) {
                    if(other.IsCompleted || await Task.WhenAny(other,Task.Delay(delay,token)).ConfigureAwait(false)==other)break;
                    token.ThrowIfCancellationRequested();
                    native=await Probe(t,request,null,token).ConfigureAwait(false);
                    if(native?.VerifiedApple==true)return native;
                    tentative=native??tentative;
                }
                var result=await other.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                native=await Probe(t,request,result,token).ConfigureAwait(false);
                if(result?.Song==null)return native??tentative??result;
                return PreferApple(result,native,false,t.Position,out _,out _);
            }
            finally { fallback.Cancel(); }
        }

        internal static bool Complete(MatchResult match) => match?.Source=="本地文件" ||
            (match?.VerifiedApple==true && match.WordSync && !match.Partial);

        internal static MatchResult PreferApple(MatchResult current,MatchResult native,bool auto,
            double position,out double shift,out double scale)
        {
            shift=0;scale=1;
            if(native?.Song==null || native.Source!=Apple || current?.Source=="本地文件")return current;
            if(current?.Song==null)return native;
            if(current.Song==native.Song)return native.VerifiedApple && !current.VerifiedApple ? native : current;
            if(!native.VerifiedApple)return current;
            if(current.Source==Apple && !current.VerifiedApple)return native;
            if(native.WordSync &&
                (!native.Partial || !current.WordSync || current.Source==Apple && native.TimedLines>current.TimedLines)) {
                // A verified native timebase is authoritative even when automatic
                // drift correction is disabled or the other provider uses a different ID.
                if(TryAlignment(native,current,out _,out var donor,out var offset,out var drift,auto)) {
                    shift=offset;scale=1+drift;
                    return AlignedCopy(native,donor,0,1);
                }
                return native;
            }
            if(auto && current.Source!=Apple)
                return CalibrateAgainstApple(current,native,out shift,out scale);
            return StableUpgrade(current,native,position,auto);
        }
    }
}
