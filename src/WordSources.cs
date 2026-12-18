using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    internal sealed partial class Sources
    {
        // Keep only successful raw donors in memory. They must never become
        // standalone lyrics or accumulate calibration on a subsequent play.
        readonly Dictionary<string,MatchResult> donors=new Dictionary<string,MatchResult>();

        internal static (string Title,string Artist) LocalName(string json,Track track,string appleId)
        {
            var response=new JavaScriptSerializer {MaxJsonLength=1024*1024,RecursionLimit=12}
                .Deserialize<Response>(json);
            var item=response?.results?.FirstOrDefault(s=>s!=null && s.trackId>0 &&
                s.trackId.ToString(CultureInfo.InvariantCulture)==appleId &&
                Math.Abs(s.trackTimeMillis/1000-track.Duration)<1.6 &&
                !string.IsNullOrWhiteSpace(s.trackName) && !string.IsNullOrWhiteSpace(s.artistName) &&
                s.trackName.Length<=512 && s.artistName.Length<=512);
            return item==null ? (track.Title,track.Artist) : (item.trackName,item.artistName);
        }

        static async Task<(string Title,string Artist)> SearchName(Track t,MatchResult current,CancellationToken token)
        {
            // A transliterated artist or localized song title can miss every Chinese
            // provider. Check the public search response against the Apple ID locally.
            if(current.Source==Apple && !string.IsNullOrEmpty(current.Song.Id) &&
                (!IsHan(t.Title) || !IsHan(t.Artist)) && current.Song.Lines.Count(l=>IsHan(l.Text))>=3) {
                try {
                    string url="https://itunes.apple.com/search?country=hk&entity=song&limit=20&term="+
                        Uri.EscapeDataString(t.Title+" "+t.Artist);
                    using var reply=await client.GetAsync(url,token).ConfigureAwait(false);
                    reply.EnsureSuccessStatusCode();
                    string json=Encoding.UTF8.GetString(await reply.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
                    return LocalName(json,t,current.Song.Id);
                } catch {token.ThrowIfCancellationRequested();}
            }
            return (t.Title,t.Artist);
        }

        public async Task<MatchResult> AddWords(Track t,MatchResult current,bool refresh,CancellationToken token,
            bool fitDrift=true)
        {
            token.ThrowIfCancellationRequested();
            if(!NeedsWords(current) || string.IsNullOrWhiteSpace(t.Title) || string.IsNullOrWhiteSpace(t.Artist)
                || t.Title.Length>512 || t.Artist.Length>512)return current;
            string key=CacheKey(t);
            MatchResult cached=null;
            if(!refresh && t.Duration>0)lock(gate)donors.TryGetValue(key,out cached);
            if(cached!=null) {
                var restored=AttachWords(current,cached,fitDrift);
                if(restored!=current)return restored;
            }

            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(18));
            var ct=deadline.Token;
            try {
                var (title,artist)=await SearchName(t,current,ct).ConfigureAwait(false);
                title=CloudLyrics.Simplify(title);artist=CloudLyrics.Simplify(artist);
                var providers=new List<(string Source,Func<Task<Lyrics>> Read)>();
                void AddKugou()=>providers.Add(("酷狗音乐",()=>KugouWords.FindAsync(client,title,artist,t.Duration,ct)));
                bool chinese=IsHan(title) || IsHan(artist);
                if(chinese)AddKugou();
                if(current.Source!="网易云音乐")providers.Add(("网易云音乐",async ()=>Lyrics.ParseLrc(
                    await CloudLyrics.FindWordsAsync(title,artist,t.Album,t.Duration,ct).ConfigureAwait(false))));
                providers.Add(("AMLL",()=>AmllWords.FindAsync(title,artist,ct)));
                if(!chinese)AddKugou();
                foreach(var source in providers) {
                    ct.ThrowIfCancellationRequested();
                    try {
                        var raw=new MatchResult(await source.Read().ConfigureAwait(false),source.Source);
                        ct.ThrowIfCancellationRequested();
                        var better=AttachWords(current,raw,fitDrift);
                        if(better==current)continue;
                        ct.ThrowIfCancellationRequested();
                        if(t.Duration>0)lock(gate) {
                            if(donors.Count>=60)donors.Clear();
                            donors[key]=raw;
                        }
                        return better;
                    }
                    catch {ct.ThrowIfCancellationRequested();} // Try the next independent provider.
                }
            } catch(OperationCanceledException) {token.ThrowIfCancellationRequested();}
            return current;
        }
    }
}
