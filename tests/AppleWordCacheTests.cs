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

        public static void Run()
        {
            const string id="8123456789",other="8123456790";
            string root=Path.Combine(Path.GetTempPath(),"airlyrics-word-test-"+Guid.NewGuid().ToString("N"));
            string folder=Path.Combine(root,"store");
            string neighbor=Path.Combine(root,"neighbor");
            Directory.CreateDirectory(root);
            try {
                File.WriteAllText(neighbor,"untouched");
                var blocked=new AppleWordCache(neighbor);
                blocked.Save(id,Example(id));
                blocked.Clear();
                Check(blocked.Load(id)==null && File.ReadAllText(neighbor)=="untouched","unavailable directory");

                var cache=new AppleWordCache(folder);
                cache.Clear();
                Check(cache.Load(id)==null && !Directory.Exists(folder),"read misses leave no directory");
                foreach(var invalid in new[]{null,"","0","-1","01","1 ","..\\neighbor","123/5","9223372036854775808"}) {
                    cache.Save(invalid,Example(invalid));
                    Check(cache.Load(invalid)==null,"noncanonical ID");
                }
                cache.Save(id,Example(other));
                var bad=Example(id);
                bad.Lines[0].Words.Clear();
                cache.Save(id,bad);
                bad=Example(id,true);
                bad.Lines[0].Words[0].Length=int.MaxValue;
                cache.Save(id,bad);
                bad=Example(id,true);
                bad.Lines[0].Words[1].End=double.NaN;
                cache.Save(id,bad);
                Check(!Directory.Exists(folder),"reject ID mismatches, invalid spans and line-only data");

                cache.Save(id,Example(id));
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
                fresh.Save(id,song);
                Check(File.ReadAllBytes(first).SequenceEqual(bytes),"skip duplicate encryption");
                fresh.Save(id,Example(id,true));
                fresh.Save(id,Example(id));
                Check(cache.Load(id)?.Lines.Count==2,"keep richer timings");

                cache.Save(other,Example(other));
                var second=Directory.GetFiles(folder).Single(p=>p!=first);
                var damaged=File.ReadAllBytes(second);
                File.WriteAllBytes(second,bytes);
                Check(cache.Load(other)==null,"reject a ciphertext copied from another recording");
                damaged[damaged.Length-1]^=1;
                File.WriteAllBytes(second,damaged);
                Check(cache.Load(other)==null,"damaged ciphertext");
                File.WriteAllBytes(second,new byte[1024*1024+1]);
                Check(cache.Load(other)==null,"oversized file");
                cache.Save(other,Example(other));
                Check(cache.Load(other)!=null,"replace corrupt entry with verified timing");

                var unrelated=Path.Combine(folder,"apple-words-v1-other.bin");
                File.WriteAllText(unrelated,"preserve");
                cache.Clear();
                Check(Directory.GetFiles(folder).Single()==unrelated && File.ReadAllText(unrelated)=="preserve" &&
                    File.ReadAllText(neighbor)=="untouched","clear only owned files");
                Console.WriteLine("PASS encrypted Apple word cache, validation, upgrades and scoped cleanup");
            }
            finally {
                if(Directory.Exists(folder)) {
                    foreach(var file in Directory.GetFiles(folder))File.Delete(file);
                    Directory.Delete(folder);
                }
                File.Delete(neighbor);
                Directory.Delete(root);
            }
        }
    }
}
