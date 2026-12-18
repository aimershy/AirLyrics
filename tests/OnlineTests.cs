using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    internal static class OnlineTests
    {
        private const string Line = "[00:02.42]Test line";
        private static void Check(bool result, string test)
        {
            if (!result) throw new Exception("Failed: " + test);
            Console.WriteLine("PASS " + test);
        }

        private static object Hit(string title, string artist, string album, double duration, string lrc = Line)
            => new { trackName = title, artistName = artist, albumName = album, duration, syncedLyrics = lrc };

        private static string Json(params object[] hits) => new JavaScriptSerializer().Serialize(hits);

        public static async Task<int> Main(string[] args)
        {
            try { await RunTests(args); return 0; }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.GetType().Name + ": " + ex.Message);
                if (ex.InnerException != null) Console.Error.WriteLine(ex.InnerException.Message);
                return 1;
            }
        }

        private static async Task RunTests(string[] args)
        {
            string sample = Json(Hit("纸船飞过云层", "云朵实验组", "风与海", 170.125));
            Check(Online.SelectBest(sample, "紙船飛過雲層", "雲朵實驗組", "風與海", 180) == Line, "Traditional/Simplified");
            Check(Online.SelectBest(sample, "纸船飞过云层", "云朵实验组", "", 0) == Line, "Unknown duration");
            Check(Online.SelectBest(sample, "纸船飞过云层", "其他人", "", 180) == null, "Wrong artist");
            Check(Online.SelectBest(sample, "纸船飞过云层", "云朵实验组", "", 150) == null, "Lyrics overrun");
            Check(Online.SelectBest(sample, "纸船飞过云层", "云朵实验组", "", 480) == null, "Recording too long");
            Check(Online.SelectBest(sample, "纸船飞过云层 (Live)", "云朵实验组", "", 180) == null, "Live vs studio");
            string wrongMix = Json(Hit("纸船飞过云层 (Remix摇滚版)", "云朵实验组", "", 132.42));
            Check(Online.SelectBest(wrongMix, "纸船飞过云层", "云朵实验组", "", 136) == null, "Reject remix");
            var english = Json(Hit("ABC! (feat. Sample B of The Tests)", "Sample A", "Demo", 185.8));
            Check(Online.SelectBest(english, "ＡＢＣ！", "sample a & Sample B", "demo", 193) == Line,
                "Guest credit, case and width");
            string ranking = Json(Hit("Song", "Band", "Compilation", 199, "[00:05]Other"),
                Hit("Song", "Band", "Album", 187), Hit("Song", "Band", "Album", 193, "Plain text"));
            Check(Online.SelectBest(ranking, "Song", "Band", "Album", 200) == Line, "Local album ranking");
            Check(Online.SelectBest(Json(Hit("Song", "Band", "", 100, "[00:01.00] \r\nplain text")),
                "Song", "Band", "", 100) == null, "Empty or untimed lyrics");
            Check(Online.Key("　ＡＢＣ・風與海！") == "abc风与海" && Online.Key(null) == "", "Shared metadata key");
            Check(Online.SelectBest(Json(Hit("Song", "Band", "", 100, Line + new string('x', 131072))),
                "Song", "Band", "", 100) == null, "Oversized lyric rejected");
            Check(Online.SelectBest("[]", "Song", "Band", "", 100) == null, "No match");
            Check(await Online.FindAsync("Song", "", "", 0, CancellationToken.None) == null, "Missing artist");
            try
            {
                await Online.FindAsync("Song", "Band", "", 0, new CancellationToken(true));
                throw new Exception("Canceled lookup completed");
            }
            catch (OperationCanceledException) { Check(true, "Pre-canceled lookup"); }

            // Optional smoke tests use fixed public metadata only. No lyric text is logged.
            if (Array.IndexOf(args, "--online") < 0) return;
            using (var cancel = new CancellationTokenSource())
            {
                var lookup = Online.FindAsync("晴天", "周杰伦", "叶惠美", 269, cancel.Token);
                cancel.Cancel();
                try { await lookup; throw new Exception("In-flight cancellation ignored"); }
                catch (OperationCanceledException) { Check(true, "In-flight cancellation"); }
            }
            foreach (var recording in new[] {
                ("晴天", "周杰倫", "葉惠美", 269),
                ("ME!", "Taylor Swift & Brendon Urie", "Lover", 193)
            })
            {
                string lrc = await Online.FindAsync(recording.Item1, recording.Item2, recording.Item3, recording.Item4,
                    CancellationToken.None);
                Check(lrc != null && Regex.Matches(lrc, @"\[\d+:\d{2}").Count > 5, "AMLL response");
            }
        }
    }
}
