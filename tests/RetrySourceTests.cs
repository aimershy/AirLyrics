using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    internal static class RetrySourceTests
    {
        const string Id="93200001";
        static readonly Track Song=new Track {
            Title="Retry Fixture",Artist="Test Artist",Album="Test Album",Duration=120
        };

        static void Check(bool ok,string name)
        {
            if(!ok)throw new Exception("Retry source: "+name);
        }

        static string Fixture(bool words)
        {
            string text=words ? "<span begin='4s' end='5s'>Timing</span> "+
                "<span begin='5.15s' end='7s'>probe</span>" : "Timing probe";
            string ttml="<tt><body dur='120s'><p begin='4s' end='7s'>"+text+"</p></body></tt>";
            return new JavaScriptSerializer().Serialize(new { data=new[] {
                new {id=Id,attributes=new {playParams=new {catalogId=Id},ttml}}
            }});
        }

        static string Catalog(string album="Test Album",bool duplicate=false,int ms=120000)
        {
            object Row(long id)=>new {trackId=id,trackName=Song.Title,artistName=Song.Artist,
                collectionName=album,trackTimeMillis=ms};
            return new JavaScriptSerializer().Serialize(new {
                results=duplicate ? new[]{Row(93200001),Row(93200002)} : new[]{Row(93200001)}
            });
        }

        static async Task Exercise(string root)
        {
            var none=CancellationToken.None;
            string apple=Directory.CreateDirectory(Path.Combine(root,"apple")).FullName;
            string file=Path.Combine(apple,"ttmlLyrics-example.json");
            string links=Path.Combine(root,"links.json"),cache=Path.Combine(root,"cache");
            Sources New()=>new Sources(apple,links,words:new AppleWordCache(cache));
            var source=New();
            int queries=0,fallbacks=0;
            bool privateQuery=true;
            Sources.NativeLookup Lookup(bool online=true,string json=null,Action onQuery=null) =>
                new Sources.NativeLookup(online) {
                    Search=(t,region,token)=>{
                        queries++;
                        privateQuery&=t.Title==Song.Title && t.Artist==Song.Artist && t.Album=="" &&
                            t.Duration==0 && t.Position==0 && !t.Playing;
                        onQuery?.Invoke();
                        return Task.FromResult(json??Catalog());
                    },
                    Fallback=(t,refresh,ct)=>{fallbacks++;throw new Exception("Unexpected third-party lookup");}
                };
            Check(await source.RetryCache(Song,Lookup(),none)==SavedLyrics.None && queries==0,
                "no local source, no search");
            File.WriteAllText(file,Fixture(false));
            var noAlbum=new Track {Title=Song.Title,Artist=Song.Artist,Duration=Song.Duration};
            Check(await source.RetryCache(Song,Lookup(false),none)==SavedLyrics.None &&
                await source.RetryCache(noAlbum,Lookup(),none)==SavedLyrics.None && queries==0,
                "no recency guesses, disabled network or album-less queries");
            foreach(var json in new[]{Catalog("Compilation"),Catalog(duplicate:true),Catalog(ms:125000),"{bad"}) {
                var request=Lookup(json:json);
                request.Ids=new[]{Id};request.ExactId=Id;
                Check(await source.RetryCache(Song,request,none)==SavedLyrics.None && !File.Exists(links) &&
                    source.LineCount()==0,"ignore stale IDs and reject a weak or ambiguous release");
            }
            using(var stop=new CancellationTokenSource()) {
                try {
                    await source.RetryCache(Song,Lookup(onQuery:stop.Cancel),stop.Token);
                    throw new Exception("Expected cancellation");
                } catch(OperationCanceledException) when(stop.IsCancellationRequested) {}
            }
            Check(!File.Exists(links) && source.LineCount()==0,"cancelled search is not persisted");
            var interrupted=Lookup(onQuery:()=>{source.SetWordCache(false);source.SetWordCache(true);});
            Check(await source.RetryCache(Song,interrupted,none)==SavedLyrics.None &&
                !File.Exists(links) && source.LineCount()==0,"disable and re-enable invalidates stale results");

            queries=0;
            Check(await source.RetryCache(Song,Lookup(),none)==SavedLyrics.Line && queries==1,
                "exact line original saved while no track is playing");
            File.Delete(file);
            Check(await New().RetryCache(Song,Lookup(),none)==SavedLyrics.Line && queries==1,
                "offline line replay avoids a second search");
            source.SetWordCache(false);
            Check(await source.RetryCache(Song,Lookup(),none)==SavedLyrics.None && queries==1,"cache disabled");
            source.SetWordCache(true);
            File.WriteAllText(file,Fixture(true));
            Check(await New().RetryCache(Song,Lookup(false),none)==SavedLyrics.Word &&
                New().BatchCache(Song,none)==SavedLyrics.Word && queries==1,"known link binds local words offline");

            string blocked=Path.Combine(root,"not-a-folder");
            File.WriteAllText(blocked,"fixture");
            var failed=new Sources(apple,links,words:new AppleWordCache(blocked));
            Check(await failed.RetryCache(Song,Lookup(),none)==SavedLyrics.None && queries==1,
                "a match without a readable saved file is a miss");
            File.Delete(file);
            File.Delete(links);
            var unlinked=New();
            Check(await unlinked.RetryCache(Song,Lookup(false),none)==SavedLyrics.None && queries==1 &&
                await unlinked.RetryCache(Song,Lookup(),none)==SavedLyrics.Word && queries==2 &&
                New().BatchCache(Song,none)==SavedLyrics.Word,"relink encrypted original without live playback");
            Check(privateQuery && fallbacks==0,"title and artist only, no external lyrics");
        }

        internal static void Run()
        {
            string root=Path.Combine(Path.GetTempPath(),"airlyrics-retry-test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try { Exercise(root).GetAwaiter().GetResult(); }
            finally {Directory.Delete(root,true);}
            Console.WriteLine("PASS retry source, exact releases, local verification, cancellation and storage failures");
        }
    }
}
