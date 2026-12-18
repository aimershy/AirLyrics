using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace AirLyrics
{
    // Shape the complete line first so WPF keeps its original font fallback, kerning,
    // ligatures and mark positioning. Tracking changes only the advances between clusters.
    internal sealed class SpacedText
    {
        readonly FormattedText layout;
        readonly double[] shifts;
        readonly int shown;
        public readonly double Width, Height;
        public readonly Geometry Shape;
        public readonly int ElementCount;

        // Framework StringInfo predates emoji modifiers, ZWJ families and flag pairs.
        static IEnumerable<int> Boundaries(string text)
        {
            int regional = 0;
            foreach (int i in StringInfo.ParseCombiningCharacters(text))
            {
                int cp = char.IsSurrogatePair(text, i) ? char.ConvertToUtf32(text, i) : text[i];
                regional = cp >= 0x1F1E6 && cp <= 0x1F1FF ? regional + 1 : 0;
                if (i > 0 && (text[i - 1] == '\u200D' || cp == 0x200D ||
                    (cp >= 0x1F3FB && cp <= 0x1F3FF) || (cp >= 0xFE00 && cp <= 0xFE0F) ||
                    (cp >= 0xE0020 && cp <= 0xE007F) || (regional > 0 && regional % 2 == 0))) continue;
                yield return i;
            }
        }

        static IEnumerable<GlyphRun> Runs(DrawingGroup drawing)
        {
            foreach (var child in drawing.Children)
            {
                if (child is GlyphRunDrawing glyph) yield return glyph.GlyphRun;
                if (child is DrawingGroup group)
                    foreach (var run in Runs(group)) yield return run;
            }
        }

        public SpacedText(string raw, Typeface face, CultureInfo culture, double size, double room,
                          double ppd, double spacing)
        {
            var text = raw.Replace('\n',' ').Replace('\r',' ').Replace('\t',' ')
                          .Replace('\u2028',' ').Replace('\u2029',' ');
            room = Math.Max(1, room);
            var starts = Boundaries(text).TakeWhile(i => i < 280).ToArray();
            ElementCount = starts.Length;
            // Keep an explicit source length. A display ellipsis must never be timed as a lyric.
            shown = text.Length > 280 ? starts.LastOrDefault() : text.Length;
            if (shown < text.Length) text = text.Substring(0, shown) + "…";
            FormattedText Format(string s) => new FormattedText(s, culture, FlowDirection.LeftToRight,
                face, size, Brushes.White, ppd);
            layout = Format(text);
            double desired = layout.WidthIncludingTrailingWhitespace + spacing * Math.Max(0, starts.Length - 1);
            if (desired > room)
            {
                // Shrink the text and its tracking together before shortening the line.
                double ratio = Math.Max(13 / size, (room - .25) / desired);
                size *= ratio;
                spacing *= ratio;
                layout = Format(text);
                if (layout.WidthIncludingTrailingWhitespace + spacing * Math.Max(0, starts.Length - 1) > room)
                {
                    int lo = 0, hi = starts.Length - 1;
                    while (lo < hi)
                    {
                        int mid = (lo + hi + 1) / 2;
                        var trial = Format(text.Substring(0, starts[mid]) + "…");
                        if (trial.WidthIncludingTrailingWhitespace + mid * spacing <= room) lo = mid;
                        else hi = mid - 1;
                    }
                    shown = starts[lo];
                    text = text.Substring(0, shown) + "…";
                    layout = Format(text);
                    if (layout.WidthIncludingTrailingWhitespace > room) layout = Format("");
                }
            }
            Height = layout.Height;
            Width = layout.WidthIncludingTrailingWhitespace;
            shifts = new double[text.Length];
            if (spacing > 0 && shown > 0 && starts.Length > 1)
            {
                var drawing = new DrawingGroup();
                using (var dc = drawing.Open()) dc.DrawText(layout, new Point());
                var runs = Runs(drawing).ToList();
                // Embedded bidi text needs its visual order, not a UTF-16 prefix shift.
                // Retain native shaping when this line cannot be mapped left-to-right.
                if (runs.All(r => (r.BidiLevel & 1) == 0 && !r.IsSideways)
                    && runs.Sum(r => r.Characters?.Count ?? 0) == text.Length)
                {
                    var breaks = new HashSet<int>(starts);
                    var geometry = new GeometryGroup { FillRule = FillRule.Nonzero };
                    int offset = 0;
                    double shift = 0;
                    foreach (var r in runs)
                    {
                        var advances = r.AdvanceWidths.ToArray();
                        var origin = r.BaselineOrigin;
                        int previous = -1;
                        for (int i = 0; i < r.Characters.Count; i++)
                        {
                            int glyph = r.ClusterMap == null ? i : r.ClusterMap[i];
                            if (offset + i > 0 && glyph > previous && breaks.Contains(offset + i)
                                && (r.CaretStops == null || r.CaretStops[i]))
                            {
                                if (glyph > 0) advances[glyph - 1] += spacing;
                                shift += spacing;
                            }
                            if (i == 0) origin.X += shift;
                            shifts[offset + i] = shift;
                            previous = glyph;
                        }
                        var tracked = new GlyphRun(r.GlyphTypeface, r.BidiLevel, r.IsSideways, r.FontRenderingEmSize,
                            r.PixelsPerDip, r.GlyphIndices, origin, advances, r.GlyphOffsets, r.Characters,
                            r.DeviceFontName, r.ClusterMap, r.CaretStops, r.Language);
                        geometry.Children.Add(tracked.BuildGeometry());
                        offset += r.Characters.Count;
                    }
                    Width += shift;
                    Shape = geometry;
                }
            }
            if (Shape == null) Shape = layout.BuildGeometry(new Point());
            Shape.Freeze();
        }

        public Rect Highlight(int index, int length)
        {
            if (index < 0 || index >= shown || length <= 0) return Rect.Empty;
            length = Math.Min(length, shown - index);
            var area = layout.BuildHighlightGeometry(new Point(), index, length);
            if (area == null || area.Bounds.IsEmpty) return Rect.Empty;
            var rect = area.Bounds;
            rect.X += shifts[index];
            rect.Width += shifts[index + length - 1] - shifts[index];
            return rect;
        }
    }
}
