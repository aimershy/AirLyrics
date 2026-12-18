using System;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using AirLyrics;

internal static class CloudTests
{
    static int passed;
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAILED: " + name);
        passed++;
    }

    const string Mandarin = "纸船飞过云层", Traditional = "紙船飛過雲層";
    const string Credit = "云朵实验组", Romanized = "Yunduo Test Group";
    const long SampleId = 4_500_000_001;
    static string Song(long id, string artist, int ms, string title = Mandarin, string album = "合成测试集") =>
        $@"{{""id"":{id},""name"":""{title}"",""artists"":[{{""name"":""{artist}""}}],
             ""album"":{{""name"":""{album}""}},""duration"":{ms}}}";
    static string Search(params string[] songs) =>
        @"{""code"":200,""result"":{""songs"":[" + string.Join(",", songs) + "]}}";
    static string Record(string words, string plain = "[00:01.00]Fallback", string translated = null) =>
        new JavaScriptSerializer().Serialize(new {
            code = 200, yrc = new { lyric = words }, lrc = new { lyric = plain },
            ytlrc = new { lyric = translated }, tlyric = new { lyric = "[00:03.450]备选译文" }
        });

    public static int Main(string[] args)
    {
        try { Run(args).GetAwaiter().GetResult(); return 0; }
        catch (Exception e)
        {
            Console.Error.WriteLine("Failure after {0} tests.", passed);
            for (; e != null; e = e.InnerException)
                Console.Error.WriteLine("{0}: {1}", e.GetType().FullName, e.Message);
            return 1;
        }
    }

    static async Task Run(string[] args)
    {
        string best = Song(SampleId, Credit, 180125), other = Song(2, Credit, 180975);
        string sample = Search(other, Song(3, Credit, 180000, Mandarin+" (Live)"), best,
            Song(4, Credit, 180000, album: "样本演唱会"));
        long Match(string json, string singer = Romanized, double seconds = 180) =>
            CloudLyrics.SelectTrack(json, Traditional, singer, "", seconds);
        Check(Match(sample) == SampleId, "romanized credit, closest recording and 64-bit ID");
        Check(Match(sample, "雲朵實驗組") == SampleId, "traditional artist");
        Check(Match(sample, "其他歌手") == 0, "different singer");
        Check(Match(Search(best, Song(5, "其他歌手", 180050))) == 0, "ambiguous cover");
        Check(Match(sample, seconds: 0) == 0, "no cross-script guess without duration");
        Check(Match(sample, seconds: 178) == 0, "cross-script duration gap");
        Check(Match(Search(Song(1, Credit, 180125, Mandarin+" (DJ版)")), Credit) == 0, "variant");
        Check(Match(Search()) == 0, "no results");
        var ids = CloudLyrics.SelectTracks(Search(other, best, Song(6, Credit, 180125),
            Song(7, Credit, 180125), Song(8, Credit, 180125)), Traditional, Romanized, "", 180);
        Check(ids.SequenceEqual(new long[] { SampleId, 6, 7 }), "only three matching recordings");
        Check(CloudLyrics.ExtractLyrics(@"{""code"":200,""lrc"":{""lyric"":""plain text""}}") == null,
            "no timestamps");
        Check(CloudLyrics.ExtractLyrics(@"{""code"":200,""nolyric"":true}") == null, "instrumental");
        Check(CloudLyrics.ExtractLyrics(@"{""code"":200,""lrc"":{""lyric"":""[00:01.200]hello""},
            ""tlyric"":{""lyric"":""[00:01.20]你好\n[00:03.00]无匹配""}}") == "[00:01.200]hello\n[00:01.20]你好",
            "same time translation");
        string timed = Record(
            "{\"t\":0,\"c\":[]}\n[0,500](0,200,0)歌(200,300,0)名\n" +
            "[500,1500](500,500,0)作词：(1000,1000,0)测试\n" +
            "[3450,7800](3450,170,0)One (3870,450,0)two\n" +
            "[11250,7000](11250,320,0)测(11570,200,0)试",
            translated: "[00:03.450]译文\n[00:05.000]不应出现");
        string converted = CloudLyrics.ExtractLyrics(timed, true, "歌名");
        var read = Lyrics.ParseLrc(converted);
        Check(read != null && read.Lines.Count == 4 && read.Lines[0].Text == "One two", "metadata and spacing");
        var first = read.Lines[0];
        Check(first.Translation == "译文" && first.Words.Count == 2 && first.Words[1].Index == 4,
            "translation and text ranges");
        Check(Math.Abs(first.Words[0].End - 3.620) < .0001 &&
            Math.Abs(first.Words[1].Start - 3.870) < .0001, "intra-line pause");
        Check(Math.Abs(first.Words[1].End - 4.32) < .0001 && read.Lines[1].Text == "" &&
            read.Lines[2].Text == "测试", "interlude cue");
        Check(read.Lines[3].Text == "" && Math.Abs(read.Lines[3].Start - 11.77) < .0001,
            "stop at last word before extended instrumental outro");
        string whole = Record("[100,2600](100,2600,0)Whole line");
        Check(CloudLyrics.ExtractLyrics(whole, true) == null &&
            CloudLyrics.ExtractLyrics(whole) == "[00:01.00]Fallback", "reject fake per-word timing");
        Check(CloudLyrics.ExtractLyrics(Record("[50,300](120,10,0)bad(70,100,0)order"), true) == null,
            "reject reversed timestamps");
        Check(CloudLyrics.ExtractLyrics(Record(null, "{\"t\":0}\n[00:00]作曲: 示例\n[00:01]正文")) ==
            "[00:01]正文", "plain fallback skips credits");
        try { Match(@"{""code"":429}"); throw new Exception("service limit ignored"); }
        catch (HttpRequestException) { passed++; }
        try
        {
            await CloudLyrics.FindAsync(Traditional, Romanized, "", 180, new CancellationToken(true));
            throw new Exception("cancellation ignored");
        }
        catch (OperationCanceledException) { passed++; }
        // Optional network probe takes its own public metadata. No playback or cache access.
        if (args.Length > 0 && args[0] == "--live")
        {
            if ((args.Length != 4 && args.Length != 5) || (args.Length == 5 && args[4] != "--words") ||
                !double.TryParse(args[3], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds) ||
                !(seconds > 0 && seconds < 86400))
                throw new ArgumentException("Usage: CloudTests --live <title> <artist> <seconds> [--words]");
            bool wordsOnly = args.Length == 5;
            var lrc = wordsOnly
                ? await CloudLyrics.FindWordsAsync(args[1], args[2], "", seconds, CancellationToken.None)
                : await CloudLyrics.FindAsync(args[1], args[2], "", seconds, CancellationToken.None);
            var live = Lyrics.ParseLrc(lrc);
            Check(live != null && live.Lines.Any(l => l.Text != "" && l.Start < seconds), "live timing");
            if (wordsOnly) Check(live.Lines.Any(l => l.Words.Count > 1), "live word sync");
            Console.WriteLine("Live sample: {0} timed lines.", live.Lines.Count);
        }
        Console.WriteLine("{0} cloud tests passed.", passed);
    }
}
