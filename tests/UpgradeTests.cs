using System;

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
            Check(more.TimedLines == 6 && Near(more.Song.Lines[3].Start, 15), "one line split across cues");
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
            Console.WriteLine("PASS stable source upgrades, master isolation and overlapping syllables");
        }
    }
}
