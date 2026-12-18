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

        // Force the same WPF measure, arrange and draw path as the overlay, without a window.
        static byte[] Render(Caption caption, int width, int height)
        {
            caption.Measure(new Size(width, height));
            caption.Arrange(new Rect(0, 0, width, height));
            caption.UpdateLayout();
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(caption);
            var pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);
            return pixels;
        }

        static void CheckFonts()
        {
            const int width = 800;
            var prefs = new Preferences { Size = 40, Spacing = 3, Theme = 1, Second = false, Highlight = true };
            Check(prefs.FontName == "", "default font selection");
            var caption = new Caption();
            var song = Lyrics.ParseLrc("[00:01]<00:01>iiiiii<00:02><00:03>WWW春日<00:04>");
            var line = song.Lines[0];
            var mono = Fonts.SystemFontFamilies.FirstOrDefault(f =>
                f.Source == "Consolas" || f.Source == "Courier New" || f.Source == "Lucida Console");
            Check(mono != null, "Windows monospace test font missing");

            (double width, double marker, byte[] pixels) Sample(string name)
            {
                prefs.FontName = name;
                caption.Set(line.Text, "", line, 2.5, prefs, width);
                var image = Render(caption, width, (int)Caption.RequiredHeight(prefs));
                return (caption.TextWidth, caption.HighlightEdge, image);
            }

            var original = Sample("");
            var selected = Sample(mono.Source);
            Check(selected.marker > original.marker + 12, "font did not move the six-i word boundary");
            Check(Math.Abs(selected.width - original.width) > 3, "font did not reflow mixed text");
            Check(!selected.pixels.SequenceEqual(original.pixels), "font selection did not change the rendered image");
            int blueEnd = -1, whiteStart = width;
            for (int i = 0; i < selected.pixels.Length; i += 4)
            {
                int b = selected.pixels[i], r = selected.pixels[i + 2], x = i / 4 % width;
                if (b > 140 && b - r > 50) blueEnd = Math.Max(blueEnd, x);
                if (r > 160 && Math.Abs(b - r) < 16) whiteStart = Math.Min(whiteStart, x);
            }
            double cut = Math.Round((width - selected.width) * .5) + selected.marker;
            Check(blueEnd > cut - 20 && blueEnd <= cut + 1 && whiteStart >= cut - 1 && whiteStart < cut + 24,
                "rendered word colors disagree with the selected font's highlight boundary");
            caption.Set("iiiiii", "", null, 0, prefs, width);
            Near(selected.marker, caption.TextWidth, 1.5, "word edge follows selected typeface");
            var missing = Sample("AirLyrics-Missing-Font-A71F0B44");
            Near(missing.width, original.width, .01, "missing family falls back to default width");
            Near(missing.marker, original.marker, .01, "missing family restores word boundaries");
            Check(missing.pixels.SequenceEqual(original.pixels), "missing family did not restore original glyphs");
            Check(Sample("").pixels.SequenceEqual(original.pixels), "default family reset");
        }

        static void CheckLineGap(Line timed)
        {
            const int width = 820;
            var caption = new Caption();
            var prefs = new Preferences { Theme = 1, Second = true, Highlight = true, Panel = false };
            Near(prefs.LineGap, 8, .001, "default line gap");
            // At the end of a fully timed line the first row is cyan and the second off-white.
            // Find the actual painted rows independently of VisibleGap and font line metrics.
            (int bottom, int top) Bands(string below)
            {
                caption.Set(timed.Text, below, timed, timed.End + .01, prefs, width);
                int height = (int)Caption.RequiredHeight(prefs);
                var pixels = Render(caption, width, height);
                int bottom = -1, top = int.MaxValue;
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    int b = pixels[i], r = pixels[i + 2], y = i / 4 / width;
                    if (pixels[i + 3] > 140)
                        Check(y >= 3 && y < height - 3, "outline clipped by requested height");
                    if (b > 140 && b - r > 50) bottom = Math.Max(bottom, y);
                    if (r > 160 && Math.Abs(b - r) < 16) top = Math.Min(top, y);
                }
                Check(bottom >= 0, "missing highlighted first row");
                return (bottom, top);
            }

            foreach (int size in new[] { 18, 34, 60 })
            foreach (double spacing in new[] { 0, 2.5, 8 })
            {
                prefs.Second = true;
                prefs.Size = size;
                prefs.Spacing = spacing;
                prefs.FontName = size == 34 ? "Arial" : "";
                prefs.LineGap = 0;
                double baselineHeight = Caption.RequiredHeight(prefs);
                int baselineGap = -1;
                foreach (int gap in new[] { 0, 8, 48 })
                {
                    prefs.LineGap = gap;
                    var bands = Bands("Lily 中文 Ág");
                    Near(caption.VisibleGap, gap, .001, "visible two-line gap");
                    Near(Caption.RequiredHeight(prefs), baselineHeight + gap, .001, "height reserves the requested gap");
                    Check(bands.top < int.MaxValue && bands.top > bands.bottom + 1, "overlapping or missing second row");
                    int measured = bands.top - bands.bottom - 1;
                    if (gap == 0) baselineGap = measured;
                    Check(baselineGap <= 10, "unwanted whitespace at zero gap");
                    Near(measured - baselineGap, gap, 1, $"painted gap, size {size}, spacing {spacing}");
                }
                Check(Bands("").top == int.MaxValue && caption.VisibleGap == 0, "empty subtitle reserves a row");
                prefs.Second = false;
                double single = Caption.RequiredHeight(prefs);
                Check(single < baselineHeight, "single line did not shrink the window");
                Check(Bands("hidden").top == int.MaxValue && caption.VisibleGap == 0, "disabled subtitle still painted");
                prefs.LineGap = 0;
                Near(Caption.RequiredHeight(prefs), single, .001, "line gap changes single-row height");
            }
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
                var pixels = Render(caption, width, height);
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
            CheckFonts();
            CheckLineGap(timed);
            Console.WriteLine("PASS installed and missing font, painted word mask, double-row gaps and single-row layout");
        }
    }
}
