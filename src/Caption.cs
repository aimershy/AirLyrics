using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace AirLyrics
{
    internal sealed class Caption : FrameworkElement
    {
        public static Brush Ink(string hex)
        {
            Brush b=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze(); return b;
        }
        static readonly Brush BaseInk=Ink("#FFFAFBFF"), SubInk=Ink("#F1F2F3FA"), Back=Ink("#AE14141B"),
            Unlit=Ink("#FFB1BDCF"), Stroke=Ink("#B5101018"), Shadow=Ink("#7510141D"), Hit=Ink("#01000000");
        const string DefaultFonts = "Segoe UI, Microsoft YaHei UI, Microsoft YaHei";
        static readonly Typeface Face = new Typeface(new FontFamily(DefaultFonts),
            FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
        static readonly CultureInfo Culture=CultureInfo.GetCultureInfo("zh-CN");
        static readonly Lazy<HashSet<string>> Installed = new Lazy<HashSet<string>>(
            ()=>new HashSet<string>(Fonts.SystemFontFamilies.Select(f=>f.Source),StringComparer.OrdinalIgnoreCase));

        static Typeface SelectFace(string name)
        {
            if(string.IsNullOrWhiteSpace(name)) return Face;
            try {
                // Keep external URIs out of the font resolver. Preserve CJK and Latin fallback.
                if(Installed.Value.Contains(name))
                    return new Typeface(new FontFamily(name+", "+DefaultFonts),
                        FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
            }
            catch(ArgumentException) {}
            catch(System.IO.IOException) {}
            return Face;
        }

        const double Pad=8, ShadowDrop=2, MaxInkEm=1.30;
        static double SmallSize(double size)=>Math.Max(15,size*.64);
        static double Outline(double size)=>Math.Max(2.2,Math.Min(4,size*.095));
        static double Gap(double value)=>double.IsNaN(value)?8:Math.Min(48,Math.Max(0,value));
        static double RowLimit(double size)=>Math.Ceiling(size*MaxInkEm+Outline(size)+ShadowDrop);
        internal static double RequiredHeight(Preferences prefs)
        {
            double height=RowLimit(prefs.Size)+2*Pad+4;
            if(prefs.Second) height+=RowLimit(SmallSize(prefs.Size))+Gap(prefs.LineGap);
            return Math.Ceiling(height);
        }

        // Cache each outline and word boundary for the lifetime of its line.
        sealed class RunShape
        {
            public Geometry Shape;
            public Pen Edge;
            public double Width, Height;
            readonly double inkTop;
            readonly double from, to;
            public bool Sweep { get; private set; }
            public List<Tuple<Word,double,double>> Stops = new List<Tuple<Word,double,double>>();
            public RunShape(string raw,double font,double room,Line line,double ppd,double spacing,Typeface face)
            {
                SpacedText layout;
                try { layout=new SpacedText(raw,face,Culture,font,room,ppd,spacing); }
                catch(Exception) when (face!=Face) {
                    layout=new SpacedText(raw,Face,Culture,font,room,ppd,spacing);
                }
                Edge=new Pen(Stroke,Outline(font)) { LineJoin=PenLineJoin.Round };
                Edge.Freeze();
                // Use actual ink, not line-box ascent, to place the next line. Decorative
                // faces can have extreme swashes or marks beyond their advertised advances.
                Shape=layout.Shape;
                var ink=Shape.Bounds;
                if(ink.IsEmpty) ink=new Rect(0,0,layout.Width,layout.Height);
                double left=Math.Max(0,-ink.Left-6), right=Math.Max(0,ink.Right-layout.Width-6);
                double span=layout.Width+left+right;
                double scale=Math.Min(1,Math.Min(font*MaxInkEm/Math.Max(1,ink.Height),
                    Math.Max(1,room)/Math.Max(1,span)));
                if(scale<1 || left>0) {
                    var group=new GeometryGroup { Transform=new MatrixTransform(scale,0,0,scale,left*scale,0) };
                    group.Children.Add(Shape);
                    group.Freeze();
                    Shape=group;
                }
                Width=span*scale;
                inkTop=ink.Top*scale-Edge.Thickness*.5;
                Height=ink.Height*scale+Edge.Thickness+ShadowDrop;
                if(line == null)return;
                Sweep=true;
                from=line.Start;
                // A trailing instrumental can last until the next LRC stamp. Cap it for short lines.
                double maxSpan=Math.Max(3,Math.Min(14,layout.ElementCount*.61+1.6));
                to=Math.Min(line.End,from+maxSpan);
                foreach(var w in line.Words) {
                    var bounds=layout.Highlight(w.Index,w.Length);
                    if(bounds.IsEmpty) continue;
                    Stops.Add(Tuple.Create(w,(bounds.Left+left)*scale,(bounds.Right+left)*scale));
                }
            }

            public double Progress(double seconds)
            {
                if(Stops.Count==0) {
                    double ratio=Math.Max(0,Math.Min(1,(seconds-from)/Math.Max(.06,to-from)));
                    return ratio*(Width+2);
                }
                if(seconds>=Stops[Stops.Count-1].Item1.End)return Width+2;
                double edge=-3;
                foreach(var stop in Stops) {
                    Word w=stop.Item1;
                    if(seconds<w.Start) break;
                    double t=Math.Min(1,(seconds-w.Start)/Math.Max(.001,w.End-w.Start));
                    edge=stop.Item2+(stop.Item3-stop.Item2)*t;
                    if(t<1) break;
                }
                return edge;
            }

            public void Paint(DrawingContext dc,double x,double y,Brush fill,double portion,Brush accent)
            {
                dc.PushTransform(new TranslateTransform(Math.Round(x-Width*.5),y-inkTop));
                dc.PushTransform(new TranslateTransform(0,ShadowDrop));
                dc.DrawGeometry(Shadow,Edge,Shape);
                dc.Pop();
                dc.DrawGeometry(null,Edge,Shape);
                dc.DrawGeometry(fill,null,Shape);
                if(portion>0) {
                    if(portion<Width) dc.PushClip(new RectangleGeometry(new Rect(-10,inkTop-1,portion+10,Height+2)));
                    dc.DrawGeometry(accent,null,Shape);
                    if(portion<Width) dc.Pop();
                }
                dc.Pop();
            }
        }

        RunShape upper,lower;
        string title="",sub="",family="";
        Typeface typeface=Face;
        Line active;
        double progress, speed, area, spacing, lineGap;
        internal Rect InkBounds {
            get {
                if(upper==null || ActualWidth<=0 || ActualHeight<=0)return Rect.Empty;
                double width=Math.Max(upper.Width,lower?.Width??0);
                double height=upper.Height+VisibleGap+(lower?.Height??0);
                return new Rect((ActualWidth-width)*.5-3,(ActualHeight-height)*.5-3,width+6,height+10);
            }
        }
        internal double TextWidth => upper?.Width ?? 0;
        internal double HighlightEdge => progress;
        internal double VisibleGap => lower==null ? 0 : lineGap;
        int font,theme;
        bool panel, second, highlighted, sampling;
        public void Set(string text,string below,Line current,double seconds,Preferences prefs,double room,int? previewTheme=null,string previewFont=null)
        {
            if(!prefs.Second) below="";
            int selected=previewTheme??prefs.Theme;
            double gap=double.IsNaN(prefs.Spacing)?2:Math.Max(0,Math.Min(8,prefs.Spacing));
            string requested=(previewFont??prefs.FontName??"").Trim();
            bool fontChanged=family!=requested;
            double separation=Gap(prefs.LineGap);
            bool resize=upper==null || area!=room || font!=prefs.Size || spacing!=gap || fontChanged;
            bool mainChanged=resize || title!=text || active!=current;
            bool subChanged=resize || sub!=below;
            bool change=mainChanged || subChanged || sampling!=previewTheme.HasValue || lineGap!=separation ||
                theme!=selected || panel!=prefs.Panel || second!=prefs.Second || highlighted!=prefs.Highlight;
            if(change) {
                title=text; sub=below; active=current; spacing=gap; lineGap=separation;
                if(fontChanged) {family=requested;typeface=SelectFace(family);}
                font=prefs.Size; theme=selected; sampling=previewTheme.HasValue; area=room; second=prefs.Second;
                panel=prefs.Panel; highlighted=prefs.Highlight;
                var ppd=VisualTreeHelper.GetDpi(this).PixelsPerDip;
                if(mainChanged) upper=new RunShape(title,font,area-42,current,ppd,spacing,typeface);
                double small=SmallSize(font);
                if(subChanged) lower=below==""?null:new RunShape(below,small,area-50,null,ppd,spacing*small/font,typeface);
            }
            bool karaoke=!sampling && highlighted && upper.Sweep;
            double next=karaoke?upper.Progress(seconds):-3;
            double stage=active==null ? 1 : Math.Max(0,Math.Min(1,(seconds-active.Start)/.15));
            if(change || Math.Abs(progress-next)>.2 || Math.Abs(speed-stage)>.01) {
                progress=next; speed=stage; InvalidateVisual();
            }
        }
        protected override void OnRender(DrawingContext dc)
        {
            if(upper==null)return;
            double x=ActualWidth*.5, y=ActualHeight*.5;
            double span = Math.Max(upper.Width,lower?.Width??0);
            double dy=upper.Height+VisibleGap;
            double total=dy+(lower?.Height??0);
            double top=y-total*.5;
            dc.DrawRoundedRectangle(panel?Back:Hit,null,new Rect(x-span*.5-19,top-Pad,span+38,total+2*Pad),16,16);
            var color=Palette.Accent(theme);
            bool sync=!sampling && highlighted && upper.Sweep;
            dc.PushOpacity(.7+.3*speed);
            top+=4*Math.Pow(1-speed,2);
            upper.Paint(dc,x,top,sync?(theme==3?Unlit:BaseInk):(active==null && !sampling?BaseInk:color),progress,color);
            dc.Pop();
            lower?.Paint(dc,x,top+dy,SubInk,-3,color);
        }
    }

    internal sealed class Frame
    {
        public string Main, Below;
        public Line Active;
        public Frame(string main,string below,Line active=null) { Main=main; Below=below; Active=active; }
        public static int At(List<Line> items, double seconds)
        {
            int lo=0,hi=items.Count;
            while(lo<hi) {
                int mid=lo+(hi-lo)/2;
                if(items[mid].Start<=seconds) lo=mid+1;
                else hi=mid;
            }
            return lo-1;
        }
        public static Frame Pick(Track t,MatchResult result,double seconds,bool translation,string locale="zh-CN")
        {
            if(t==null) return new Frame(Language.Text("桌面歌词",locale),Language.Text("在 Apple Music 播放一首歌",locale));
            if(result?.Song==null)
                return new Frame(t.Label,Language.Text(result?.Source ?? "正在匹配歌词…",locale));
            var lines=result.Song.Lines;
            int i=At(lines,seconds);
            var line=i>=0?lines[i]:null;
            int j=i+1;
            while(j<lines.Count && lines[j].Text.Length==0) j++;
            string next=j<lines.Count?lines[j].Text:"";
            if(line==null || line.Text=="" || (seconds>line.End+1.2 && (j>=lines.Count || lines[j].Start-line.End>4))) {
                if(j>=lines.Count) return new Frame(t.Title,t.Artist);
                return new Frame(t.Label,next);
            }
            return new Frame(line.Text,translation && line.Translation.Length>0?line.Translation:next,line);
        }
    }
}
