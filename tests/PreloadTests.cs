using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    internal static class PreloadTests
    {
        const string Id="92000001";
        static readonly Track Song=new Track { Title="Demo",Artist="Artist",Album="Album",Duration=120 };
        static readonly CancellationToken None=CancellationToken.None;
        static void Check(bool ok,string name) {
            if(!ok)throw new Exception("Preload: "+name);
        }

        static string Demo(string id,bool timed=true,bool catalog=true)
        {
            string line=timed
                ? "<span begin='8s' end='9s'>Test</span> <span begin='9.24s' end='11s'>timing</span>"
                : "Line only";
            string ttml="<tt><body dur='120s'><p begin='8s' end='11s'>"+line+"</p></body></tt>";
            return new JavaScriptSerializer().Serialize(new { data=new[] {
                new {id,type="syllable-lyrics",attributes=new {playParams=new {
                    catalogId=catalog?id:null,kind="lyric"},ttmlLocalizations=ttml}}
            }});
        }

        static string Catalog(bool ambiguous=false)
        {
            string item="{\"trackName\":\"Demo\",\"artistName\":\"Artist\",\"collectionName\":\"Album\","+
                "\"trackTimeMillis\":120000,\"trackId\":";
            return "{\"results\":["+item+Id+"}"+(ambiguous ? ","+item+"92001050}" : "")+"]}";
        }

        static async Task HeaderOffsets(string root,bool shorter)
        {
            var track=new Track {Title="Synthetic Signal",Artist="Test Voice",Album="Timing Samples",
                Duration=shorter ? 200 : 259};
            var json=new JavaScriptSerializer();
            object Row(long number,string album)=>new {trackId=number,trackName=track.Title,artistName=track.Artist,
                collectionName=album,trackTimeMillis=(int)track.Duration*1000+973};
            int last=shorter ? 186 : 252;

            async Task Verify(string name,bool cachedOnly,bool accept=false,string duration=null,
                string lineEnd="11",string wordEnd="11",string id=Id,bool explicitId=true,
                string album=null,bool twoReleases=false)
            {
                duration=duration??(shorter ? "198.387" : "263.747");
                var exact=Row(92000001,album??track.Album);
                string catalog=json.Serialize(new {results=twoReleases
                    ? new[]{Row(92000002,"Other Release"),exact} : new[]{exact}});
                string folder=Path.Combine(root,cachedOnly?"retained":"live",name);
                string apple=Directory.CreateDirectory(Path.Combine(folder,"apple")).FullName;
                string file=Path.Combine(apple,"syllable-lyrics-original.json"),links=Path.Combine(folder,"links.json");
                AppleWordCache Store()=>new AppleWordCache(Path.Combine(folder,"private"));
                Sources New()=>new Sources(apple,links,words:Store());
                // Keep the final row in bounds even when an earlier line or word overruns.
                string ttml=$"<tt><body dur='{duration}s'><p begin='8s' end='{lineEnd}s'>"+
                    $"<span begin='8s' end='9s'>First</span> <span begin='9.24s' end='{wordEnd}s'>row</span></p>"+
                    $"<p begin='{last-2}s' end='{last}.957s'><span begin='{last-2}s' end='{last-1}s'>Last</span> "+
                    $"<span begin='{last-1}.125s' end='{last}.957s'>row</span></p></body></tt>";
                File.WriteAllText(file,json.Serialize(new {data=new[] {
                    new {id,type="syllable-lyrics",attributes=new {playParams=new {catalogId=explicitId?id:null},ttml}}
                }}));
                if(cachedOnly) {
                    int expected=explicitId && !string.IsNullOrEmpty(id) ? 1 : 0;
                    Check((await New().Preload(None)).Stored==expected,name+" preload requires a catalog ID");
                    File.Delete(file);
                }
                var src=New();
                Check(await src.Probe(track,new Sources.NativeLookup(false),null,None)==null &&
                    !src.BatchSaved(track,None) && !File.Exists(links),name+" cannot guess offline");
                int queries=0;
                var lookup=new Sources.NativeLookup(true) {
                    Search=(t,region,ct)=>{queries++;return Task.FromResult(catalog);},
                    Fallback=(t,r,ct)=>Task.FromResult(new MatchResult(null,"No fallback"))
                };
                var match=await src.Resolve(track,null,true,false,None,lookup);
                if(!accept) {
                    Check(match?.Song==null && !src.BatchSaved(track,None) &&
                        src.BatchCache(track,None)==SavedLyrics.None && !File.Exists(links),
                        name+" cannot bind or advance");
                    return;
                }
                bool Unchanged(Lyrics song)=>song?.Id==Id && song.Lines.Count==2 &&
                    song.Duration==double.Parse(duration,System.Globalization.CultureInfo.InvariantCulture) &&
                    song.Lines[1].Words[1].End==(shorter ? 186.957 : 252.957);
                bool Original(MatchResult m)=>Sources.Complete(m) && m.VerifiedApple && Unchanged(m.Song);
                Check(queries==1 && Original(match) && Unchanged(Store().Load(Id)) &&
                    src.BatchSaved(track,None) && src.BatchCache(track,None)==SavedLyrics.Word,
                    name+" verified original and encrypted readback");
                if(!cachedOnly)File.Delete(file);
                var replay=New();
                Check(Original(await replay.Resolve(track,null,false,false,None)) && replay.BatchSaved(track,None),
                    name+" verified offline replay after source removal");
            }

            foreach(bool cachedOnly in new[]{false,true}) {
                if(shorter) {
                    // The body ends 1.613 s early, but vocals end another 11.43 s before that.
                    // The existing end-of-vocals exception must not explain the match.
                    await Verify("short-header",cachedOnly,accept:true);
                    await Verify("two-percent",cachedOnly,accept:true,duration:"196");
                    await Verify("too-short",cachedOnly,duration:"195.999");
                    await Verify("line-overrun",cachedOnly,lineEnd:"200.001");
                    await Verify("word-overrun",cachedOnly,wordEnd:"200.001");
                    await Verify("no-id",cachedOnly,id:null);
                    await Verify("resource-id-only",cachedOnly,explicitId:false);
                    await Verify("other-release",cachedOnly,id:"92000002",twoReleases:true);
                    await Verify("wrong-album",cachedOnly,album:"Other Release");
                    await Verify("missing-album",cachedOnly,album:"");
                    continue;
                }
                await Verify("bounded",cachedOnly,accept:true);
                await Verify("too-long",cachedOnly,duration:"264.001");
                await Verify("late-line",cachedOnly,lineEnd:"259.001");
                await Verify("late-word",cachedOnly,wordEnd:"259.001");
                await Verify("wrong-id",cachedOnly,id:"92000002");
            }
        }

        static async Task LineOriginals(string root,bool upgrade)
        {
            // These releases differ only in album and Apple ID, not in duration.
            const string other="92000002";
            var alternate=new Track {Title=Song.Title,Artist=Song.Artist,Album="Alternate",Duration=Song.Duration};
            object Row(string id,Track t)=>new {trackId=long.Parse(id),trackName=t.Title,
                artistName=t.Artist,collectionName=t.Album,trackTimeMillis=120000};
            string catalog=new JavaScriptSerializer().Serialize(new {results=new[]{Row(other,alternate),Row(Id,Song)}});
            Sources.NativeLookup Lookup()=>new Sources.NativeLookup(true) {
                Search=(t,region,ct)=>Task.FromResult(catalog),
                Fallback=(t,r,ct)=>throw new Exception("Unexpected fallback for verified Apple original")
            };
            string apple=Directory.CreateDirectory(Path.Combine(root,"apple")).FullName;
            string lines=Path.Combine(apple,"ttmlLyrics-lines.json"),words=Path.Combine(apple,"syllable-lyrics-words.json");
            Sources New()=>new Sources(apple,Path.Combine(root,"links.json"),
                words:new AppleWordCache(Path.Combine(root,"private")));
            bool LineOnly(MatchResult m)=>m?.VerifiedApple==true && m.Song.Id==Id && !m.WordSync &&
                m.Song.Lines.Count==1 && m.Song.Lines[0].Text=="Line only" && m.Song.Lines[0].Start==8;
            bool Timed(MatchResult m,string id)=>m?.VerifiedApple==true && m.Song.Id==id && m.WordSync &&
                m.Song.Lines[0].Words[1].Start==9.24;

            var src=New();
            File.WriteAllText(lines,Demo(Id,timed:false));
            Check((await src.Preload(None)).Stored==0 && src.LineCount()==0 && src.WordCount()==0,
                "startup scan does not retain unverified line-only files");
            File.WriteAllText(words,Demo(other));
            Check(LineOnly(await src.Resolve(Song,null,true,false,None,Lookup())) &&
                Timed(await src.Resolve(alternate,null,true,false,None,Lookup()),other),
                "exact album selects each original even when the other release has words");
            File.Delete(lines);
            File.Delete(words);

            var replay=New();
            Check(Timed(await replay.Resolve(alternate,null,false,false,None),other) &&
                LineOnly(await replay.Resolve(Song,null,false,false,None)) &&
                replay.LineCount()==1 && replay.WordCount()==1,"two distinct offline originals after restart");
            Check(replay.BatchCache(Song,None)==SavedLyrics.Line && !replay.BatchSaved(Song,None) &&
                replay.BatchCache(alternate,None)==SavedLyrics.Word && replay.BatchSaved(alternate,None),
                "only the word-timed edition qualifies for immediate advance before the final read");

            if(upgrade) {
                File.WriteAllText(words,Demo(Id).Replace("Test","Line").Replace("timing","only"));
                Check(Timed(await replay.Resolve(Song,null,false,false,None),Id) &&
                    replay.BatchSaved(Song,None),"a live word-timed original replaces lines of the same ID");
                File.Delete(words);
                replay=New();
                Check(Timed(await replay.Resolve(Song,null,false,false,None),Id) &&
                    Timed(await replay.Resolve(alternate,null,false,false,None),other) &&
                    replay.LineCount()==0 && replay.WordCount()==2 &&
                    replay.BatchCache(Song,None)==SavedLyrics.Word,"persist upgrades without duplicate counts");
            }

            replay.SetWordCache(false);
            var cleared=New();
            Check(cleared.LineCount()==0 && cleared.WordCount()==0 &&
                cleared.BatchCache(Song,None)==SavedLyrics.None && cleared.BatchCache(alternate,None)==SavedLyrics.None &&
                (await cleared.Resolve(Song,null,false,false,None)).Song==null &&
                (await cleared.Resolve(alternate,null,false,false,None)).Song==null,
                "disabling retention removes both kinds of original from disk");
        }

        static async Task Exercise(string root)
        {
            await HeaderOffsets(Path.Combine(root,"longer"),false);
            await HeaderOffsets(Path.Combine(root,"shorter"),true);
            await LineOriginals(Path.Combine(root,"mixed"),false);
            await LineOriginals(Path.Combine(root,"upgrade"),true);
            var store=new AppleWordCache(Path.Combine(root,"private"));
            var cache=Directory.CreateDirectory(Path.Combine(root,"apple")).FullName;
            var links=Path.Combine(root,"links.json");
            Sources New()=>new Sources(cache,links,words:store);
            string Put(string name,string content) {
                var file=Path.Combine(cache,name+".json");
                File.WriteAllText(file,content);
                return file;
            }
            var src=New();
            Put("ignore",Demo("31000000"));
            Put("ttmlLyrics-invalid","{pending incomplete write");
            Put("syllable-lyrics-lines",Demo("31000001",timed:false));
            Put("syllable-lyrics-unbound",Demo("31000002",catalog:false));
            Put("syllable-lyrics-malformed",Demo("-100"));
            Put("syllable-lyrics-a",Demo(Id));
            Put("ttmlLyrics-b",Demo(Id));

            var first=await src.Preload(None);
            Console.WriteLine($"Scan files={first.Files} eligible={first.Eligible} written={first.Written} stored={first.Stored}");
            Check(first.Files==6 && first.Eligible==1 && first.Written==1 && first.Stored==1 &&
                !File.Exists(links),"deduplicate verified files, ignore unrelated, corrupt or line-only data");
            Check((await src.Preload(None)).Written==0,"repeat scan is idempotent");
            Check((await src.Preload(None,false)).Files==1,"only an unfinished file needs to be retried");
            foreach(var file in Directory.GetFiles(cache))File.Delete(file);

            int queries=0;
            var query=new Sources.NativeLookup(true) {
                Search=(t,region,ct)=>{queries++;return Task.FromResult(Catalog());},
                Fallback=(t,r,ct)=>throw new Exception("Unexpected fallback")
            };
            var cold=New();
            Check(await cold.Probe(Song,new Sources.NativeLookup(false),null,None)==null &&
                !File.Exists(links),"unlinked file cannot be guessed offline");
            var ambiguous=new Sources.NativeLookup(true) {
                Search=(t,region,ct)=>Task.FromResult(Catalog(true))
            };
            Check(await cold.Probe(Song,ambiguous,null,None)==null && !File.Exists(links),
                "never bind a recording by the mere presence of one candidate");
            var hit=await cold.Resolve(Song,null,true,false,None,query);
            Check(Sources.Complete(hit) && hit.Song.Id==Id && hit.Song.Lines[0].Words[1].Start==9.24 &&
                queries==1 && File.Exists(links),"first play picks up preloaded original after source eviction");
            var replay=await New().Resolve(Song,null,false,false,None);
            Check(Sources.Complete(replay) && replay.Song.Id==Id,"subsequent offline replay");

            src=cold;
            var current=new Sources.NativeLookup(false);
            src.SetWordCache(false);
            Put("syllable-lyrics-saved",Demo(Id));
            Check((await src.Preload(None)).Stored==0 && !store.Any(),"disabled store stays empty");
            src.SetWordCache(true);
            File.Delete(Path.Combine(cache,"syllable-lyrics-saved.json"));
            Check(await src.Probe(Song,current,null,None)==null,"remember a miss while waiting");
            string arriving=Put("syllable-lyrics-later",Demo(Id));
            Check((await src.Preload(None,false)).Written==1,"background arrival");
            File.Delete(arriving);
            Check(Sources.Complete(await src.Probe(Song,current,null,None)),
                "a late batch invalidates the in-flight miss");

            for(int i=2;i<=513;i++)
                Put("syllable-lyrics-"+i,Demo((92000000+i).ToString()));
            var bulk=src.Preload(None);
            src.SetWordCache(false);
            src.SetWordCache(true);
            await bulk;
            Check(!store.Any(),"an obsolete scan cannot repopulate a cleared cache");
            Put("syllable-lyrics-first",Demo(Id));
            using var stop=new CancellationTokenSource();
            stop.Cancel();
            try {
                await src.Preload(stop.Token);
                throw new Exception("Cancelled scan ran");
            } catch(OperationCanceledException) {}
            var many=await src.Preload(None);
            Check(many.Written==513 && many.Stored==513 && store.Contains(Id) &&
                store.Contains("92000513"),"more than 512 distinct recordings survive a batch");
            Check((await src.Preload(None,false)).Files==0,"incremental scan skips unchanged files");
            var limited=new AppleWordCache(Path.Combine(root,"limited"),2,1024*1024);
            var trio=Directory.CreateDirectory(Path.Combine(root,"trio")).FullName;
            for(int i=1;i<=3;i++) {
                var file=Path.Combine(trio,"ttmlLyrics-"+i+".json");
                File.WriteAllText(file,Demo((70000000+i).ToString()));
                File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddHours(-i));
            }
            var fill=new Sources(trio,links,words:limited);
            Check((await fill.Preload(None)).Stored==2 && (await fill.Preload(None,false)).Written==0 &&
                limited.Contains("70000001") && !limited.Contains("70000003"),
                "background scans never evict newer originals");
            Check(limited.Save("70000003",Lyrics.ParseApple(Demo("70000003"))) &&
                limited.Contains("70000003") && limited.Count()==2,"playback can still make room");
            Console.WriteLine("PASS 513 synthetic originals, first play, offline replay, conflicts, late writes and cancellation");
        }

        public static void Run()
        {
            string root=Path.Combine(Path.GetTempPath(),"airlyrics-preload-"+Guid.NewGuid().ToString("N"));
            try {Task.Run(()=>Exercise(root)).GetAwaiter().GetResult();}
            catch(Exception e) {Console.WriteLine(e.GetType().Name+" "+e.Message);throw;}
            finally {if(Directory.Exists(root))Directory.Delete(root,true);}
        }
    }
}
