using System;
using System.Windows.Media;
using Gdi = System.Drawing;
using Gdi2D = System.Drawing.Drawing2D;

namespace AirLyrics
{
    internal static class Palette
    {
        // Keep these indices stable. Saved preferences refer to a color by its index.
        static readonly Theme[] Themes =
        {
            new Theme("樱花粉", "櫻花粉", "Sakura pink", "桜色",        0xFFADBB, 0xFF658D),
            new Theme("晴空蓝", "晴空藍", "Sky blue",    "空色",        0x7CFFFB, 0x20ACFF),
            new Theme("暖金色", "暖金色", "Warm gold",   "ゴールド",    0xFFE8A9, 0xFFB64D),
            new Theme("纯白",   "純白",   "Pure white",  "純白",        0xFFFFFF),
            new Theme("鸢尾紫", "鳶尾紫", "Iris violet", "アイリス",    0x9DBBFF, 0x9089F6, 0x9261DE),
            new Theme("紫藤粉", "紫藤粉", "Orchid pink", "オーキッドピンク", 0xC29BFB, 0xD77ADF, 0xEB65A7),
            new Theme("薄荷绿", "薄荷綠", "Mint green",  "ミントグリーン", 0x91EDBB, 0x47D3AC, 0x24AEA0),
            new Theme("珊瑚橙", "珊瑚橙", "Coral orange","コーラルオレンジ", 0xFFC27F, 0xFF925F, 0xEF6556),
            new Theme("玫瑰金", "玫瑰金", "Rose gold",   "ローズゴールド", 0xF6D398, 0xE9A18B, 0xCE7386),
            new Theme("烟雨蓝", "煙雨藍", "Misty blue",  "ミストブルー", 0xADCFE2, 0x84ABCC, 0x6C8CBA)
        };

        sealed class Theme
        {
            public readonly string[] Names;
            public readonly Brush Paint;
            public readonly Gdi.Color[] Colors;
            public readonly float[] Positions;

            public Theme(string simplified, string traditional, string english, string japanese, params int[] rgb)
            {
                Names = new[] { simplified, traditional, english, japanese };
                Colors = new Gdi.Color[rgb.Length];
                Positions = new float[rgb.Length];
                var stops = new GradientStopCollection();
                for (int i = 0; i < rgb.Length; i++)
                {
                    var c = Gdi.Color.FromArgb(255, rgb[i] >> 16, (rgb[i] >> 8) & 255, rgb[i] & 255);
                    Colors[i] = c;
                    Positions[i] = (float)i / Math.Max(1, rgb.Length - 1);
                    stops.Add(new GradientStop(Color.FromRgb(c.R, c.G, c.B), Positions[i]));
                }
                if (rgb.Length == 1) Paint = Brushes.White;
                else
                {
                    Paint = new LinearGradientBrush(stops, 90);
                    Paint.Freeze();
                }
            }
        }

        public static int Count => Themes.Length;
        static Theme Get(int index) => Themes[index >= 0 && index < Count ? index : 0];
        public static Brush Accent(int index) => Get(index).Paint;

        public static string Name(int index, string language)
        {
            int column = language switch { "zh-TW" => 1, "en-US" => 2, "ja-JP" => 3, _ => 0 };
            return Get(index).Names[column];
        }

        // The caller owns this image. Match the standard WinForms menu image slot.
        public static Gdi.Bitmap Swatch(int index)
        {
            var theme = Get(index);
            var image = new Gdi.Bitmap(16, 16, Gdi.Imaging.PixelFormat.Format32bppPArgb);
            using var canvas = Gdi.Graphics.FromImage(image);
            canvas.SmoothingMode = Gdi2D.SmoothingMode.AntiAlias;
            using var path = new Gdi2D.GraphicsPath();
            path.AddArc(1, 3, 10, 10, 90, 180);
            path.AddArc(5, 3, 10, 10, 270, 180);
            path.CloseFigure();
            if (theme.Colors.Length == 1) canvas.FillPath(Gdi.Brushes.White, path);
            else
            {
                using var gradient = new Gdi2D.LinearGradientBrush(
                    new Gdi.Point(0, 3), new Gdi.Point(0, 13), theme.Colors[0], theme.Colors[theme.Colors.Length - 1]);
                gradient.InterpolationColors = new Gdi2D.ColorBlend(theme.Colors.Length)
                {
                    Colors = theme.Colors, Positions = theme.Positions
                };
                canvas.FillPath(gradient, path);
            }
            using var rim = new Gdi.Pen(Gdi.Color.FromArgb(145, 54, 62, 80), 1);
            canvas.DrawPath(rim, path);
            return image;
        }
    }
}
