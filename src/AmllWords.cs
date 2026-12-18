using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace AirLyrics
{
    // https://amll.dev/reference/http-api/native
    internal static class AmllWords
    {
        const int Limit = 1024 * 1024;
        static readonly HttpClient Client = new HttpClient(new HttpClientHandler {
            AllowAutoRedirect=false, UseCookies=false, UseDefaultCredentials=false,
            SslProtocols=SslProtocols.Tls12,
            AutomaticDecompression=DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { MaxResponseContentBufferSize=Limit };
        static readonly Regex Variant = new Regex(
            @"(?<![a-z])(live|remix|instrumental|karaoke|acoustic|cover|demo|dj)(?![a-z])|现场|現場|演唱会|演唱會|伴奏|翻唱|混音",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex OtherVoice = new Regex(
            @"(?:^|\s)x-(?:translation|roman|romanization|transliteration|bg)(?:\s|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        sealed class Response { public int status { get; set; } public Data data { get; set; } }
        class Item {
            public long id { get; set; }
            public string[] musicNames { get; set; }
            public string[] artistNames { get; set; }
            public string[] albumNames { get; set; }
        }
        sealed class Data : Item {
            public Item[] items { get; set; }
            public string format { get; set; }
            public string lyrics { get; set; }
        }

        static Data Decode(string json)
        {
            if(string.IsNullOrWhiteSpace(json) || json.Length>Limit)return null;
            var result=new JavaScriptSerializer { MaxJsonLength=Limit,RecursionLimit=12 }.Deserialize<Response>(json);
            return result?.status==200 ? result.data : null;
        }

        static bool Matches(Item item,string title,string artist)
        {
            if(item==null || item.id<=0 || item.id>9007199254740991L)return false;
            string name=Online.Key(title), credit=Online.Key(artist);
            if(name.Length==0 || credit.Length==0 ||
                item.musicNames?.Any(v=>Online.Key(v)==name)!=true ||
                item.artistNames?.Any(v=>Online.Key(v)==credit)!=true)return false;
            // A release can expose the studio title as an alias for a live version.
            return Variant.IsMatch(title) || !item.musicNames.Concat(item.albumNames??Array.Empty<string>())
                .Any(v=>v!=null && Variant.IsMatch(v));
        }

        internal static long Pick(string json,string title,string artist) =>
            Decode(json)?.items?.Take(12).FirstOrDefault(i=>Matches(i,title,artist))?.id ?? 0;

        internal static Lyrics Read(string json,long id,string title,string artist)
        {
            var data=Decode(json);
            if(data?.id!=id || data.format!="ttml" || string.IsNullOrWhiteSpace(data.lyrics) ||
                !Matches(data,title,artist))return null;
            var options=new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit,
                XmlResolver=null, MaxCharactersInDocument=Limit };
            try {
                using var reader=XmlReader.Create(new StringReader(data.lyrics.TrimStart('\uFEFF')),options);
                var root=XElement.Load(reader,LoadOptions.PreserveWhitespace);
                // AMLL nests translations and romanizations beside the sung syllables.
                root.Descendants().Where(e=>e.Attributes().Any(a=>
                    (a.Name.LocalName=="role" && OtherVoice.IsMatch(a.Value)) ||
                    (a.Name.LocalName=="ruby" && a.Value=="text"))).Remove();
                var song=Lyrics.ParseTtml(root.ToString(SaveOptions.DisableFormatting));
                if(song==null)return null;
                var real=song.Lines.Where(l=>l.Words.Count>=2 &&
                    l.Words.Last().Start>l.Words[0].Start && l.Words[0].Start>=l.Start-.1);
                return real.Select(l=>l.Words[0].Start).Distinct().Take(3).Count()==3 ? song : null;
            } catch(XmlException) { return null; }
        }

        static async Task<string> Fetch(string path,CancellationToken token)
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,"https://api.amll.dev/v1/lyrics/"+path);
            request.Headers.UserAgent.ParseAdd("AirLyrics/1.0 (Windows)");
            request.Headers.CacheControl=new System.Net.Http.Headers.CacheControlHeaderValue { NoCache=true,NoStore=true };
            using var response=await Client.SendAsync(request,token).ConfigureAwait(false);
            if(!response.IsSuccessStatusCode)return null;
            return Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
        }

        internal static async Task<Lyrics> FindAsync(string title,string artist,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if(string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist) ||
                title.Length>512 || artist.Length>512)return null;
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(6));
            try {
                string query="search?pageSize=12&musicName="+Uri.EscapeDataString(title.Trim())+
                    "&artistName="+Uri.EscapeDataString(artist.Trim());
                long id=Pick(await Fetch(query,deadline.Token).ConfigureAwait(false),title,artist);
                deadline.Token.ThrowIfCancellationRequested();
                if(id==0)return null;
                string path="get?id="+id.ToString(CultureInfo.InvariantCulture);
                var song=Read(await Fetch(path,deadline.Token).ConfigureAwait(false),id,title,artist);
                deadline.Token.ThrowIfCancellationRequested();
                return song;
            }
            catch(Exception e) when (e is HttpRequestException || e is OperationCanceledException ||
                e is ArgumentException || e is InvalidOperationException || e is FormatException || e is OverflowException) {
                token.ThrowIfCancellationRequested();
                return null;
            }
        }
    }
}
