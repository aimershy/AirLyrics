using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace AirLyrics
{
    internal sealed class Word
    {
        public double Start, End;
        public int Index, Length; // UTF-16 range in Line.Text.
    }

    internal sealed class Line
    {
        public double Start, End;
        public string Text = "", Translation = "";
        public List<Word> Words = new List<Word>();
    }

    internal sealed class Lyrics
    {
        public string Id = "";
        public double Duration;
        public List<Line> Lines = new List<Line>();

        const int MaxChars = 4 * 1024 * 1024;
        const int MaxLines = 20000;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static object Field(object obj, string key) =>
            obj is IDictionary<string, object> dict && dict.TryGetValue(key, out object val) ? val : null;

        public static Lyrics ParseApple(string json) => ParseApple(json,out _);

        // Some responses carry only a lyric resource ID. Keep that distinction
        // available to bulk indexing, which has no playing track for comparison.
        internal static Lyrics ParseApple(string json,out string catalogId)
        {
            catalogId=null;
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaxChars) return null;
            try
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = MaxChars, RecursionLimit = 48 };
                var root = serializer.DeserializeObject(json.TrimStart('\uFEFF'));
                var data = Field(root, "data") as IList;
                object first = data != null && data.Count > 0 ? data[0] : root;
                object attr = Field(first, "attributes") ?? first;
                var song = AppleTtml(Field(attr, "ttml") as string, Field(attr, "ttmlLocalizations") as string);
                if (song == null) return null;
                var play = Field(attr, "playParams");
                catalogId=Convert.ToString(Field(play,"catalogId"),Inv)?.Trim();
                foreach (var candidate in new[] { Field(play, "catalogId"), Field(first, "id"),
                         Field(play, "id"), Field(attr, "lyricsId"), Field(root, "lyricsId") })
                {
                    string id = Convert.ToString(candidate, Inv)?.Trim();
                    if (!string.IsNullOrEmpty(id)) { song.Id = id; break; }
                }
                return song;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException ||
                                      e is FormatException || e is OverflowException || e is XmlException)
            {
                return null;
            }
        }

        // Both Apple documents can be valid while only one has syllable timing.
        // A single wrapper span or several spans at one onset still give line timing.
        static int TimedSpans(Line line)
        {
            int count = 0;
            double previous = -1;
            foreach (var word in line.Words)
            {
                if (word.Start <= previous) continue;
                for (int i = word.Index; i < word.Index + word.Length; i++)
                {
                    if (!char.IsLetterOrDigit(line.Text, i)) continue;
                    previous = word.Start;
                    count++;
                    break;
                }
            }
            return count >= 2 ? count : 0;
        }

        static Lyrics AppleTtml(string original, string localized)
        {
            var source = ParseTtml(original);
            if (original == localized) return source;
            var variant = ParseTtml(localized);
            if (source == null || variant == null) return source ?? variant;

            static (int Rows, int Spans) Coverage(Lyrics song)
            {
                int rows = 0, spans = 0;
                foreach (var line in song.Lines)
                {
                    int count = TimedSpans(line);
                    if (count > 0) { rows++; spans += count; }
                }
                return (rows, spans);
            }
            // Keep the localized rendering on a tie. Never join by row number:
            // one version can omit a verse or split a repeated chorus differently.
            bool preferSource = Coverage(source).CompareTo(Coverage(variant)) > 0;
            var best = preferSource ? source : variant;
            var other = preferSource ? variant : source;
            var byStart = other.Lines.ToLookup(l => l.Start);
            foreach (var group in best.Lines.GroupBy(l => l.Start))
            {
                var matches = byStart[group.Key];
                if (group.Count() != 1 || matches.Count() != 1) continue;
                var line = group.First();
                var match = matches.First();
                if (line.Text != match.Text) continue;
                if (line.Translation == "") line.Translation = match.Translation;
                if (line.End == match.End && TimedSpans(match) > TimedSpans(line))
                    line.Words = match.Words;
            }
            return best;
        }

        static string Attr(XElement element, string name) =>
            element.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value ?? "";

        // TTML permits seconds, mm:ss.fff, hh:mm:ss.fff and unit-suffixed offsets.
        static double Time(string value)
        {
            string text = value.Trim();
            if (text.Length == 0 || text.Length > 32) return -1;
            double factor = 1;
            if (text.EndsWith("ms", StringComparison.Ordinal)) { factor = .001; text = text.Substring(0, text.Length - 2); }
            else if ("hms".Contains(text.Last()))
            {
                factor = text.Last() == 'h' ? 3600 : text.Last() == 'm' ? 60 : 1;
                text = text.Substring(0, text.Length - 1);
            }
            var parts = text.Split(':');
            if (parts.Length > 3) return -1;
            double total = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                var style = i == parts.Length - 1 ? NumberStyles.AllowDecimalPoint : NumberStyles.None;
                if (!double.TryParse(parts[i], style, Inv, out double part) || !(part >= 0)) return -1;
                total = total * 60 + part;
            }
            return total * factor < 864000 ? total * factor : -1;
        }

        static bool Chinese(string lang) => lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ||
                                             lang.StartsWith("cmn", StringComparison.OrdinalIgnoreCase);

        static Dictionary<string, XElement> LocalizedText(XElement root, string type)
        {
            var result = new Dictionary<string, XElement>(StringComparer.Ordinal);
            var translations = root.Descendants().Where(e => e.Name.LocalName == "translation"
                && Attr(e, "type") == type && Chinese(Attr(e, "lang")))
                .OrderByDescending(e => Regex.IsMatch(Attr(e, "lang"), @"^zh-(Hans|CN|SG)", RegexOptions.IgnoreCase));
            foreach (var translation in translations)
            foreach (var row in translation.Elements().Where(e => e.Name.LocalName == "text"))
            {
                string key = Attr(row, "for").TrimStart('#');
                if (key != "" && !result.ContainsKey(key) && !string.IsNullOrWhiteSpace(row.Value))
                    result.Add(key, row);
            }
            return result;
        }

        // Preserve word gaps between adjacent spans. Background vocals can overlap the lead
        // with a different clock, so exclude them from the single foreground highlight.
        static Line ReadLine(XElement element)
        {
            var line = new Line();
            var sb = new StringBuilder();
            foreach (var node in element.DescendantNodes())
            {
                if (node is XElement br && br.Name.LocalName == "br") { sb.Append(' '); continue; }
                if (!(node is XText text)) continue;
                if (node.Ancestors().TakeWhile(a => a != element).Any(a => Attr(a, "role") == "x-bg")) continue;
                int start = sb.Length;
                foreach (char c in text.Value)
                {
                    if (!char.IsWhiteSpace(c)) sb.Append(c);
                    else if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
                }
                int end = sb.Length;
                while (start < end && sb[start] == ' ') start++;
                while (end > start && sb[end - 1] == ' ') end--;
                if (end <= start || node.Parent.Name.LocalName != "span") continue;
                double begin = Time(Attr(node.Parent, "begin"));
                double stop = Time(Attr(node.Parent, "end"));
                if (begin >= 0)
                    line.Words.Add(new Word { Start = begin, End = stop, Index = start, Length = end - start });
            }
            line.Text = sb.ToString().TrimEnd();
            return line;
        }

        public static Lyrics ParseTtml(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml) || xml.Length > MaxChars) return null;
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                MaxCharactersInDocument = MaxChars, IgnoreComments = true
            };
            XElement root;
            try
            {
                using (var reader = XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF')), settings))
                    root = XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root;
            }
            catch (XmlException) { return null; }
            var body = root?.Elements().FirstOrDefault(e => e.Name.LocalName == "body");
            if (body == null) return null;
            var song = new Lyrics { Duration = Math.Max(0, Time(Attr(body, "dur"))) };
            bool chinese = Chinese(Attr(root, "lang"));
            var localized = LocalizedText(root, chinese ? "replacement" : "subtitle");
            foreach (var p in body.Descendants().Where(e => e.Name.LocalName == "p"))
            {
                string key = Attr(p, "key");
                if (key == "") key = Attr(p, "id");
                localized.TryGetValue(key, out var translated);
                var line = ReadLine(chinese && translated != null ? translated : p);
                // Some simplified variants carry only text. Reuse the source timings only
                // if both variants have the same UTF-16 character boundaries and spacing.
                if (chinese && translated != null && line.Words.Count == 0)
                {
                    var source = ReadLine(p);
                    if (source.Text.Length == line.Text.Length && source.Text.Zip(line.Text,
                        (a, b) => a == b || (a >= '\u3400' && a <= '\u9fff' && b >= '\u3400' && b <= '\u9fff')).All(b => b))
                        line.Words = source.Words;
                }
                if (line.Text == "") continue;
                if (!chinese && translated != null) line.Translation = ReadLine(translated).Text;
                line.Start = Time(Attr(p, "begin"));
                line.End = Time(Attr(p, "end"));
                if (line.Start < 0) line.Start = line.Words.FirstOrDefault()?.Start ?? -1;
                if (line.Start < 0) continue;
                if (line.End < 0)
                {
                    double dur = Time(Attr(p, "dur"));
                    line.End = dur > 0 ? line.Start + dur : line.Words.LastOrDefault()?.End ?? -1;
                }
                if (song.Lines.Count >= MaxLines) return null;
                song.Lines.Add(line);
            }
            return song.Finish();
        }

        const string Stamp = @"(?<m>[0-9]{1,4}):(?<s>[0-5]?[0-9])(?:[.:,](?<f>[0-9]{1,3}))?";
        static readonly Regex LineTime = new Regex(@"\G\s*\[" + Stamp + @"\]");
        static readonly Regex WordTime = new Regex("<" + Stamp + ">");
        static readonly Regex Offset = new Regex(@"\[\s*offset\s*:\s*([+-]?[0-9]{1,7})\s*\]", RegexOptions.IgnoreCase);

        static double Seconds(Match match, double offset) => Math.Max(0,
            int.Parse(match.Groups["m"].Value, Inv) * 60 + int.Parse(match.Groups["s"].Value, Inv)
            + int.Parse(match.Groups["f"].Value.PadRight(3, '0'), Inv) / 1000.0 - offset);

        static Line ReadLrcLine(string text, double start, double offset)
        {
            var line = new Line { Start = start };
            var sb = new StringBuilder();
            var tag = WordTime.Match(text);
            if (!tag.Success) { line.Text = text.Trim(); return line; }
            sb.Append(text.Substring(0, tag.Index));
            while (tag.Success)
            {
                var next = tag.NextMatch();
                int from = tag.Index + tag.Length;
                int to = next.Success ? next.Index : text.Length;
                string chunk = text.Substring(from, to - from);
                if (sb.Length == 0) chunk = chunk.TrimStart();
                if (!string.IsNullOrWhiteSpace(chunk))
                    line.Words.Add(new Word
                    {
                        Start = Seconds(tag, offset), End = next.Success ? Seconds(next, offset) : -1,
                        Index = sb.Length + chunk.Length - chunk.TrimStart().Length, Length = chunk.Trim().Length
                    });
                sb.Append(chunk);
                tag = next;
            }
            line.Text = sb.ToString().TrimEnd();
            return line;
        }

        public static Lyrics ParseLrc(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.Length > MaxChars) return null;
            var song = new Lyrics();
            var times = new Dictionary<double, Line>();
            // In LRC a positive [offset] advances the lyrics.
            var shift = Offset.Match(raw);
            double offset = shift.Success ? int.Parse(shift.Groups[1].Value, Inv) / 1000.0 : 0;
            foreach (var row in raw.TrimStart('\uFEFF').Split('\r', '\n'))
            {
                var matches = LineTime.Matches(row);
                if (matches.Count == 0) continue;
                if (matches.Count > 512 || times.Count + matches.Count > MaxLines) return null;
                var last = matches[matches.Count - 1];
                var text = row.Substring(last.Index + last.Length).Trim();
                if (text.Length > 16384) return null;
                foreach (Match match in matches)
                {
                    double start = Seconds(match, offset);
                    var line = ReadLrcLine(text, start, offset);
                    if (!times.TryGetValue(start, out var previous) || previous.Text == "")
                        times[start] = line;
                    else if (line.Text != "" && line.Text != previous.Text && previous.Translation == "")
                        previous.Translation = line.Text;
                }
            }
            song.Lines.AddRange(times.Values);
            return song.Finish();
        }

        Lyrics Finish()
        {
            if (!Lines.Any(l => l.Text != "")) return null;
            Lines = Lines.OrderBy(l => l.Start).ToList();
            for (int i = 0; i < Lines.Count; i++)
            {
                var l = Lines[i];
                if (l.End <= l.Start)
                {
                    double next = i + 1 < Lines.Count ? Lines[i + 1].Start : Duration;
                    l.End = next > l.Start ? next : l.Start + 5;
                }
                // A monotone mask cannot follow out-of-order words. Keep line sync if malformed.
                for (int j = 0; j < l.Words.Count; j++)
                {
                    var w = l.Words[j];
                    if (j > 0 && w.Start < l.Words[j - 1].Start) { l.Words.Clear(); break; }
                    if (w.End <= w.Start)
                        w.End = Math.Max(w.Start + .001, j + 1 < l.Words.Count ? l.Words[j + 1].Start : l.End);
                    // A sustained note may still be sounding as the next word begins.
                    // The left-to-right highlight must be free to follow that new onset.
                    if (j + 1 < l.Words.Count && w.End > l.Words[j + 1].Start)
                        w.End = Math.Max(w.Start + .001, l.Words[j + 1].Start);
                }
            }
            if (Duration <= 0) Duration = Lines.Max(l => l.End);
            return this;
        }
    }
}
