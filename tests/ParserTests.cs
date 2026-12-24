using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    internal static class ParserTests
    {
        static void Check(bool ok, string test)
        {
            if (!ok) throw new Exception(test);
        }

        static void Validate(Lyrics song)
        {
            Check(song != null && song.Lines.Count > 0 && song.Duration > 0, "Empty document");
            double last = -1;
            foreach (var line in song.Lines)
            {
                Check(line.Start >= last && line.Start >= 0 && line.End > line.Start, "Line timings");
                last = line.Start;
                int index = 0;
                double time = -1;
                foreach (var w in line.Words)
                {
                    Check(w.Start >= time && w.End > w.Start, "Word timings");
                    Check(w.Index >= index && w.Length > 0 && w.Index + w.Length <= line.Text.Length, "Word bounds");
                    Check(!string.IsNullOrWhiteSpace(line.Text.Substring(w.Index, w.Length)), "Word blank");
                    index = w.Index + w.Length;
                    time = w.Start;
                }
            }
        }

        static void Ttml()
        {
            string ttml =
                "<tt xmlns='http://www.w3.org/ns/ttml' xmlns:a='urn:test' xml:lang='en'>" +
                "<head><metadata><translation type='subtitle' xml:lang='zh-Hans'>" +
                "<text for='A'>测试</text></translation></metadata></head>" +
                "<body dur='1:02.72'><div><p begin='30s' dur='500ms'>Three</p>" +
                "<p a:key='A' begin='00:00:05.123' end='7.2'>" +
                " <span begin='5.123' end='5.5'>One</span> <span begin='5.6' end='6'>🌠</span> " +
                "<span begin='6' end='7.2'>two</span><span a:role='x-bg'><span begin='6.5' end='7'>(bg)</span></span></p>" +
                "</div></body></tt>";
            var song = Lyrics.ParseTtml(ttml);
            Validate(song);
            var first = song.Lines[0];
            Check(song.Duration == 62.72 && song.Lines[1].End == 30.5, "Mixed clocks");
            Check(first.Text == "One 🌠 two" && first.Start == 5.123 && first.Translation == "测试", "Subtitle spacing");
            Check(first.Words.Count == 3 && first.Words[1].Length == 2 && first.Words[2].Index == 7, "UTF16 word ranges");

            var replaced = ttml.Replace("xml:lang='en'", "xml:lang='zh-Hant'").Replace("subtitle", "replacement")
                .Replace("测试", "<span begin='5.1' end='6'>简</span><span begin='6.2' end='7'>体</span>");
            string json = new JavaScriptSerializer().Serialize(new
            {
                data = new[] {new {id = "other", attributes = new {playParams = new {catalogId = 97}, ttmlLocalizations = replaced}}}
            });
            var apple = Lyrics.ParseApple(json);
            Validate(apple);
            Check(apple.Id == "97" && apple.Lines[0].Text == "简体" && apple.Lines[0].Words.Count == 2, "Simplified replacement");
            var plain = "<tt xml:lang='zh-Hant'><head><translation type='replacement' xml:lang='zh-Hans'>" +
                "<text for='L'>测试</text></translation></head><body><p id='L' begin='0' end='2'>" +
                "<span begin='0' end='1'>測</span><span begin='1' end='2'>試</span></p></body></tt>";
            Check(Lyrics.ParseTtml(plain).Lines[0].Words.Count == 2, "Source timing for aligned replacement");
            Check(Lyrics.ParseTtml(plain.Replace("测试", "测试多字")).Lines[0].Words.Count == 0, "Drop mismatched timing");
            string oldJson = new JavaScriptSerializer().Serialize(new { ttml, lyricsId = "123" });
            Check(Lyrics.ParseApple(oldJson).Id == "123", "Legacy metadata");
            Check(Lyrics.ParseTtml("<tt><body><p>none</p></body></tt>") == null, "No clock");
            Check(Lyrics.ParseTtml("<!DOCTYPE tt [<!ENTITY harmless 'text'>]>" + ttml) == null, "Prohibit DTD");
            Check(Lyrics.ParseApple("{broken") == null && Lyrics.ParseTtml("<tt>") == null, "Invalid input");
        }

        static void AppleVariants()
        {
            Lyrics Parse(string ttml, string ttmlLocalizations)
            {
                var song = Lyrics.ParseApple(new JavaScriptSerializer().Serialize(new
                {
                    data = new[] { new { id = "817", attributes = new { ttml, ttmlLocalizations } } }
                }));
                Validate(song);
                Check(song.Id == "817", "Variant preserves Apple ID");
                return song;
            }

            const string head = "<tt xml:lang='en'><head><translation type='subtitle' xml:lang='zh-Hans'>" +
                "<text for='A'>例句</text></translation></head><body>";
            const string timed = "<p begin='1' end='3'><span begin='1'>Test</span> " +
                "<span begin='1.72'>phrase</span></p>";
            const string row = "<p id='A' begin='1' end='3'>Test phrase</p>";
            const string end = "</body></tt>";
            const string original = "<tt><body>" + timed + end;
            const string localized = head + row + end;
            var first = Parse(original, localized).Lines[0];
            Check(first.Words.Count == 2 && first.Words[1].Start == 1.72 && first.Translation == "例句",
                "Localized line timing must not mask native words");
            Check(Parse(localized, original).Lines[0].Words.Count == 2, "Prefer richer localization");
            Check(Parse(original, localized.Replace("Test phrase", "Other words")).Lines[0].Translation == "",
                "Different text must not inherit a translation");
            Check(Parse(original, localized.Replace("begin='1'", "begin='2'")).Lines[0].Translation == "",
                "Repeated text at another time must not inherit a translation");
            Check(Parse(original, head + row + row + end).Lines[0].Translation == "",
                "Ambiguous simultaneous lines must not inherit a translation");
            Check(Parse(original, "<!DOCTYPE tt>" + localized).Lines[0].Words.Count == 2,
                "Prohibited DTD in one variant must not discard the other");
            Check(Parse("<tt>", localized).Lines[0].Translation == "例句", "Malformed original fallback");
            const string later = "<p begin='4' end='6'>Next test</p>";
            const string laterTimed = "<p begin='4' end='6'><span begin='4'>Next</span> " +
                "<span begin='5'>test</span></p>";
            var mixed = Parse("<tt><body>" + timed + later + end, head + row + laterTimed + end);
            Check(mixed.Lines.All(l => l.Words.Count == 2) && mixed.Lines[0].Translation == "例句",
                "Complementary Apple timings for identical rows");
        }

        static void Lrc()
        {
            string lrc = "\uFEFF[ar:Test]\r\n[00:15.5][0:03.50]两次出现\r\n[00:08]\n" +
                "[00:10:500] <00:10.50>Hi <00:11.0>there <00:12.500>\n[00:10.50]译文\n" +
                "[offset:+500]";
            var song = Lyrics.ParseLrc(lrc);
            Validate(song);
            Check(song.Lines.Count == 4 && song.Lines[0].Start == 3 && song.Lines[3].Start == 15, "Offset and repeated line");
            Check(song.Lines[1].Text == "" && song.Lines[1].Start == 7.5, "Interlude");
            var line = song.Lines[2];
            Check(line.Translation == "译文" && line.Text == "Hi there", "Translation");
            Check(line.Words[1].Start == 10.5 && line.Words[1].End == 12 && line.Words[1].Index == 3, "Enhanced LRC");
            Check(Lyrics.ParseLrc("[offset:-100]\n[00:00.0]Hi").Lines[0].Start == .1, "Negative offset");
            Check(Lyrics.ParseLrc("[ar:Test]\nnot timed\n[00:00]") == null, "Ignore metadata-only LRC");
        }

        static void Cache(string dir)
        {
            int files = 0, lines = 0, words = 0, withWords = 0, subtitles = 0;
            foreach (string path in Directory.EnumerateFiles(dir, "syllable-lyrics*.json", SearchOption.AllDirectories))
            {
                var song = Lyrics.ParseApple(File.ReadAllText(path));
                Validate(song);
                Check(song.Id.Length > 0, "Cache ID");
                files++;
                lines += song.Lines.Count;
                words += song.Lines.Sum(l => l.Words.Count);
                if (song.Lines.Any(l => l.Words.Count > 0)) withWords++;
                if (song.Lines.Any(l => l.Translation.Length > 0)) subtitles++;
            }
            Check(files > 0, "No matching lyric fixtures in the supplied folder");
            Console.WriteLine($"Fixtures parsed: files={files}, lines={lines}, words={words}, word-level={withWords}, translated={subtitles}");
        }

        public static void Main(string[] args)
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Ttml();
            AppleVariants();
            Lrc();
            Console.WriteLine("Synthetic TTML, Apple JSON, LRC passed");
            // Read an external fixture directory only when its path was explicitly supplied.
            if (args.Length == 0) return;
            if (args.Length != 2 || args[0] != "--cache" || string.IsNullOrWhiteSpace(args[1]))
                throw new ArgumentException("Usage: ParserTests [--cache <fixture-directory>]");
            Cache(args[1]);
        }
    }
}
