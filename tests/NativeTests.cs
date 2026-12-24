using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    internal static class NativeTests
    {
        const string Id="987654321";
        static readonly Track Song=new Track {Title="Test Song", Artist="Test Singer",
            Album="Test Album", Duration=100, Playing=true};
        static readonly CancellationToken None=CancellationToken.None;
        static void Check(bool ok,string name) { if(!ok)throw new Exception("Native: "+name); }

        static string Catalog(string title="Test Song",string artist="Test Singer",int ms=100000) =>
            new JavaScriptSerializer().Serialize(new {results=new[] {
                new {trackId=987654321,trackName=title,artistName=artist,collectionName=Song.Album,trackTimeMillis=ms},
                new {trackId=111111112,trackName=title,artistName=artist,collectionName="Different album",trackTimeMillis=ms}
            }});

        static string Data(int duration=94,string id=Id,bool partial=false)
        {
            string ttml="<tt><body dur='"+duration+"s'>";
            for(int i=0;i<5;i++) {
                int t=10+20*i;
                ttml+="<p begin='"+t+"s' end='"+(t+4)+"s'>"+
                    (partial && i>0 ? "Example "+i+" row" :
                    "<span begin='"+t+"s' end='"+(t+1)+"s'>Example</span> "+
                    "<span begin='"+(t+1)+".5s' end='"+(t+4)+"s'>"+i+" row</span>")+"</p>";
            }
            return new JavaScriptSerializer().Serialize(new {data=new[] {
                new {id,attributes=new {ttml=ttml+"</body></tt>"}}
            }});
        }

        static async Task LocalizedCatalog(string root)
        {
            // Synthetic library: the same original and a similarly timed compilation.
            var track=new Track { Title="紙船", Artist="Demo Artist", Album="藍色", Duration=99 };
            string Row(long number,string title,string singer,string album,long artist=42,int ms=99720) =>
                new JavaScriptSerializer().Serialize(new {trackId=number,trackName=title,artistName=singer,
                    collectionName=album,artistId=artist,trackTimeMillis=ms});
            string Json(params string[] rows)=>"{\"results\":["+string.Join(",",rows)+"]}";
            const long original=987654321,compilation=987654322;
            string local=Row(original,"纸船","歌者","蓝色");
            string english=Row(original,"紙船",track.Artist,track.Album);
            string other=Row(compilation,"紙船",track.Artist,"精选集",ms:100267);
            string calls="";
            Sources.NativeLookup Lookup(string us,string hk)=>new Sources.NativeLookup(true) {
                Search=(t,region,ct)=>{
                    calls+=region;
                    return Task.FromResult(region=="us"?us:hk);
                },
                Fallback=(t,r,ct)=>throw new Exception("No provider needed")
            };
            Check(!Sources.CatalogIds(track,Json(local)).Any(),"don't guess artist aliases from titles alone");
            var store=new AppleWordCache(Path.Combine(root,"localized-words"));
            string links=Path.Combine(root,"localized-links.json");
            Sources New()=>new Sources(Path.Combine(root,"empty"),links,words:store);
            store.Save(Id,Lyrics.ParseApple(Data(100)));
            var src=New();
            var request=Lookup(Json(other,english),Json(local));
            Check(!src.BatchSaved(track,None),"unlinked encrypted lyrics cannot advance");
            var hit=await src.Resolve(track,null,true,false,None,request);
            Check(calls=="us" && Sources.Complete(hit) && hit.Song.Id==Id && src.BatchSaved(track,None),
                "mixed-language credit binds the right cached recording with one request");
            var offline=New();
            Check(offline.BatchSaved(track,None) &&
                Sources.Complete(await offline.Resolve(track,null,false,false,None)),
                "localized link survives offline restart");
            var translated=Row(original,"Paper Boat",track.Artist,"Blue");
            calls="";
            var match=await Sources.FindCatalogIds(track,Lookup(Json(other,translated),Json(local)),None);
            Check(calls=="ushk" && match.Single()==Id,"same song and artist IDs bridge localized metadata");
            foreach(string invalid in new[] {
                Row(compilation,"Paper Boat",track.Artist,"Blue"),
                Row(original,"Paper Boat",track.Artist,"Blue",artist:41),
                Row(original,"Paper Boat",track.Artist,"Blue",ms:110000)
            }) {
                Check(!(await Sources.FindCatalogIds(track,Lookup(Json(invalid),Json(local)),None)).Any(),
                    "never merge different song, artist or duration evidence");
            }
            // The US compilations run two and five seconds longer. They can identify
            // the artist, but only the HK original can supply the recording ID.
            var collectionA=Row(compilation,track.Title,track.Artist,"精选一",ms:101000);
            var collectionB=Row(compilation+1,"纸船",track.Artist,"精选二",ms:104000);
            var compilations=Json(collectionA,collectionB);
            var localized=Row(original,"纸船","歌者","蓝色",ms:99000);
            calls="";
            match=await Sources.FindCatalogIds(track,Lookup(compilations,Json(localized)),None);
            Check(calls=="ushk" && match.Single()==Id,"artist alias from differently timed compilations");
            Check(!(await Sources.FindCatalogIds(track,Lookup(compilations,Json()),None)).Any(),
                "artist evidence alone never selects an out-of-time recording");
            foreach(var evidence in new[] {
                Json(Row(compilation,"另一首",track.Artist,"精选一",ms:101000)),
                Json(Row(compilation,track.Title,"Other Artist","精选一",ms:101000)),
                Json(collectionA,Row(compilation+1,track.Title,track.Artist,"精选二",artist:43,ms:104000)),
                Json(new JavaScriptSerializer().Serialize(new {trackId=compilation,trackName=track.Title,
                    artistName=track.Artist,collectionName="精选一",trackTimeMillis=101000})),
                Json(Row(compilation,track.Title,track.Artist,"精选一",artist:0,ms:101000))
            }) {
                Check(!(await Sources.FindCatalogIds(track,Lookup(evidence,Json(localized)),None)).Any(),
                    "artist evidence requires the right title, credit and one positive artist ID");
            }
            foreach(var candidate in new[] {
                Row(original,"另一首","歌者","蓝色",ms:99000),
                Row(original,"纸船","歌者","",ms:99000),
                Row(original,"纸船","歌者","其他专辑",ms:99000),
                Row(original,"纸船","歌者","蓝色",artist:43,ms:99000),
                Row(original,"纸船","歌者","蓝色",artist:0,ms:99000),
                Row(0,"纸船","歌者","蓝色",ms:99000),
                Row(original,"纸船","歌者","蓝色",ms:101000)
            }) {
                Check(!(await Sources.FindCatalogIds(track,Lookup(compilations,Json(candidate)),None)).Any(),
                    "localized candidate must independently match title, album, IDs and playback duration");
            }
            var noAlbum=new Track {Title=track.Title,Artist=track.Artist,Duration=track.Duration};
            Check(!(await Sources.FindCatalogIds(noAlbum,Lookup(compilations,Json(localized)),None)).Any(),
                "a cross-recording artist alias needs the player's album");
            var duplicate=Row(compilation,track.Title,track.Artist,track.Album);
            var ambiguous=Lookup(Json(duplicate,english),Json(local));
            var unlinked=new Sources(Path.Combine(root,"empty"),Path.Combine(root,"ambiguous.json"),words:store);
            Check(await unlinked.Probe(track,ambiguous,null,None)==null && !unlinked.BatchSaved(track,None),
                "two matching releases remain ambiguous even with one saved copy");
            calls="";
            var chinese=Track.From(track.Title,"歌者",track.Album);chinese.Duration=99;
            Check((await Sources.FindCatalogIds(chinese,Lookup(Json(english),Json(local)),None)).Single()==Id &&
                calls=="hk","native Chinese credits still prefer the localized storefront");
            calls="";
            var retry=Lookup("{invalid",Json(english));
            Check((await Sources.FindCatalogIds(track,retry,None)).Single()==Id && calls=="ushk",
                "second storefront can recover a malformed response");
            calls="";
            var disabled=new Sources.NativeLookup(false){Search=retry.Search};
            Check((await Sources.FindCatalogIds(track,disabled,None)).Length==0 && calls=="","no disabled search");
            using var stop=new CancellationTokenSource();
            retry.Search=(t,region,ct)=>{calls+=region;stop.Cancel();return Task.FromResult(Json());};
            try {
                await Sources.FindCatalogIds(track,retry,stop.Token);
                throw new Exception("Expected cancellation");
            } catch(OperationCanceledException) {}
            Check(calls=="us","no fallback after cancellation");
            Console.WriteLine("PASS localized Apple catalog, verified private replay, ambiguity and cancellation");
        }

        static async Task Exercise(string root)
        {
            await LocalizedCatalog(root);
            var apple=Directory.CreateDirectory(Path.Combine(root,"apple")).FullName;
            string links=Path.Combine(root,"links.json"),file=Path.Combine(apple,"syllable-lyrics[1].json");
            var store=new AppleWordCache(Path.Combine(root,"words"));
            Sources New()=>new Sources(apple,links,words:store);
            var src=New();
            int queries=0;
            Sources.NativeLookup Online()=>new Sources.NativeLookup(true) {
                Search=(t,region,ct)=>{queries++;return Task.FromResult(Catalog());},
                Fallback=(t,force,ct)=>Task.FromResult(new MatchResult(null,"No fallback"))
            };
            var local=new Sources.NativeLookup(false);
            Check(Sources.CatalogIds(Song,Catalog()).Single()==Id,"choose the right album locally");
            Check(!Sources.CatalogIds(Song,Catalog(title:"Test Song Live")).Any() &&
                !Sources.CatalogIds(Song,Catalog(artist:"Other")).Any() &&
                !Sources.CatalogIds(Song,Catalog(ms:120000)).Any(),"reject a different release");

            var signaled=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using(var watch=src.WatchApple(()=>signaled.TrySetResult(true))) {
                File.WriteAllText(file,Data(100));
                Check(watch!=null && await Task.WhenAny(signaled.Task,Task.Delay(3500))==signaled.Task,
                    "watcher sees a new Apple lyric without a UI Automation provider");
            }
            var weak=await src.Probe(Song,local,null,None);
            Check(weak!=null && !weak.VerifiedApple && !Sources.Complete(weak) && !File.Exists(links) && store.Load(Id)==null,
                "mere recency cannot populate either persistent cache");
            var confirmed=new MatchResult(weak.Song,"Apple Music",true);
            Check(Sources.Complete(Sources.PreferApple(weak,confirmed,false,1,out _,out _)),
                "the same file can become verified without a second parse");
            Check(await src.Probe(Song,new Sources.NativeLookup(false,Id),null,None)==null,
                "previous track with identical duration is excluded");
            File.WriteAllText(file,Data());
            Check(await src.Probe(Song,local,null,None)==null,"a shortened outro requires verification");
            var lookup=Online();
            var hit=await src.Resolve(Song,null,true,false,None,lookup);
            Check(hit?.VerifiedApple==true && hit.WordSync && hit.Song.Id==Id && !hit.Partial &&
                queries==1 && File.Exists(links) && store.Load(Id)!=null,"catalog corroborates a shorter TTML");
            var newer=Path.Combine(apple,"ttmlLyrics[2].json");
            File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddMinutes(-1));
            File.WriteAllText(newer,Data(partial:true));
            Check(Sources.Complete(new Sources(apple,links,recentLimit:1).Recheck(Song,None)),
                "recent partial Apple file does not hide an older complete copy");
            File.Delete(newer);
            store.Clear();
            var otherTrack=Track.From("Different","Singer","Album");
            otherTrack.Duration=44;
            Check(New().Recheck(otherTrack,None)==null && store.Load(Id)!=null,
                "keep a previously verified original during a scan without displaying it on another track");
            File.Delete(file);
            var replay=await New().Resolve(Song,null,false,false,None);
            Check(replay.VerifiedApple && replay.Song.Lines[4].Words[1].Start==91.5,
                "restart without the Apple file keeps the exact timestamps");
            var manual=Path.Combine(root,"manual.lrc");
            File.WriteAllText(manual,"[00:10]Imported\n[00:20]Local");
            Check((await New().Resolve(Song,manual,false,false,None)).Source=="本地文件","manual override");
            src.SetWordCache(false);
            Check(store.Load(Id)==null && (await src.Resolve(Song,null,false,false,None)).Song==null,
                "disable clears the private copy and disables replay");
            File.WriteAllText(file,Data());
            Check((await src.Resolve(Song,null,false,false,None)).VerifiedApple && store.Load(Id)==null,
                "disabling retention still reads the player cache");
            File.Delete(file);
            File.Delete(links);

            var external=Lyrics.ParseApple(Data(94,"445566"));
            foreach(var line in external.Lines) {
                line.Start++;line.End++;
                foreach(var word in line.Words) { word.Start++;word.End++; }
            }
            var foreign=new MatchResult(external,"AMLL");
            var partial=new MatchResult(Lyrics.ParseApple(Data(partial:true)),"Apple Music",true);
            Check(!Sources.Complete(partial) && !Sources.Complete(foreign) && Sources.Complete(hit),
                "partial or third party words never disable native follow-up");
            foreach(bool auto in new[]{true,false}) {
                foreach(var current in new[]{foreign,partial}) {
                    var better=Sources.PreferApple(current,hit,auto,21,out _,out _);
                    Check(Sources.Complete(better) && better.Source=="Apple Music" && !better.Partial &&
                        better.Song.Lines[0].Words[1].Start==11.5,"restore original timestamps with any sync setting");
                }
            }
            var imported=new MatchResult(external,"本地文件");
            Check(Sources.PreferApple(imported,hit,true,21,out _,out _)==imported,"never replace a manual file");
            Check(Sources.PreferApple(foreign,partial,true,21,out _,out _).TimedLines==5,
                "no loss of timed rows on partial Apple data");

            var pending=Online();
            CancellationToken fallbackToken=None;
            pending.Fallback=async (t,force,ct)=>{
                File.WriteAllText(file,Data());
                fallbackToken=ct;
                await Task.Delay(6000,ct);
                return foreign;
            };
            src=New();
            var early=await src.Resolve(Song,null,true,false,None,pending);
            Check(early?.VerifiedApple==true && fallbackToken.IsCancellationRequested && queries==2,"native arrival cancels a slow provider");
            File.Delete(file);
            File.Delete(links);
            store.Clear();
            var late=Online();
            late.Fallback=(t,force,ct)=>Task.FromResult(foreign);
            src=New();
            Check(await src.Resolve(Song,null,true,false,None,late)==foreign && !src.BatchSaved(Song,None),
                "show network timing while waiting, never authorize batch advance");
            File.WriteAllText(file,"{not finished");
            Check(await src.Probe(Song,late,foreign,None)==null && !src.BatchSaved(Song,None),
                "ignore partially written JSON");
            File.WriteAllText(file,Data());
            var native=await src.Probe(Song,late,foreign,None);
            Check(native?.VerifiedApple==true && queries==3 && New().BatchSaved(Song,None),
                "a late Apple file authorizes advance only after encrypted readback");
            await src.Probe(Song,late,foreign,None);
            Check(queries==3,"never repeat the catalog request on a timer");
            File.Delete(links);
            store.Clear();
            src=New();
            var borrowed=new MatchResult(external,"AMLL",appleText:true);
            Check(await src.Probe(Song,local,borrowed,None)==null && !File.Exists(links),
                "Apple text with borrowed timing is not independent evidence");
            var viaText=await src.Probe(Song,local,foreign,None);
            Check(viaText?.VerifiedApple==true,"independent text and timing corroboration");
            File.Delete(links);
            store.Clear();
            using var stop=new CancellationTokenSource();
            var skip=Online();
            skip.Search=(t,region,ct)=>{stop.Cancel();return Task.FromResult(Catalog());};
            try {
                await New().Resolve(Song,null,true,false,stop.Token,skip);
                throw new Exception("Skip did not cancel");
            } catch(OperationCanceledException) {}
            Check(!File.Exists(links) && store.Load(Id)==null,"cancelled metadata cannot poison a later recording");
        }

        public static void Run()
        {
            string root=Path.Combine(Path.GetTempPath(),"airlyrics-native-"+Guid.NewGuid().ToString("N"));
            try {Task.Run(()=>Exercise(root)).GetAwaiter().GetResult();}
            catch(Exception e) {Console.WriteLine(e.GetType().Name+" "+e.Message);throw;}
            finally {if(Directory.Exists(root))Directory.Delete(root,true);}
            Console.WriteLine("PASS panel-free native timing, late arrival, replay, cancellation and manual overrides");
        }
    }
}
