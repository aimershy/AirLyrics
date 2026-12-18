using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AirLyrics
{
    internal static class SpacingTests
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new Exception("Caption spacing: " + reason);
        }

        static void Near(double actual, double expected, double tolerance, string reason)
        {
            Check(Math.Abs(actual - expected) <= tolerance,
                $"{reason}, expected {expected:0.##} ± {tolerance:0.##}, got {actual:0.##}");
        }

        public static void Run()
        {
            // Reuse the same caption, preferences and line. Only the spacing changes at first.
            var prefs = new Preferences { Size = 34, Theme = 1, Second = false, Highlight = true };
            Near(prefs.Spacing, 2, .001, "default");
            var caption = new Caption();
            var timed = Lyrics.ParseLrc(
                "[00:10]<00:10>风过<00:10.50><00:11.50>林间<00:12><00:12.75>云开日暖<00:14>\n[00:14]").Lines[0];
            Check(timed.Words.Count == 3 && timed.Text.Length == 8, "synthetic word ranges");

            double Edge(Line line, double stamp, double gap, double room = 800)
            {
                prefs.Spacing = gap;
                caption.Set(line.Text, "", line, stamp, prefs, room);
                Check(caption.TextWidth > 0 && caption.TextWidth <= room - 42 + 1,
                    "line outside its layout area");
                double edge = caption.HighlightEdge;
                Check(edge >= -3.1 && edge <= caption.TextWidth + 3, "invalid sweep boundary");
                return edge;
            }

            double originalEdge = Edge(timed, 12.20, 0);
            double originalWidth = caption.TextWidth;
            foreach (double gap in new[] { .5, 2, 8, 0 })
            {
                double marker = Edge(timed, 12.20, gap);
                Near(caption.TextWidth, originalWidth + 7 * gap, 1.5, "seven Chinese gaps");
                // Four characters have finished. The mask should stop near the middle and
                // stay there during the rest instead of following the estimated line clock.
                Near(marker, caption.TextWidth / 2, gap + 2, "fourth character boundary");
                Near(Edge(timed, 12.65, gap), marker, .3, "word pause");
                if (gap == 8) Check(marker > originalEdge + 16, "stale word coordinates");
                if (gap == 0) Near(marker, originalEdge, .5, "reset spacing");
            }
            Check(Edge(timed, 13.50, 8) > caption.TextWidth * .72, "last word movement");
            Near(Edge(timed, 14, 8), caption.TextWidth + 2, .5, "last word finish");
            Check(Edge(timed, 9.8, 8) <= 0, "seek before first word");

            // Same text and font but no word stamps. A four-second line uses the linear sweep.
            var plain = new Line { Start = 10, End = 14, Text = timed.Text };
            foreach (double gap in new[] { 8, 0, 2.5 })
            {
                foreach (double fraction in new[] { .25, .50, .75, 1.0 })
                {
                    double edge = Edge(plain, 10 + 4 * fraction, gap);
                    Near(edge, fraction * (caption.TextWidth + 2), 1, "line sweep at " + fraction);
                }
            }

            // Five text elements, despite the combining accent and the surrogate pair.
            var mixed = new Line { Start = 0, End = 4, Text = "中A\u0301b\U0001F31F文" };
            Edge(mixed, 2, 0);
            double mixedWidth = caption.TextWidth;
            Edge(mixed, 2, 8);
            Near(caption.TextWidth - mixedWidth, 4 * 8, 3, "text element spacing");

            const int width = 340, height = 128;
            prefs.Size = 54;
            var longLine = new Line { Start = 0, End = 4, Text =
                string.Concat(Enumerable.Repeat("星空 Wind e\u0301 \U0001F469\u200D\U0001F4BB ", 32)) };
            foreach (double gap in new[] { 0, 8 })
            {
                Edge(longLine, 2, gap, width);
                // Synchronous off-screen layout. No window, timer, player or saved settings.
                caption.Measure(new Size(width, height));
                caption.Arrange(new Rect(0, 0, width, height));
                caption.UpdateLayout();
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(caption);
                var pixels = new byte[width * height * 4];
                bitmap.CopyPixels(pixels, width * 4, 0);
                int visible = 0;
                for (int i = 3; i < pixels.Length; i += 4)
                {
                    if (pixels[i] < 180) continue; // Ignore shadow and the transparent hit area.
                    int x = (i / 4) % width;
                    Check(x >= 3 && x < width - 3, "long mixed caption touches the window edge");
                    visible++;
                }
                Check(visible > 10, "long mixed caption rendered no glyphs");
            }
            Console.WriteLine("PASS caption spacing, word rests, estimated sweep and mixed text layout");
        }
    }
}
