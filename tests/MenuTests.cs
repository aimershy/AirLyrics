using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Press=System.Windows.Controls.Button;
using System.Windows.Threading;

namespace AirLyrics
{
    internal sealed partial class Overlay
    {
        internal sealed partial class GlassMenu
        {
            static IEnumerable<FrameworkElement> All(DependencyObject o)
            {
                if(o is FrameworkElement item)yield return item;
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++)
                    foreach(var child in All(VisualTreeHelper.GetChild(o,i)))yield return child;
            }
            void Layout()
            {
                Surface.Measure(new Size(Width,900));
                Surface.Arrange(new Rect(0,0,Width,Surface.DesiredSize.Height));Surface.UpdateLayout();
            }
            internal void TestControls()
            {
                void Click(string id) {
                    Layout();
                    var widget=All(Surface).OfType<Press>().Single(b=>(string)b.Tag==id);
                    widget.RaiseEvent(new RoutedEventArgs(Press.ClickEvent));
                }
                int k=0;
                foreach(string code in AirLyrics.Language.Codes){
                    Click("language");Click("locale"+k);
                    if(p.Locale!=code || (string)host.buttons[0].ToolTip!=T("缩小字号"))throw new Exception("language");
                    Layout();
                    if(!All(Surface).OfType<TextBlock>().Any(m=>m.Text==T("显示第二行")))throw new Exception("menu");
                    for(int i=0;i<Palette.Count;i++){
                        int before=p.Theme;
                        host.PreviewColor(i);
                        if(p.Theme!=before || host.previewTheme!=i)throw new Exception("preview isolation");
                        host.PreviewColor(null);
                        Click("theme"+i);
                        if(p.Theme!=i || host.previewTheme!=null)throw new Exception("theme");
                    }
                    Click("font");
                    if(k==0)RenderMenu("fonts");
                    var search=All(Surface).OfType<TextBox>().Single(b=>(string)b.Tag=="font-search");
                    search.Text="zzzzaaabbbXXX2026";
                    Layout();
                    if(!All(Surface).OfType<TextBlock>().Any(b=>b.Text==T("未找到匹配的字体")))throw new Exception("font miss");
                    search.Text="Consolas";
                    Click("font-0");
                    if(p.FontName!="Consolas" || sheet.Visibility!=Visibility.Collapsed)throw new Exception("font search");
                    host.PreviewFont("Arial");
                    if(p.FontName!="Consolas")throw new Exception("hover persisted");
                    host.PreviewFont(null);
                    Click("second");if(p.Second)throw new Exception("toggle");
                    if(All(Surface).OfType<Fader>().Single(b=>(string)b.Tag=="line-gap").IsEnabled)throw new Exception("single gap");
                    Click("second"); if(!p.Second)throw new Exception("toggle");
                    double bottom=host.Top+host.Height;
                    Click("line-gap-up");if(p.LineGap!=9)throw new Exception("line gap up");
                    Click("line-gap-down");if(p.LineGap!=8)throw new Exception("line gap down");
                    var gap=All(Surface).OfType<Fader>().Single(b=>(string)b.Tag=="line-gap");
                    gap.Value=48;
                    if(p.LineGap!=48 || Math.Abs(host.Top+host.Height-bottom)>.01)throw new Exception("gap anchored");
                    Click("time-up");Click("trim-down");
                    if(host.TotalAdvance!=.2 || p.GlobalAdvance!=.25)throw new Exception("summed calibration");
                    host.LoadAdjustment(Track.From("Different","Artist",""));
                    if(host.TotalAdvance!=.25)throw new Exception("global after skip");
                    host.LoadAdjustment(host.track);
                    if(host.TotalAdvance!=.2)throw new Exception("specific trim restored");
                    Click("spacing-up"); if(p.Spacing!=2.5)throw new Exception("step");
                    Click("spacing-down");if(p.Spacing!=2)throw new Exception("spacing down");
                    var range=All(Surface).OfType<Fader>().Single(b=>(string)b.Tag=="spacing");
                    range.Value=7.5;
                    var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
                    var restored=serializer.Deserialize<Preferences>(serializer.Serialize(p));
                    if(restored.Theme!=9 || restored.Locale!=code || restored.Spacing!=7.5)throw new Exception("saved preferences");
                    if(restored.FontName!="Consolas" || restored.LineGap!=48 || restored.GlobalAdvance!=.25 ||
                        restored.Adjustments[host.key]!=-.05)throw new Exception("calibration and type settings");
                    Click("time-reset");
                    if(host.TotalAdvance!=-.05)throw new Exception("retain song adjustment");
                    Click("trim-reset");
                    if(host.TotalAdvance!=0 || p.Adjustments.ContainsKey(host.key))throw new Exception("trim reset");
                    Click("line-gap-reset");if(p.LineGap!=8)throw new Exception("line gap reset");
                    Click("font");Click("font-default");if(p.FontName!="")throw new Exception("font reset");
                    Click("spacing-reset");if(p.Spacing!=2)throw new Exception("reset");
                    Console.WriteLine("PASS "+code+" menu, 10 colors, font search, line gap, calibration across tracks, reset and saved preferences");
                    k++;
                }
                Flush();
            }
            internal void RenderMenu(string name)
            {
                Layout();
                int w=(int)Surface.ActualWidth,h=(int)Surface.ActualHeight;
                Console.WriteLine(name+" "+w+"x"+h);
                var bg=new DrawingVisual();
                using(var dc=bg.RenderOpen()){
                    var tint=new LinearGradientBrush(Dark?Color.FromRgb(26,30,55):Color.FromRgb(218,232,252),
                        Dark?Color.FromRgb(53,36,52):Color.FromRgb(253,226,232),50);
                    tint.GradientStops.Add(new GradientStop(Dark?Color.FromRgb(26,31,40):Color.FromRgb(229,232,241),.55));
                    var bounds=new Rect(0,0,w,h);
                    dc.PushClip(new RectangleGeometry(bounds,9,9));
                    dc.DrawRectangle(tint,null,bounds);
                    dc.DrawRectangle(new VisualBrush(Surface),null,bounds);
                    dc.Pop();
                }
                var bmp=new RenderTargetBitmap(2*w,2*h,192,192,PixelFormats.Pbgra32);bmp.Render(bg);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
                using var stream=File.Create("build/"+name+".png");encoder.Save(stream);
            }
        }
        void Fixture()
        {
            track=Track.From("山海之间","轻词","晚风来信");
            result=new MatchResult(Lyrics.ParseLrc("[00:01.00]<00:01.00>晴<00:01.50>天<00:02.00>"),"Apple Music");
            LoadAdjustment(track);
            prefs.Theme=4;prefs.OnlineEnabled=true;prefs.Size=32;
        }
        internal void TestMenus()
        {
            Fixture();
            var panel=new GlassMenu(this,false);
            panel.RenderMenu("menu");
            panel.TestControls();
            panel.Close();
            prefs.Locale="en-US";
            var darkMenu=new GlassMenu(this,true);
            darkMenu.RenderMenu("menu-dark");darkMenu.Close();
            prefs.Locale="zh-CN";prefs.Theme=0;prefs.OnlineEnabled=false;prefs.Size=34;
            noticeUntil=timingUntil=DateTime.MinValue;SizeOverlay(true);
        }
        // Optional native smoke test uses an isolated overlay and synthetic lyrics.
        internal static void CheckBackdrop()
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var w=new Overlay(true);w.Fixture();
            var m=new GlassMenu(w);w.menu=m;
            var stop=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(2200)};
            m.Loaded+=(s,e)=>{
                Console.WriteLine("Native menu active="+m.IsActive+" acrylic="+m.Acrylic+" window="+m.ActualWidth+"x"+m.ActualHeight);
                stop.Start();
            };
            stop.Tick+=(s,e)=>{stop.Stop();Console.WriteLine("Before dismiss: active="+m.IsActive+" acrylic="+m.Acrylic);m.Close();};
            m.Closed+=(s,e)=>app.Shutdown();
            app.Startup+=(s,e)=>m.OpenAt(System.Windows.Forms.Cursor.Position);
            app.Run();
        }
    }
}
