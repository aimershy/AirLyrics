using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    internal static class UpgradeTests
    {
        static void Check(bool condition, string name)
        {
            if (!condition) throw new Exception("Lyric upgrade: " + name);
        }

        static MatchResult Sample(string source, string text) => new MatchResult(Lyrics.ParseLrc(text), source);
        static bool Near(double actual, double expected) => Math.Abs(actual - expected) < .0001;

        static void TestAppleLinks()
        {
            // Use an isolated synthetic cache next to the test binary. No real Apple
            // directory, saved settings, or network lookups are involved.
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"lyrics-test-"+Guid.NewGuid().ToString("N"));
            string cache=Path.Combine(root,"cache");
            string links=Path.Combine(root,"apple-ids.json");
            string first=Path.Combine(cache,"syllable-lyrics-a.json");
            string other=Path.Combine(cache,"ttmlLyrics-b.json");
            var serializer=new JavaScriptSerializer();
            void Write(string path,string songId,int seconds) {
                string ttml="<tt><body dur='"+seconds+"s'><p begin='5s' end='8s'>合成测试片段</p>"+
                    "<p begin='9s' end='10s'>合成第二句</p><p begin='11s' end='13s'>合成第三句</p></body></tt>";
                File.WriteAllText(path,serializer.Serialize(new { data=new[] { new { id=songId,attributes=new { ttml } } } }));
            }
            var track=Track.From("Synthetic track","Test artist","Test album");
            track.Duration=123;
            const string id="8654321098";
            var token=CancellationToken.None;
            try {
                Directory.CreateDirectory(cache);
                Write(first,id,123);
                var source=new Sources(cache,links);
                var match=source.Recheck(track,token);
                Check(match?.Song?.Id==id && !File.Exists(links), "recency alone never writes a link");
                source.RememberApple(track,new MatchResult(match.Song,"AMLL"));
                source.RememberApple(track,new MatchResult(new Lyrics { Id="invalid", Duration=123 },"Apple Music"));
                source.RememberApple(track,new MatchResult(new Lyrics { Id="9876", Duration=123 },"Apple Music"));
                Check(!File.Exists(links), "reject unverified ID, nonnumeric ID and foreign source");
                var cues=new[]{"00:05 合成测试片段","合成第二句","合成第三句"};
                Check(source.MatchTranscript(track,cues,token)?.Song.Id==id,"confirm three transcript phrases");
                Check(source.MatchTranscript(track,new[]{"合成测试片段","错误的一句","合成第三句"},token)==null,
                    "two fragments are insufficient");
                source.RememberApple(track,match);
                string raw=File.ReadAllText(links);
                var pairs=serializer.Deserialize<Dictionary<string,long>>(raw);
                Check(pairs.Count==1 && pairs[Preferences.Hash(Sources.CacheKey(track))]==8654321098L &&
                    raw==serializer.Serialize(pairs), "only a recording hash and an Apple ID are stored");
                File.SetLastWriteTimeUtc(first,DateTime.UtcNow.AddDays(-1));
                Write(other,"8123456789",123);
                Check(source.MatchTranscript(track,cues,token)==null,"ambiguous transcript content must not be linked");
                // Restrict the ordinary scan to one file, leaving the trusted ID outside it.
                var replay=new Sources(cache,links,recentLimit:1);
                Check(replay.Recheck(track,token)?.Song?.Id==id, "verified track wins over a new same-length song");
                var resolved=replay.Resolve(track,null,false,false,token).GetAwaiter().GetResult();
                Check(resolved.Song?.Id==id, "offline lookup after restart");
                Write(first,id,131);
                Check(replay.Recheck(track,token)==null, "revalidate duration even on an ID match");
                File.Delete(first);
                Check(replay.Resolve(track,null,false,false,token).GetAwaiter().GetResult().Song==null,
                    "missing Apple data cannot be resurrected from the index");
                Check(File.ReadAllText(links)==raw, "lookups never change the index");
                File.WriteAllText(links,"{broken");
                File.SetLastWriteTimeUtc(other,DateTime.UtcNow);
                Check(new Sources(cache,links).Recheck(track,token)?.Song?.Id=="8123456789" &&
                    File.ReadAllText(links)=="{broken", "damaged index falls back without writing");
            }
            finally {
                File.Delete(first);
                File.Delete(other);
                File.Delete(links);
                if(Directory.Exists(cache))Directory.Delete(cache);
                if(Directory.Exists(root))Directory.Delete(root);
            }
        }

        internal static void TestTranscriptDurations()
        {
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"transcript-test-"+Guid.NewGuid().ToString("N"));
            string cache=Path.Combine(root,"cache");
            string links=Path.Combine(root,"apple-ids.json");
            string first=Path.Combine(cache,"syllable-lyrics-main.json");
            string other=Path.Combine(cache,"ttmlLyrics-other.json");
            const string id="9234567891", alternate="9234567892";
            var track=Track.From("Lanterns on the River","Test artist","Test album");
            track.Duration=231;
            var token=CancellationToken.None;
            var original=new[] { "窗边风铃轻轻响","远山云雾渐渐散","纸船穿过小石桥",
                "一排红灯照街角","蓝色雨伞留在车站","归鸟落在树枝上" };
            var transcript=new[] { "窗邊風鈴輕輕響","远山云雾渐渐散","紙船穿過小石橋",
                "一排紅燈照街角","蓝色雨伞留在车站","歸鳥落在樹枝上" };
            var different=new[] { "海岛升起白风帆","木门上有一只猫","背包里藏着地图",
                "穿过长长的隧道","停下脚步数星星","雪花铺满停车场" };
            void Write(string path,string songId,string duration,string[] text) {
                string ttml="<tt xml:lang='zh-CN'><body dur='"+duration+"s'>";
                for(int i=0;i<text.Length;i++) {
                    int start=19+i*40;
                    ttml+="<p begin='"+start+"s' end='"+(start+5)+"s'>"+text[i]+"</p>";
                }
                ttml+="</body></tt>";
                File.WriteAllText(path,new JavaScriptSerializer().Serialize(
                    new { data=new[] { new { id=songId,attributes=new { ttml } } } }));
            }
            try {
                Directory.CreateDirectory(cache);
                Write(first,id,"224.36",original);
                var source=new Sources(cache,links);
                Check(source.Recheck(track,token)==null, "fresh file alone cannot bridge a 6.64 second gap");
                Check(source.MatchTranscript(track,new[] {transcript[0],transcript[1]},token)==null,
                    "two distinct phrases do not establish a longer outro");
                Check(source.MatchTranscript(track,new[] {transcript[0],transcript[1],transcript[0],transcript[1],transcript[0],transcript[1]},token)==null,
                    "repeated cues do not increase confidence");
                Check(source.MatchTranscript(track,new[] {different[0],different[1],different[2],transcript[3],transcript[4],transcript[5]},token)==null,
                    "transient mixture of old and new lyrics is inconclusive");
                Write(other,alternate,"224.36",original);
                Check(source.MatchTranscript(track,transcript,token)==null, "same text across two recordings is ambiguous");
                File.Delete(other);
                Check(source.MatchTranscript(track,transcript,token,id)==null, "do not accept the previous recording during a skip");
                var match=source.MatchTranscript(track,transcript,token);
                Check(match?.Song?.Id==id && match.Song.Lines.Count==6 && !File.Exists(links),
                    "six distinctive Chinese cues identify a shorter TTML for an English title");
                source.RememberApple(track,match);
                Check(File.Exists(links), "explicitly confirmed short TTML is remembered");
                File.SetLastWriteTimeUtc(first,DateTime.UtcNow.AddDays(-1));
                Write(other,alternate,"231",different);
                var replay=new Sources(cache,links,recentLimit:1);
                Check(replay.Recheck(track,token)?.Song?.Id==id,
                    "confirmed older file beats a fresh exact-duration distractor on restart");
                File.Delete(other);
                Write(first,alternate,"224.36",original);
                Check(replay.Recheck(track,token)==null, "another recording cannot inherit a trusted file path");
                Write(first,id,"260",original);
                Check(replay.Recheck(track,token)==null && replay.MatchTranscript(track,transcript,token)==null,
                    "a much longer TTML is invalid even with matching ID and text");
            }
            finally {
                File.Delete(first);
                File.Delete(other);
                File.Delete(links);
                if(Directory.Exists(cache))Directory.Delete(cache);
                if(Directory.Exists(root))Directory.Delete(root);
            }
            Console.WriteLine("PASS verified transcript matches with shorter lyric duration and ambiguous recordings");
        }

        // Ten synthetic phrases across nearly four minutes. A single deliberately
        // inaccurate native timestamp should not bend the rest of the timeline.
        static MatchResult Recording(bool native, double offset=0, double scale=1, int outlier=-1)
        {
            var song=new Lyrics { Duration=250*scale+offset };
            for(int i=0;i<10;i++) {
                double t=(10+25*i)*scale+offset+(i==outlier ? 1.25 : 0);
                var line=new Line { Text="第"+i+"小节", Start=t, End=t+3*scale };
                if(native) line.Translation="译文"+i;
                else {
                    if(i==0)line.Translation="已有译文";
                    line.Words.Add(new Word { Index=0,Length=2,Start=t,End=t+1 });
                    line.Words.Add(new Word { Index=2,Length=2,Start=t+1.5,End=t+3 });
                }
                song.Lines.Add(line);
            }
            return new MatchResult(song,native ? "Apple Music" : "网易云音乐");
        }

        static void TestCalibration()
        {
            var online=Recording(false);
            var fixedResult=Sources.CalibrateAgainstApple(online,Recording(true,-1),
                out double shift,out double scale);
            Check(fixedResult!=online && Near(shift,-1) && Near(scale,1) &&
                Near(fixedResult.Song.Lines[0].Words[0].Start,9), "native line corrects late words");
            Check(fixedResult.TimedLines==online.TimedLines && fixedResult.Song.Lines[0].Translation=="已有译文" &&
                fixedResult.Song.Lines[1].Translation=="译文1", "keep timed words and fill missing translations");
            Check(Near(online.Song.Lines[0].Start,10) && online.Song.Lines[1].Translation=="",
                "calibration leaves the network cache untouched");

            foreach(double slope in new[]{.995,1.005}) {
                var native=Recording(true,.3,slope,3);
                var result=Sources.CalibrateAgainstApple(online,native,out shift,out scale);
                Check(Near(shift,.3) && Near(scale,slope), "robust drift estimate");
                double last=-1;
                for(int i=0;i<10;i++) {
                    var line=result.Song.Lines[i];
                    double start=10+25*i;
                    Check(Near(line.Start,start*slope+.3) && Near(line.End,(start+3)*slope+.3) &&
                        Near(line.Words[1].Start,(start+1.5)*slope+.3), "apply drift to words and lines");
                    Check(last<line.Start && line.Words[0].End<line.Words[1].Start &&
                        line.Words[1].Start<line.Words[1].End, "ordered timestamps and preserved rests");
                    last=line.End;
                }
                var upgraded=Sources.StableUpgrade(native,online);
                Check(upgraded.WordSync && Near(upgraded.Song.Lines[9].Start,235*slope+.3),
                    "network word upgrade uses the same drift correction");
                Check(Sources.CalibrateAgainstApple(result,native,out shift,out scale)==result &&
                    Near(shift,0) && Near(scale,1), "no cumulative adjustment");
            }
            var otherVersion=Recording(true,-3,1.025);
            Check(Sources.CalibrateAgainstApple(online,otherVersion,out shift,out scale)==online &&
                Near(shift,0) && Near(scale,1), "reject different tempo");
            Check(Sources.CalibrateAgainstApple(online,Recording(true,.03))==online, "ignore minor jitter");
            Check(Sources.CalibrateAgainstApple(online,Sample("Apple Music","[00:10]无关的内容"))==online,
                "reject unrelated native lyrics");
            Check(Sources.CalibrateAgainstApple(online,Recording(false,1))==online,
                "do not calibrate from a second external provider");
        }

        public static void Run()
        {
            const string apple = "Apple Music", cloud = "网易云音乐";
            const string original = "[00:10]晨风经过\n[00:10]Test translation\n[00:14]林中小路\n[00:18]山谷晴朗\n[00:22]";
            const string words = "[00:11]<00:11>晨风<00:12>经过<00:13>\n" +
                "[00:15]<00:15>林中<00:16>小路<00:17>\n" +
                "[00:19]<00:19>山谷<00:20>晴朗<00:21>\n[00:23]";
            var current = Sample(apple, original);
            var candidate = Sample(cloud, words);
            var aligned = Sources.StableUpgrade(current, candidate);
            Check(aligned != current && aligned.WordSync && aligned.Source == cloud, "constant delay accepted");
            var lines = aligned.Song.Lines;
            Check(Near(lines[0].Start, 10) && Near(lines[1].End, 18) && Near(lines[3].Start, 22),
                "line starts, ends and silent cue shift together");
            Check(Near(lines[2].Words[1].Start, 19) && Near(lines[2].Words[1].End, 20),
                "word boundaries shift together");
            Check(lines[0].Translation == "Test translation" && candidate.Song.Lines[0].Translation == "",
                "translation copied without mutating candidate");
            Check(Near(candidate.Song.Lines[0].Words[0].Start, 11) && current.Song.Lines[0].Words.Count == 0 &&
                lines[0].Words[0] != candidate.Song.Lines[0].Words[0], "independent cache objects");
            Check(Near(Sources.StableUpgrade(current, candidate).Song.Lines[0].Start, 10),
                "rechecking the same cache does not accumulate offsets");
            var early = Sample(cloud, "[offset:+2000]\n" + words);
            var late = Sources.StableUpgrade(current, early);
            Check(late.WordSync && Near(late.Song.Lines[1].Words[0].Start, 14), "existing LRC offset applied once");

            var split = Sample(cloud, "[00:11]<00:11>晨<00:11.50>风<00:12>\n[00:12]<00:12>经过<00:13>\n" +
                "[00:15]<00:15>林中<00:16>\n[00:16]<00:16>小路<00:17>\n" +
                "[00:19]<00:19>山谷<00:20>\n[00:20]<00:20>晴朗<00:21>");
            var more = Sources.StableUpgrade(current, split);
            Check(more.Song.Lines.Count == 6 && more.TimedLines == 1 && Near(more.Song.Lines[3].Start, 15), "one line split across cues");
            var joined = Sources.StableUpgrade(Sample(apple,
                "[00:10]晨风\n[00:11]经过\n[00:14]林中\n[00:15]小路\n[00:18]山谷\n[00:19]晴朗"), candidate);
            Check(joined.WordSync && Near(joined.Song.Lines[2].Start, 18), "line starts match internal words");
            var unstable = Sample(cloud, words.Replace("00:15", "00:13"));
            Check(Sources.StableUpgrade(current, unstable) == current, "inconsistent timing refused");
            Check(Sources.StableUpgrade(current, Sample(cloud, "[00:10]<00:10>完全不同的文本<00:14>")) == current,
                "unrelated text refused");
            Check(Sources.StableUpgrade(aligned, current) == aligned, "no downgrade to line-only timing");
            var manual = Sample("本地文件", original);
            Check(Sources.StableUpgrade(manual, candidate) == manual, "manual selection remains authoritative");
            var first = Sample("AMLL", original);
            var actual = Sample(apple, words);
            Check(Sources.CalibrateAgainstApple(manual, actual) == manual, "manual file not calibrated");
            var promoted = Sources.CalibrateAgainstApple(first, actual, out var shift, out var scale);
            Check(promoted.Source==apple && promoted.WordSync && Near(promoted.Song.Lines[0].Start,11) &&
                Near(shift,1) && Near(scale,1) && promoted.Song.Lines[0].Translation=="Test translation",
                "use native word timestamps and expose the old-to-new time map");
            var native = Sources.StableUpgrade(first, Sample(apple, words));
            Check(native.WordSync && native.Source == apple && Near(native.Song.Lines[0].Start, 10),
                "later native word data keeps the displayed timeline");
            var intro = Sources.StableUpgrade(first, Sample(apple, words), 4.5);
            Check(intro.WordSync && Near(intro.Song.Lines[0].Start, 11),
                "native word clock wins before singing starts");
            var partial = Sample(apple, "[00:10]<00:10>晨风<00:11>经过<00:12>\n[00:14]林中小路\n[00:18]山谷晴朗");
            Check(Sources.StableUpgrade(aligned, partial) == aligned, "preserve full word coverage");

            var track = Track.From("合成标题", "测试者", "测试专辑");
            track.Duration = 200;
            string key = Sources.CacheKey(track);
            track.Duration = 201;
            Check(key != Sources.CacheKey(track), "different masters cannot share timed cache");
            var overlapping = Lyrics.ParseTtml("<tt><body><p begin='10s' end='15s'>" +
                "<span begin='10s' end='12s'>甲</span><span begin='11s' end='12s'>乙</span>" +
                "<span begin='13s' end='14s'>丙</span></p></body></tt>").Lines[0].Words;
            Check(Near(overlapping[0].End, 11) && Near(overlapping[1].End, 12) &&
                Near(overlapping[2].Start, 13), "clip overlapping syllables, keep rests");
            TestCalibration();
            TestAppleLinks();
            TestTranscriptDurations();
            Console.WriteLine("PASS stable source upgrades, master isolation and overlapping syllables");
        }
    }
}
