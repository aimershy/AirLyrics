using System;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    // Only use a timed file as a donor for an independently verified transcript.
    internal static class KugouWords
    {
        sealed class Search { public int status {get;set;} public Results data {get;set;} }
        sealed class Results { public Recording[] lists {get;set;} }
        sealed class Recording {
            public string SongName {get;set;} public string SingerName {get;set;} public string FileHash {get;set;}
            public double Duration {get;set;}
        }
        sealed class Matches { public int status {get;set;} public File[] candidates {get;set;} }
        sealed class File {
            public string song {get;set;} public string singer {get;set;} public string id {get;set;} public string accesskey {get;set;}
            public int duration {get;set;}
        }
        sealed class Download { public int status {get;set;} public string content {get;set;} public string fmt {get;set;} }

        static T Parse<T>(string json) => new JavaScriptSerializer {
            MaxJsonLength=1024*1024,RecursionLimit=20
        }.Deserialize<T>(json);

        static string Credit(string s)=>Online.Key(s).Replace("&","");

        internal static string Pick(string json,string title,string artist,double seconds)
        {
            var result=Parse<Search>(json);
            if(result?.status!=1 || result.data?.lists==null || !(seconds>0))return null;
            string name=Online.Key(title),credit=Credit(artist);
            if(name=="" || credit=="")return null;
            // A spatial mix may refer to the same lyric file. Require exact credits
            // on the actual KRC entry below, then check text and timing independently.
            return result.data.lists.Take(30)
                .Where(s=>s!=null && Regex.IsMatch(s.FileHash??"",@"\A[a-fA-F0-9]{32}\z")
                    && Credit(s.SingerName)==credit && Math.Abs(s.Duration-seconds)<=2
                    && Online.Key(Regex.Replace(s.SongName??"",@"\s*[（(]3D环绕版[）)]$",""))==name)
                .OrderByDescending(s=>Online.Key(s.SongName)==name)
                .ThenBy(s=>Math.Abs(s.Duration-seconds))
                .Select(s=>s.FileHash).FirstOrDefault();
        }

        static async Task<string> Read(HttpClient client,string url,CancellationToken token)
        {
            using var response=await client.GetAsync(url,token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }

        internal static async Task<Lyrics> FindAsync(HttpClient client,string title,string artist,double seconds,
            CancellationToken token)
        {
            if(string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist) ||
                title.Length>512 || artist.Length>512 || !(seconds>0))return null;
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(7));
            var ct=limit.Token;
            title=CloudLyrics.Simplify(title);
            artist=CloudLyrics.Simplify(artist);
            string search="https://songsearch.kugou.com/song_search_v2?keyword="+
                Uri.EscapeDataString(artist+" "+title)+"&page=1&pagesize=30&showtype=1";
            string hash=Pick(await Read(client,search,ct).ConfigureAwait(false),title,artist,seconds);
            if(hash==null)return null;
            const string root="https://lyrics.kugou.com/";
            string index=root+"search?ver=1&man=yes&keyword="+Uri.EscapeDataString(artist+" - "+title)+"&hash="+hash;
            var list=Parse<Matches>(await Read(client,index,ct).ConfigureAwait(false));
            if(list?.status!=200 || list.candidates==null)return null;
            var file=list.candidates.Take(10).FirstOrDefault(f=>f!=null &&
                Online.Key(f.song)==Online.Key(title) && Credit(f.singer)==Credit(artist) &&
                Math.Abs(f.duration/1000.0-seconds)<=2 && Regex.IsMatch(f.id??"",@"\A\d{1,20}\z") &&
                !string.IsNullOrWhiteSpace(f.accesskey) && f.accesskey.Length<=256);
            if(file==null)return null;
            // The file-specific ticket comes only from the preceding public search.
            string url=root+"download?ver=1&client=pc&id="+file.id+"&accesskey="+
                Uri.EscapeDataString(file.accesskey)+"&fmt=krc&charset=utf8";
            var response=Parse<Download>(await Read(client,url,ct).ConfigureAwait(false));
            ct.ThrowIfCancellationRequested();
            return response?.status==200 && response.fmt=="krc" ? Krc.Parse(response.content) : null;
        }
    }
}
