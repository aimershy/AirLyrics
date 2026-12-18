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
        static readonly Typeface Face = new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI, Microsoft YaHei"),
            FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
        static readonly CultureInfo Culture=CultureInfo.GetCultureInfo("zh-CN");

        // Cache each outline and word boundary for the lifetime of its line.
        sealed class RunShape
        {
            public Geometry Shape;
            public Pen Edge;
            public double Width, Height;
            readonly double from, to;
            public bool Sweep { get; private set; }
            public List<Tuple<Word,double,double>> Stops = new List<Tuple<Word,double,double>>();
            public RunShape(string raw,double font,double room,Line line,double ppd,double spacing)
            {
                var layout = new SpacedText(raw,Face,Culture,font,room,ppd,spacing);
                Width=layout.Width; Height=layout.Height;
                Shape=layout.Shape;
                Edge=new Pen(Stroke, Math.Max(2.2,Math.Min(4,font*.095))) { LineJoin=PenLineJoin.Round };
                Edge.Freeze();
                if(line == null)return;
                Sweep=true;
                from=line.Start;
                // A trailing instrumental can last until the next LRC stamp. Cap it for short lines.
                double maxSpan=Math.Max(3,Math.Min(14,layout.ElementCount*.61+1.6));
                to=Math.Min(line.End,from+maxSpan);
                foreach(var w in line.Words) {
                    var bounds=layout.Highlight(w.Index,w.Length);
                    if(bounds.IsEmpty) continue;
                    Stops.Add(Tuple.Create(w,bounds.Left,bounds.Right));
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
                dc.PushTransform(new TranslateTransform(Math.Round(x-Width*.5),Math.Round(y-Height*.5)));
                dc.PushTransform(new TranslateTransform(0,2));
                dc.DrawGeometry(Shadow,Edge,Shape);
                dc.Pop();
                dc.DrawGeometry(null,Edge,Shape);
                dc.DrawGeometry(fill,null,Shape);
                if(portion>0) {
                    dc.PushClip(new RectangleGeometry(new Rect(-4,-6,portion+4,Height+12)));
                    dc.DrawGeometry(accent,null,Shape);
                    dc.Pop();
                }
                dc.Pop();
            }
        }

        RunShape upper,lower;
        string title="",sub="";
        Line active;
        double progress, speed, area, spacing;
        internal double TextWidth => upper?.Width ?? 0;
        internal double HighlightEdge => progress;
        int font,theme;
        bool panel, second, highlighted, sampling;
        public void Set(string text,string below,Line current,double seconds,Preferences prefs,double room,int? previewTheme=null)
        {
            if(!prefs.Second) below="";
            int selected=previewTheme??prefs.Theme;
            double gap=double.IsNaN(prefs.Spacing)?2:Math.Max(0,Math.Min(8,prefs.Spacing));
            bool resize=upper==null || area!=room || font!=prefs.Size || spacing!=gap;
            bool mainChanged=resize || title!=text || active!=current;
            bool subChanged=resize || sub!=below;
            bool change=mainChanged || subChanged || sampling!=previewTheme.HasValue ||
                theme!=selected || panel!=prefs.Panel || second!=prefs.Second || highlighted!=prefs.Highlight;
            if(change) {
                title=text; sub=below; active=current; spacing=gap;
                font=prefs.Size; theme=selected; sampling=previewTheme.HasValue; area=room; second=prefs.Second;
                panel=prefs.Panel; highlighted=prefs.Highlight;
                var ppd=VisualTreeHelper.GetDpi(this).PixelsPerDip;
                if(mainChanged) upper=new RunShape(title,font,area-42,current,ppd,spacing);
                double small=Math.Max(15,font*.64);
                if(subChanged) lower=below==""?null:new RunShape(below,small,area-50,null,ppd,spacing*small/font);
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
            double dy = second && lower!=null ? font*.98 : 0;
            double total=upper.Height*.5+dy+(lower?.Height ?? upper.Height)*.5;
            double top = y-total*.5+upper.Height*.5;
            dc.DrawRoundedRectangle(panel?Back:Hit,null,new Rect(x-span*.5-19,y-total*.5-8,span+38,total+16),16,16);
            var color=Palette.Accent(theme);
            bool sync=!sampling && highlighted && upper.Sweep;
            dc.PushOpacity(.7+.3*speed);
            upper.Paint(dc,x,top+4*Math.Pow(1-speed,2),sync?(theme==3?Unlit:BaseInk):(active==null && !sampling?BaseInk:color),progress,color);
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
