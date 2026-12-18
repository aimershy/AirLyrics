using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AirLyrics {
    internal sealed partial class Overlay {
        // This constructor path uses transient preferences, including for the live test.
        internal void ConfigureTest(bool online) {
            if(!ephemeral) throw new InvalidOperationException("Test requires transient preferences");
            prefs.OnlineEnabled=online;
        }
        internal async void LiveTest() {
            try {
                for (int i=0; i<65 && (result==null || track==null || loading); i++) await System.Threading.Tasks.Task.Delay(250);
                if(track==null) throw new Exception("Start playback in Apple Music before using --live.");
                if(result==null) throw new Exception("No lyric lookup result before timeout.");
                Console.WriteLine("Live session found. Timed lines: " + result.TimedLines);
                if(!Topmost || !tray.Visible || hwnd==IntPtr.Zero)throw new Exception("Missing window or notification icon");
                if(track!=null && track.Playing) {
                    var key=track.Key;
                    var start=clock.Seconds;
                    await System.Threading.Tasks.Task.Delay(1400);
                    if(track!=null && track.Key==key && track.Playing && clock.Seconds-start<0.3)throw new Exception("stalled");
                    Console.WriteLine("PASS live playback clock");
                }
                ShowTools(true);
                if(toolbar.Visibility!=Visibility.Visible || !info.IsVisible) throw new Exception("hover UI");
                SetLocked(true);
                if((GetStyle(hwnd,EXSTYLE)&Transparent)==0) throw new Exception("lock");
                Hide();
                if(IsVisible) throw new Exception("hide");
                Restore();
                await System.Threading.Tasks.Task.Delay(180);
                if(!IsVisible || (GetStyle(hwnd,EXSTYLE)&Transparent)!=0) throw new Exception("restore");
                Console.WriteLine("PASS native topmost, toolbar, lock, hide, tray, restore and unlock");
            }
            catch(Exception e){ Console.Error.WriteLine(e.Message); Environment.ExitCode=1; }
            finally { Close(); }
        }
        internal void TestMenus()
        {
            var initial=prefs.Theme;
            int k=0;
            foreach(string code in AirLyrics.Language.Codes){
                BuildMenu();
                var languages=menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>()
                    .Single(m=>m.Text.Contains("Language"));
                languages.DropDownItems[k].PerformClick();
                if(prefs.Locale!=code || (string)buttons[0].ToolTip!=T("缩小字号"))throw new Exception("language");
                BuildMenu();
                if(!menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Any(m=>m.Text==T("显示第二行")))throw new Exception("menu");
                var theme=menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>()
                    .Single(m=>m.Text.StartsWith(T("歌词颜色")));
                if(theme.DropDownItems.Count!=10)throw new Exception("color count");
                for(int i=0;i<Palette.Count;i++) {
                    int before=prefs.Theme;
                    PreviewColor(i);
                    if(prefs.Theme!=before || previewTheme!=i)throw new Exception("preview isolation");
                    PreviewColor(null);
                    var choice=theme.DropDownItems[i];
                    if(choice.Image==null || choice.Text!=Palette.Name(i,code))throw new Exception("swatch");
                    choice.PerformClick();
                    if(prefs.Theme!=i || previewTheme!=null)throw new Exception("theme");
                }
                var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
                var restored=serializer.Deserialize<Preferences>(serializer.Serialize(prefs));
                if(restored.Theme!=9 || restored.Locale!=code)throw new Exception("saved preferences");
                Console.WriteLine("PASS "+code+" menu, toolbar, 10 colors, previews, saved preferences");
                k++;
            }
            SwitchLanguage("zh-CN");
            prefs.Theme=initial;
        }
        internal void RenderPalette()
        {
            var bitmap=new RenderTargetBitmap(1000,312,96,96,PixelFormats.Pbgra32);
            var board=new DrawingVisual();
            using(var d=board.RenderOpen()){
                d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(26,32,49),Color.FromRgb(15,18,31),60),null,new Rect(0,0,1000,312));
                for(int i=4;i<Palette.Count;i++){
                    int x=36+(i-4)%3*322, y=24+(i-4)/3*146;
                    var name=new FormattedText(Palette.Name(i,"zh-CN")+"   /   "+Palette.Name(i,"en-US"),
                        System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                        new Typeface("Segoe UI, Microsoft YaHei UI"),16,Caption.Ink("#FFBCC4D8"),1);
                    d.DrawText(name,new Point(x,y));
                    d.DrawRoundedRectangle(Palette.Accent(i),null,new Rect(x,y+38,265,3),1.5,1.5);
                    var c=new Caption();
                    c.Set("晚风经过海岸线","",null,0,new Preferences{Size=30,Second=false},272,i);
                    c.Measure(new Size(272,62));c.Arrange(new Rect(0,0,272,62));c.UpdateLayout();
                    d.DrawRectangle(new VisualBrush(c),null,new Rect(x-4,y+54,272,62));
                }
                d.DrawLine(new Pen(Caption.Ink("#22FFFFFF"),1),new Point(36,154),new Point(948,154));
            }
            bitmap.Render(board);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var file=File.Create("build/palette.png"))encoder.Save(file);
        }
        internal void RenderSample(bool tools,bool panel,bool longText,string filename) {
            var t=Track.From("山海之间", "轻词 — 晚风来信",null);
            t.Duration=192;t.Position=13.6;t.Updated=DateTimeOffset.Now;t.Playing=false;
            track=t;clock.Sync(t);
            result=new MatchResult(Lyrics.ParseLrc(longText ?
                "[00:12.00]Under a sky full of stars, tiny paper boats sail past the glow of the streetlights\n[00:12.00]星空之下，纸船驶向街灯以外的远方" :
                "[00:12.00]<00:12.00>把<00:12.36>晚<00:12.78>风<00:13.04>写<00:13.33>进<00:13.88>明<00:14.25>信<00:14.63>片<00:15.00>\n[00:16.00]寄给明天的海岸线"),"示例");
            prefs.Panel=panel;
            ShowTools(tools);Draw();
            grid.Measure(new Size(Width,Height));grid.Arrange(new Rect(0,0,Width,Height));grid.UpdateLayout();
            var render=new RenderTargetBitmap((int)Width,(int)Height,96,96,PixelFormats.Pbgra32);
            var backdrop =new DrawingVisual();
            using(var dc=backdrop.RenderOpen()) {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(57,89,143),Color.FromRgb(26,37,71),10),null,new Rect(0,0,Width,Height));
            }
            render.Render(backdrop);
            render.Render(grid);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(render));
            using(var file=File.Create("build/"+filename+".png"))encoder.Save(file);
            BuildMenu(); BuildMenu();
            if(menu.Items.Count<14)throw new Exception("menu failure");
        }
    }
    static class Tests {
        static void Expect(bool ok,string name){
            if(!ok)throw new Exception("Failed "+name);
            Console.WriteLine("PASS "+name);
        }
        static int CountBright(Caption caption, Line line, Preferences prefs,double seconds) {
            caption.Set(line.Text,"",line,seconds,prefs,520);
            caption.Measure(new Size(520,100));
            caption.Arrange(new Rect(0,0,520,100));
            caption.UpdateLayout();
            var render=new RenderTargetBitmap(520,100,96,96,PixelFormats.Pbgra32);
            render.Render(caption);
            byte[] pixels=new byte[520*100*4];
            render.CopyPixels(pixels,520*4,0);
            int count=0;
            for(int i=0;i<pixels.Length;i+=4){
                if(pixels[i+3]<240)continue;
                if(prefs.Theme==3 ? (pixels[i+2]>229 && pixels[i+1]>229 && pixels[i]>229)
                    : (pixels[i+2]<171 && pixels[i+1]>130 && pixels[i]>183)) count++;
            }
            return count;
        }
        static void TestSweep() {
            var basic=Lyrics.ParseLrc("[00:10]天光洒满山谷\n[00:10]Test translation\n[00:14]下一句");
            var precise=Lyrics.ParseLrc("[00:10]<00:10>天光<00:11>洒满<00:13>山谷<00:14>\n[00:14]下一句");
            var doc=new MatchResult(basic,"Apple Music");
            var merged=Sources.MergeWords(doc,precise);
            Expect(merged.WordSync && merged.TimedLines==1 && merged.Song.Lines[0].Words.Count==3,"same song verified");
            Expect(merged.Song.Lines[0].Translation=="Test translation","translation preserved on word sync upgrade");
            Expect(Sources.MergeWords(merged,basic)==merged,"keep word sync when new source has only lines");
            Expect(!Sources.MergeWords(doc,Lyrics.ParseLrc("[00:10]<00:10>这完全是另一首歌<00:12>")).WordSync,"reject unrelated lyrics");
            foreach(int theme in new[]{1,3})foreach(var lyrics in new[]{basic,precise}){
                var caption=new Caption();
                var prefs=new Preferences{Theme=theme, Highlight=true,Second=false};
                var line=lyrics.Lines[0];
                int start=CountBright(caption,line,prefs,10.2);
                int middle=CountBright(caption,line,prefs,12);
                int end=CountBright(caption,line,prefs,13.95);
                Expect(start<middle && middle<end,"rendered highlight pixels grow "+theme+"/"+line.Words.Count+" ["+start+","+middle+","+end+"]");
                prefs.Highlight=false;
                Expect(CountBright(caption,line,prefs,10.2)==CountBright(caption,line,prefs,13.8),"disable highlighting");
            }
        }
        static void RunLive(bool online,bool checkExit) {
            // A real window starts SMTC polling on Loaded, even if invisible. Never
            // construct one in the default tests or read the user's saved preferences.
            if(checkExit) {
                var app=new Application();
                int probes=0;
                var form=new Overlay(false,true,new PlayerLifetime(()=>++probes==1)){Opacity=0};
                form.ConfigureTest(false);
                form.Loaded+=(s,e)=>form.Dispatcher.BeginInvoke(new Action(form.Hide));
                var timeout=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(6)};
                bool timedOut=false;
                timeout.Tick+=(s,e)=>{timedOut=true;form.Close();};
                timeout.Start();
                var before=DateTime.UtcNow;
                app.Run(form);
                Expect(!timedOut && probes==4 && (DateTime.UtcNow-before).TotalSeconds>=2,"automatic exit when hidden after player disappears");
                return;
            }
            var liveApp=new Application();
            var liveForm=new Overlay(false,false,new PlayerLifetime(()=>true)){Opacity=0};
            liveForm.ConfigureTest(online);
            liveForm.Loaded+=(s,e)=>liveForm.LiveTest();
            liveApp.Run(liveForm);
        }
        static void TestLifetime() {
            var cold=new PlayerLifetime(()=>false);
            Expect(Enumerable.Range(0,17).All(i=>!cold.ShouldExit()) && cold.ShouldExit(),"cold launch grace period");
            bool running=true;
            var follow=new PlayerLifetime(()=>running);
            running=false;
            Expect(!follow.ShouldExit() && !follow.ShouldExit(),"short player restart");
            running=true;
            Expect(!follow.ShouldExit(),"playing or paused");
            running=false;
            Expect(!follow.ShouldExit() && !follow.ShouldExit() && follow.ShouldExit(),"exit debounce");
        }
        [STAThread] static void Main(string[] args) {
            if(args.Contains("--live")) {
                RunLive(args.Contains("--online"),args.Contains("--exit-test"));
                return;
            }
            TestLifetime();
            if(args.Contains("--exit-test"))return;
            if(args.Contains("--words")) {
                new Application();
                TestSweep();
                return;
            }
            var track=Track.From("一","A—B","");
            Expect(track.Artist=="A"&&track.Album=="B","separate album");
            foreach(string separator in new[]{" — ","–"," - "}) {
                var split=Track.From("Test","Artist-One"+separator+"Collection",null);
                Expect(split.Artist=="Artist-One" && split.Album=="Collection","artist and album separator "+separator);
            }
            var c=new PlayClock();
            track.Updated=DateTimeOffset.Now.AddSeconds(-.4);track.Position=10;track.Playing=true;track.Duration=94;
            c.Sync(track);
            Expect(c.Seconds>10.35 && c.Seconds<10.65,"interpolate");
            var pause=Track.From("一","A — B","");
            pause.Position=11;pause.Updated=DateTimeOffset.Now.AddSeconds(-3);
            c.Sync(pause);
            Expect(c.Seconds==11,"pause");
            var seek=Track.From("一","A — B","");
            seek.Updated=DateTimeOffset.Now; seek.Playing=true;seek.Position=72;
            c.Sync(seek);
            Expect(c.Seconds>=72 && c.Seconds<72.2,"seek");
            var sync=Lyrics.ParseLrc("[00:02.00]line a\n[00:02.00]译文\n[00:04.00]line b\n[00:06.00]\n[00:11.00]final");
            var doc=new MatchResult(sync,"test");
            Expect(Frame.Pick(track,doc,1,true).Main==track.Label,"intro");
            Expect(Frame.Pick(track,doc,2,true).Below=="译文","translation");
            Expect(Frame.Pick(track,doc,2,false).Below=="line b","switch second line");
            Expect(Frame.Pick(track,doc,4,true).Main=="line b","boundary");
            Expect(Frame.Pick(track,doc,6,true).Below=="final","interlude");
            Expect(Frame.Pick(track,doc,12,true).Main=="final","resume");
            Expect(Frame.Pick(track,doc,2.5,true).Main=="line a","backward seek");
            // Resolve() scans the user's Apple cache even with network=false. Test the
            // empty-result display using a synthetic miss and never touch that cache.
            var missing=new MatchResult(null,"No local match");
            var fallback=Frame.Pick(track,missing,5,true);
            Expect(fallback.Main==track.Label && fallback.Below==missing.Source && fallback.Active==null,"offline miss");
            Expect(Frame.Pick(null,null,0,false).Active==null,"idle without an active session");
            new Application();
            TestSweep();
            var w=new Overlay(true);
            w.ConfigureTest(false);
            w.TestMenus();
            w.RenderPalette();
            w.RenderSample(true,false,false,"tools");
            w.RenderSample(false,false,false,"plain");
            w.RenderSample(false,true,true,"long");
            Console.WriteLine("PASS WPF layout, captions, controls and menu");
        }
    }
}
