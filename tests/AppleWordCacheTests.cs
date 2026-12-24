using System;
using System.IO;
using System.Linq;
using System.Text;

namespace AirLyrics
{
    internal static class AppleWordCacheTests
    {
        static void Check(bool ok,string reason)
        {
            if(!ok)throw new Exception("Apple word cache: "+reason);
        }

        static Lyrics Example(string id,bool rich=false)
        {
            var song=new Lyrics {Id=id,Duration=37.125};
            song.Lines.Add(new Line {Text="Timing probe",Translation="计时样本",Start=1,End=4,Words={
                new Word {Index=0,Length=6,Start=1.125,End=1.625},
                new Word {Index=7,Length=5,Start=1.75,End=3}
            }});
            if(rich)song.Lines.Add(new Line {Text="测试",Start=6,End=9,Words={
                new Word {Index=0,Length=1,Start=6,End=6.5},
                new Word {Index=1,Length=1,Start=6.5,End=9}
            }});
            return song;
        }

        static void CheckTimingPriority(string folder)
        {
            const string id="8123456792";
            Lyrics Timed(bool grid,int count) {
                var song=new Lyrics {Id=id,Duration=20};
                for(int row=0;row<3;row++) {
                    double at=1+row*4;
                    var line=new Line {Text="合成计时样本",Start=at,End=at+3};
                    for(int i=0;i<count;i++) {
                        double end=at+(grid ? .5 : .25+.125*i);
                        line.Words.Add(new Word {Index=i,Length=i==count-1 ? line.Text.Length-i : 1,
                            Start=at,End=end});
                        at=end;
                    }
                    song.Lines.Add(line);
                }
                return song;
            }
            var cache=new AppleWordCache(folder);
            var natural=Timed(false,4);
            foreach(int count in new[]{4,6}) {
                var grid=Timed(true,count);
                Check(!WordQuality.Credible(grid) && WordQuality.Credible(natural),"synthetic timing fixtures");
                Check(cache.Save(id,grid) && cache.Save(id,natural) && WordQuality.Credible(cache.Load(id)),
                    "credible timing replaces equally or more densely tagged grids");
                Check(!cache.Save(id,grid) && WordQuality.Credible(cache.Load(id)),
                    "a dense grid cannot overwrite credible timing");
                Check(cache.Remove(id),"remove timing fixture");
            }
        }

        static void CheckLineStore(string folder)
        {
            const string id="8123456789",other="8123456790";
            Lyrics Lines(string key) {
                var song=Example(key,true);
                foreach(var line in song.Lines)line.Words.Clear();
                return song;
            }
            var words=new AppleWordCache(folder);
            var lines=words.LineStore();
            Check(!lines.Any() && !lines.Remove(id) && !lines.Remove("..\\neighbor") &&
                !lines.Save(id,Example(id)) && !lines.Save(id,Lines(other)) && !words.Save(id,Lines(id)),
                "separate acceptance rules and exact IDs");
            foreach(var corrupt in new Action<Lyrics>[] {
                t=>t.Lines.Clear(),t=>t.Lines[0].Text=" ",t=>t.Lines[1].Start=0,
                t=>t.Lines[0].End=double.NaN,t=>t.Duration=0,t=>t.Lines[0].Text=new string('a',16385),
                t=>t.Lines[0].Words.Add(new Word {Index=0,Length=1,Start=1,End=2})
            }) {
                var song=Lines(id);
                corrupt(song);
                Check(!lines.Save(id,song),"invalid line timing, text or mixed word data");
            }
            Check(lines.Save(id,Lines(id),preloading:true) && lines.Count()==1 && !words.Any() &&
                !words.Contains(id) && words.Load(id)==null,"line backfill never counts as words");
            var sub=Directory.GetDirectories(folder).Single();
            var linePath=Directory.GetFiles(sub).Single();
            var bytes=File.ReadAllBytes(linePath);
            var loaded=new AppleWordCache(folder).LineStore().Load(id);
            Check(loaded?.Lines.Count==2 && loaded.Lines[0].Words.Count==0 &&
                loaded.Lines[0].Translation=="计时样本" && loaded.Lines[1].Start==6 &&
                !Encoding.UTF8.GetString(bytes).Contains("Timing probe") &&
                !lines.Save(id,Lines(id)) && File.ReadAllBytes(linePath).SequenceEqual(bytes),
                "encrypted line-only round trip and unchanged duplicate");
            Check(words.Save(id,Example(id)) && words.Count()==1 && lines.Count()==1,
                "same ID can coexist during an upgrade");
            var wordPath=Directory.GetFiles(folder,"apple-words-v1-*.bin").Single(p=>
                p.EndsWith(Preferences.Hash(id)+".bin",StringComparison.Ordinal));
            var wordBytes=File.ReadAllBytes(wordPath);
            File.WriteAllBytes(linePath,wordBytes);
            File.WriteAllBytes(wordPath,bytes);
            Check(lines.Load(id)==null && words.Load(id)==null,"reject cross-store ciphertext");
            File.WriteAllBytes(linePath,bytes);
            File.WriteAllBytes(wordPath,wordBytes);
            Check(lines.Save(other,Lines(other)) && lines.Count()==2 && !lines.Remove("0"+id) &&
                lines.Remove(id) && !lines.Remove(id) && !lines.Contains(id) && lines.Count()==1 &&
                lines.Load(other)!=null && words.Load(id)!=null,"remove only the upgraded line entry");
            words.Clear();
            Check(!words.Any() && lines.Load(other)!=null,"word cleanup preserves lines");
            Check(words.Save(other,Example(other)),"word entry before line cleanup");
            lines.Clear();
            Check(!lines.Any() && words.Load(other)!=null && words.Remove(other) && words.Count()==0,
                "line cleanup preserves words and word removal updates the index");
        }

        public static void Run()
        {
            const string id="8123456789",other="8123456790",third="8123456791";
            string root=Path.Combine(Path.GetTempPath(),"airlyrics-word-test-"+Guid.NewGuid().ToString("N"));
            string folder=Path.Combine(root,"store");
            string neighbor=Path.Combine(root,"neighbor");
            Directory.CreateDirectory(root);
            try {
                File.WriteAllText(neighbor,"untouched");
                var blocked=new AppleWordCache(neighbor);
                Check(!blocked.Save(id,Example(id)) && !blocked.Any() && !blocked.Contains(id) &&
                    blocked.Count()==0,"unavailable store reports a miss");
                blocked.Clear();
                Check(blocked.Load(id)==null && File.ReadAllText(neighbor)=="untouched","unavailable directory");

                var cache=new AppleWordCache(folder);
                cache.Clear();
                Check(cache.Load(id)==null && !cache.Any() && cache.Count()==0 && !cache.Contains(id) &&
                    !Directory.Exists(folder),"read misses leave no directory");
                foreach(var invalid in new[]{null,"","0","-1","01","1 ","..\\neighbor","123/5","9223372036854775808"}) {
                    Check(!cache.Save(invalid,Example(invalid)) && !cache.Contains(invalid) &&
                        cache.Load(invalid)==null,"noncanonical ID");
                }
                Check(!cache.Save(id,Example(other)),"wrong song ID");
                var bad=Example(id);
                bad.Lines[0].Words.Clear();
                Check(!cache.Save(id,bad),"line-only data");
                bad=Example(id,true);
                bad.Lines[0].Words[0].Length=int.MaxValue;
                cache.Save(id,bad);
                bad=Example(id,true);
                bad.Lines[0].Words[1].End=double.NaN;
                cache.Save(id,bad);
                Check(!Directory.Exists(folder),"reject ID mismatches, invalid spans and line-only data");

                Check(cache.Save(id,Example(id)) && cache.Any() && cache.Count()==1 && cache.Contains(id) &&
                    !cache.Contains(other),"initial insert and filename probe");
                var first=Directory.GetFiles(folder).Single();
                var bytes=File.ReadAllBytes(first);
                Check(!Path.GetFileName(first).Contains(id) &&
                    !Encoding.UTF8.GetString(bytes).Contains("Timing probe"),"encrypted content and hashed name");
                var fresh=new AppleWordCache(folder);
                var song=fresh.Load(id);
                Check(song?.Id==id && song.Duration==37.125 && song.Lines.Count==1 &&
                    song.Lines[0].Text=="Timing probe" && song.Lines[0].Translation=="计时样本" &&
                    song.Lines[0].Words[1].Index==7 && song.Lines[0].Words[1].Start==1.75,
                    "round trip with original UTF-16 boundaries and timing");
                Check(!fresh.Save(id,song) && File.ReadAllBytes(first).SequenceEqual(bytes),
                    "skip duplicate encryption");
                Check(fresh.Save(id,Example(id,true)) && !fresh.Save(id,Example(id)) && fresh.Count()==1 &&
                    cache.Load(id)?.Lines.Count==2,"upgrades count once and keep richer timings");

                Check(cache.Save(other,Example(other)) && cache.Count()==2,"add a second song");
                var second=Directory.GetFiles(folder).Single(p=>p!=first);
                var damaged=File.ReadAllBytes(second);
                File.WriteAllBytes(second,bytes);
                Check(cache.Contains(other) && cache.Load(other)==null,"filename hit still requires ID validation");
                damaged[damaged.Length-1]^=1;
                File.WriteAllBytes(second,damaged);
                Check(cache.Load(other)==null,"damaged ciphertext");
                File.WriteAllBytes(second,new byte[1024*1024+1]);
                Check(!cache.Contains(other) && cache.Load(other)==null,"oversized file");
                Check(cache.Save(other,Example(other)) && cache.Load(other)!=null && cache.Count()==2,
                    "replace corrupt entry with verified timing");

                var unrelated=Path.Combine(folder,"apple-words-v1-other.bin");
                File.WriteAllText(unrelated,"preserve");
                File.SetLastWriteTimeUtc(first,DateTime.UtcNow.AddDays(-2));
                File.SetLastWriteTimeUtc(second,DateTime.UtcNow.AddDays(-1));
                var limited=new AppleWordCache(folder,2,1024*1024);
                Check(limited.Count()==2 && limited.Save(third,Example(third)) && limited.Count()==2 &&
                    !limited.Contains(id) && limited.Contains(other) && limited.Contains(third),"evict oldest on startup");
                Check(limited.Save(id,Example(id)) && limited.Count()==2 && !limited.Contains(other) &&
                    limited.Contains(id) && limited.Contains(third),"keep incremental count at capacity");
                Check(limited.Save(id,Example(id,true)) && limited.Count()==2 && limited.Contains(third),
                    "upgrading at capacity must not evict another entry");
                limited.Clear();
                Check(!limited.Any() && limited.Count()==0 && !limited.Contains(id),"clear invalidates index");
                var small=new AppleWordCache(folder,4,bytes.Length+32);
                Check(small.Save(id,Example(id)) && small.Save(other,Example(other)) && small.Count()==1 &&
                    small.Contains(other) && !small.Contains(id),"bound encrypted bytes separately from song count");
                Check(!new AppleWordCache(folder,4,16).Save(id,Example(id)) && small.Contains(other),
                    "oversized candidate leaves old entries intact");
                small.Clear();
                File.WriteAllBytes(first+"."+Guid.NewGuid().ToString("N")+".tmp",bytes);
                Check(!small.Any() && small.Count()==0,"ignore unrelated files and interrupted writes");
                small.Clear();
                Check(Directory.GetFiles(folder).Single()==unrelated && File.ReadAllText(unrelated)=="preserve" &&
                    File.ReadAllText(neighbor)=="untouched","clear only owned files");
                CheckLineStore(folder);
                CheckTimingPriority(folder);
                Console.WriteLine("PASS encrypted Apple word and line caches, validation, quotas and scoped cleanup");
            }
            finally {
                if(Directory.Exists(folder)) {
                    var lines=Path.Combine(folder,"lines");
                    if(Directory.Exists(lines)) {
                        foreach(var file in Directory.GetFiles(lines))File.Delete(file);
                        Directory.Delete(lines);
                    }
                    foreach(var file in Directory.GetFiles(folder))File.Delete(file);
                    Directory.Delete(folder);
                }
                File.Delete(neighbor);
                Directory.Delete(root);
            }
        }
    }
}
