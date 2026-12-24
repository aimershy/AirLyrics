using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Press=System.Windows.Controls.Button;
using static AirLyrics.Caption;

namespace AirLyrics
{
    internal sealed partial class Overlay
    {
        internal sealed partial class GlassMenu
        {
            const string Eye="M2 12 Q12 -3 22 12 Q12 27 2 12 Z M15.3 12 A3.3 3.3 0 1 1 8.7 12 A3.3 3.3 0 1 1 15.3 12";
            const string Lock="M7 10 V7 A5 5 0 0 1 17 7 V10 M6 10 H18 Q20 10 20 12 V19 Q20 21 18 21 H6 Q4 21 4 19 V12 Q4 10 6 10 Z M12 14 V17";
            const string Recenter="M3 20 H21 M12 3 V15 M6.5 10 L12 15.5 17.5 10";
            const string Rows="M3 5 H21 M3 10 H16 M3 16 H21 M3 21 H14";
            const string Translate="M2 5 H14 M8 2 V5 M12 5 Q10 14 3 17 M5 9 Q7 13 11 15 M12 21 L17 9 22 21 M14 17 H20";
            const string Glow="M10 3 C11 10 12 11 19 12 C12 13 11 14 10 21 C9 14 8 13 1 12 C8 11 9 10 10 3Z M19 2 V8 M16 5 H22";
            const string Contrast="M21 12 A9 9 0 0 1 3 12 A9 9 0 0 1 21 12 M12 3 V21 M15 4 V20 M18 6 V18";
            const string LyricsCache="M12 3 V14 M7 9 L12 14 17 9 M3 14 V18 Q3 21 6 21 H18 Q21 21 21 18 V14";
            const string ScanLyrics="M3 8 V5 Q3 3 5 3 H8 M16 3 H19 Q21 3 21 5 V8 M21 16 V19 Q21 21 19 21 H16 M8 21 H5 Q3 21 3 19 V16 M5 12 H19";
            const string Sync="M21 4 V10 H15 M21 10 A9.3 9.3 0 0 0 4 7 M3 20 V14 H9 M3 14 A9.3 9.3 0 0 0 20 17";
            const string Time="M21 12 A9 9 0 0 1 3 12 A9 9 0 0 1 21 12 M12 6.5 V12 L16 14.5";
            const string World="M21.5 12 A9.5 9.5 0 0 1 2.5 12 A9.5 9.5 0 0 1 21.5 12 M12 2.5 C6 6 6 18 12 21.5 C18 18 18 6 12 2.5 M3 12 H21";
            const string Cloud="M6.5 19 C0 19 0 10 6 10 C7 1 19 3 19 11 C24 11 24 19 18.5 19 Z";
            const string Folder="M2.5 6.5 Q2.5 4.5 4.5 4.5 H9 L11.5 7 H19.5 Q21.5 7 21.5 9 V17.5 Q21.5 19.5 19.5 19.5 H4.5 Q2.5 19.5 2.5 17.5 Z M3 10 H21";
            const string Refresh="M20 4 V10 H14 M20 10 A8.5 8.5 0 1 0 20 16";
            const string Power="M12 2 V12 M6.5 5.5 A8.6 8.6 0 1 0 17.5 5.5";
            const string Check="M4 12 L9.3 17.2 L20 6.6";
            readonly List<Border> rings=new List<Border>();
            Press scanButton;
            TextBlock cacheStatus;

            // Prefer the usual right-aligned value. Long translations and large counts
            // can use a second line without shrinking either label or losing a digit.
            sealed class CacheSummary : Panel
            {
                bool stacked;
                protected override Size MeasureOverride(Size available)
                {
                    foreach(UIElement item in Children)item.Measure(new Size(available.Width,double.PositiveInfinity));
                    var label=Children[0].DesiredSize;
                    var counts=Children[1].DesiredSize;
                    double width=label.Width+12+counts.Width;
                    stacked=width>available.Width;
                    return stacked ? new Size(Math.Max(label.Width,counts.Width),label.Height+counts.Height+14)
                        : new Size(width,Math.Max(LineHeight,Math.Max(label.Height,counts.Height)+10));
                }
                protected override Size ArrangeOverride(Size size)
                {
                    var label=Children[0].DesiredSize;
                    var counts=Children[1].DesiredSize;
                    Children[0].Arrange(new Rect(0,stacked?6:(size.Height-label.Height)/2,label.Width,label.Height));
                    Children[1].Arrange(new Rect(stacked?0:size.Width-counts.Width,
                        stacked?size.Height-6-counts.Height:(size.Height-counts.Height)/2,counts.Width,counts.Height));
                    return size;
                }
            }

            internal void RefreshAppleCache()
            {
                if(scanButton==null || done)return;
                bool enabled=p.CacheAppleWords;
                string Count(int n)=>n<0?T("统计中…"):n.ToString();
                string value=!enabled ? T("缓存已关闭") : host.preloading ? T("扫描中…") :
                    host.cachedSongs<0 && host.cachedLines<0 ? T("统计中…") :
                    string.Format(T("逐字 {0} · 逐行 {1}"),Count(host.cachedSongs),Count(host.cachedLines));
                scanButton.IsEnabled=enabled && !host.preloading;
                scanButton.Opacity=enabled ? 1 : .45;
                cacheStatus.Foreground=enabled && host.preloading ? blue : dim;
                if(cacheStatus.Text==value)return;
                cacheStatus.Text=value;
                AutomationProperties.SetItemStatus(scanButton,value);
            }

            void DismissThen(Action task)
            {
                if(IsVisible)Close();
                task();
            }
            void Compose()
            {
                Title=T("歌词设置");
                content=new StackPanel{ Margin=new Thickness(11,11,11,7)};
                body.Content=content;
                Header();
                var typography=Group();
                PaletteRow(typography);
                Rule(typography,10);
                FontRow(typography);
                Adjuster(typography,"字号","size",18,60,1,p.Size,34,n=>{
                    p.Size=(int)n;
                    host.SizeOverlay(true);
                    p.Left=host.Left;p.Top=host.Top;
                });
                Adjuster(typography,"字间距","spacing",0,8,.5,p.Spacing,2,n=>p.Spacing=n);

                var gap=Adjuster(typography,"行间距","line-gap",0,48,1,p.LineGap,8,n=>{
                    p.LineGap=n;
                    host.SizeOverlay(true);
                    p.Left=host.Left;p.Top=host.Top;
                });
                void EnableGap(bool visible){gap.IsEnabled=visible;gap.Opacity=visible?1:.52;}
                EnableGap(p.Second);

                var display=Group();
                var translated=Toggle("translate",Translate,T("优先显示中文翻译"),()=>p.Translation,v=>p.Translation=v);
                translated.IsEnabled=p.Second;
                display.Children.Add(Toggle("second",Rows,T("显示第二行"),()=>p.Second,v=>{
                    p.Second=v;EnableGap(v);translated.IsEnabled=v;host.SizeOverlay(true);
                    p.Left=host.Left;p.Top=host.Top;
                }));
                Rule(display);display.Children.Add(translated);Rule(display);
                display.Children.Add(Toggle("words",Glow,T("逐字高亮"),()=>p.Highlight,host.SetHighlight));
                Rule(display);display.Children.Add(Toggle("panel",Contrast,T("半透明底色"),()=>p.Panel,v=>p.Panel=v));

                var extra=Group();
                var appleCache=Toggle("apple-cache",LyricsCache,T("缓存苹果原版歌词"),
                    ()=>p.CacheAppleWords,v=>{host.SetCacheAppleWords(v);RefreshAppleCache();RefreshBatch();});
                string cacheTip=T("已核实的 Apple Music 原版逐字和逐行歌词分别在本机加密保存。\n关闭后会清空两种缓存、未缓存歌曲清单和队列记录。");
                appleCache.ToolTip=cacheTip;
                AutomationProperties.SetHelpText(appleCache,cacheTip);
                extra.Children.Add(appleCache);
                Rule(extra);
                string scanTitle=T("扫描本机原版歌词");
                var scanRow=new DockPanel {Margin=new Thickness(9,0,9,0)};
                var scanGlyph=Symbol(ScanLyrics,blue,17);
                scanGlyph.Margin=new Thickness(0,0,9,0);
                DockTo(scanRow,scanGlyph);
                var summary=new CacheSummary();
                var scanLabel=Text(scanTitle,13,blue);
                cacheStatus=Text("",12,dim);
                scanLabel.TextWrapping=cacheStatus.TextWrapping=TextWrapping.Wrap;
                scanLabel.TextTrimming=cacheStatus.TextTrimming=TextTrimming.None;
                summary.Children.Add(scanLabel);summary.Children.Add(cacheStatus);
                scanRow.Children.Add(summary);
                scanButton=ActionButton(scanRow,scanTitle,host.PreloadAppleWords,"apple-scan",double.NaN);
                string scanTip=T("只扫描 Apple Music 已写入本机的原版逐字歌词，不联网下载。\n原版逐行歌词在播放该曲时核实后单独保存。");
                scanButton.ToolTip=scanTip;
                ToolTipService.SetShowOnDisabled(scanButton,true);
                AutomationProperties.SetHelpText(scanButton,scanTip);
                extra.Children.Add(scanButton);
                RefreshAppleCache();
                Rule(extra);
                extra.Children.Add(BatchRow());
                extra.Children.Add(ReportRow());
                Rule(extra);
                var autoSync=Toggle("auto-sync",Sync,T("自动校准"),()=>p.AutoSync,v=>host.SetAutoSync(v));
                autoSync.ToolTip=T("切歌时自动对齐，播放中持续纠偏。手动校准仍生效。");
                extra.Children.Add(autoSync);
                Rule(extra);
                delay=Text(host.TimeLabel(p.GlobalAdvance),12,fg,true);
                trim=Text(host.TimeLabel(host.adjustment),12,fg,true);
                void OffsetBy(double delta,bool single=false) {
                    host.Offset(delta,single);
                    RefreshStatus(status.Text);
                }
                extra.Children.Add(Line(Time,T("全局校准"),Stepper("time",delay,103,
                    ()=>OffsetBy(-.25),()=>OffsetBy(.25),()=>OffsetBy(double.NaN),
                    T("所有歌曲延后 0.25 秒"),T("所有歌曲提前 0.25 秒"))));
                Rule(extra);
                const string Note="M9 17 V5 L20 3 V15 M9 8 L20 6 M9 17 A3.5 3 0 1 1 2 17 A3.5 3 0 1 1 9 17 M20 15 A3.5 3 0 1 1 13 15 A3.5 3 0 1 1 20 15";
                songTiming=Line(Note,T("本曲微调"),Stepper("trim",trim,103,
                    ()=>OffsetBy(-.05,true),()=>OffsetBy(.05,true),()=>OffsetBy(double.NaN,true),
                    T("仅本曲延后 0.05 秒"),T("仅本曲提前 0.05 秒")));
                lastAll=double.NaN;
                RefreshStatus(status.Text);
                extra.Children.Add(songTiming);Rule(extra);
                var flag=Row();
                flag.Children.Add(Text(AirLyrics.Language.Names[Math.Max(0,Array.IndexOf(AirLyrics.Language.Codes,p.Locale))],12,dim));
                var arrow=Symbol("M7 9 L12 4 L17 9 M7 15 L12 20 L17 15",dim,14);arrow.Margin=new Thickness(5,0,0,0);
                flag.Children.Add(arrow);
                extra.Children.Add(ActionButton(Line(World,T("界面语言 / Language"),flag),T("界面语言 / Language"),
                    Languages,"language"));
                Rule(extra);
                var web=Toggle("online",Cloud,T("联网补充歌词"),()=>p.OnlineEnabled,v=>{
                    if(!v && host.batch?.Stage==BatchStage.Rematching)host.StopBatch();
                    p.OnlineEnabled=v;host.Fetch(true);
                    host.Flash(T(v?"允许联网查询歌名和歌手":"已切换到本机歌词"));
                });
                web.ToolTip=T("仅使用歌名和歌手向 Apple、酷狗音乐、网易云音乐或 AMLL 查询");
                extra.Children.Add(web);
                if(p.LocalFiles.ContainsKey(host.key)){
                    Rule(extra);
                    extra.Children.Add(ActionButton(Line(Folder,T("取消本曲的文件关联"),null),T("取消本曲的文件关联"),
                        ()=>DismissThen(()=>{p.LocalFiles.Remove(host.key);host.Save();host.Fetch(true);}),"unlink"));
                }
                Footer();
            }

            void Header()
            {
                var head=new DockPanel { Height=42,Margin=new Thickness(5,0,2,10) };
                var logo=new LinearGradientBrush(Color.FromRgb(255,119,131),Color.FromRgb(234,36,94),79);
                var wave=Symbol("M2.5 10 V14 M7.2 6 V18 M12 2.5 V21.5 M16.8 7 V17 M21.5 9.7 V14.3",Brushes.White,23);
                ((Path)((Canvas)wave.Child).Children[0]).StrokeThickness=2.6;
                var app=Box(logo,10,wave);
                app.Width=36;app.Height=36;app.Margin=new Thickness(0,0,10,0);DockTo(head,app);
                var actions=Row();
                void AddIcon(string id,string path,string title,Action action)
                {
                    var b=ActionButton(Symbol(path,fg,18),T(title),()=>DismissThen(action),id,30,true);
                    b.Width=33; actions.Children.Add(b);
                }
                AddIcon("visibility",Eye+(host.IsVisible?"":" M4 3 L20 21"),host.IsVisible?"隐藏桌面歌词":"显示桌面歌词",
                    ()=>{if(host.IsVisible)host.Hide();else host.Restore();});
                AddIcon("lock",host.locked?Lock.Replace("V10 M6","V7 M6"):Lock,
                    host.locked?"解锁并显示歌词":"锁定并允许鼠标穿透",
                    ()=>{if(host.locked)host.Restore();else host.SetLocked(true);});
                AddIcon("recenter",Recenter,"回到屏幕底部",()=>{
                    p.Left=null;p.Top=null;host.Save();host.SizeOverlay(false);host.Restore();
                });
                var capsule=Box(fill,11,actions);capsule.VerticalAlignment=VerticalAlignment.Center;
                capsule.BorderBrush=stroke;capsule.BorderThickness=new Thickness(1);
                DockTo(head,capsule,Dock.Right);
                var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,4,0)};
                labels.Children.Add(Text(T("轻词"),15,fg,true));
                if(status.Parent is Panel old)old.Children.Remove(status);
                status.TextTrimming=TextTrimming.CharacterEllipsis;
                status.FontSize=11.5;status.Foreground=dim;status.Margin=new Thickness(0,1,0,0);
                status.Text=host.track==null?T("等待播放"):host.result==null?T("正在匹配"):
                    host.result.Song==null?T("暂无同步歌词"):host.result.Label(p.Highlight,p.Locale);
                status.ToolTip=status.Text;
                labels.Children.Add(status);head.Children.Add(labels);
                content.Children.Add(head);
            }

            void PaletteRow(StackPanel rows)
            {
                var label=new DockPanel { Height=26,Margin=new Thickness(10,2,10,0) };
                colorName=Text(Palette.Name(p.Theme,p.Locale),12,dim);
                DockTo(label,colorName,Dock.Right);label.Children.Add(Text(T("歌词颜色")));
                rows.Children.Add(label);
                rings.Clear();
                var colors=new UniformGrid{Rows=1,Columns=Palette.Count,Margin=new Thickness(5,1,5,7)};
                for(int i=0;i<Palette.Count;i++){
                    int index=i;
                    var dot=new Ellipse {Width=19,Height=19,Fill=Palette.Accent(i),Stroke=Ink("#25000822"),StrokeThickness=.7};
                    var ring=Box(Clear,14,dot);ring.Width=27;ring.Height=27;ring.BorderThickness=new Thickness(1.7);
                    rings.Add(ring);
                    var b=ActionButton(ring,Palette.Name(i,p.Locale),()=>{
                        p.Theme=index;host.PreviewColor(null);SelectRing(index);Change();
                    },"theme"+i,29);
                    b.MouseEnter+=(s,e)=>{host.PreviewColor(index);SelectRing(index);};
                    b.MouseLeave+=(s,e)=>{host.PreviewColor(null);SelectRing(p.Theme);};
                    colors.Children.Add(b);
                }
                rows.Children.Add(colors);
                SelectRing(p.Theme);
            }
            void SelectRing(int index)
            {
                colorName.Text=Palette.Name(index,p.Locale);
                for(int i=0;i<rings.Count;i++)
                    rings[i].BorderBrush=i==index?blue:Clear;
            }
            void Languages()
            {
                sheet.Children.Clear();
                var list=new StackPanel {Margin=new Thickness(5)};
                for(int i=0;i<AirLyrics.Language.Codes.Length;i++){
                    var code=AirLyrics.Language.Codes[i];var name=AirLyrics.Language.Names[i];
                    var inner=new DockPanel{Margin=new Thickness(10,0,10,0)};
                    if(p.Locale==code)DockTo(inner,Symbol(Check,blue,17),Dock.Right);
                    inner.Children.Add(Text(name));
                    list.Children.Add(ActionButton(inner,name,()=>{
                        sheet.Visibility=Visibility.Collapsed;
                        host.SwitchLanguage(code);Compose();
                    },"locale"+i));
                }
                var pop=Box(Ink(Dark?"#FF343540":"#FFF9FAFE"),14,list);
                pop.BorderBrush=stroke;pop.BorderThickness=new Thickness(1);
                pop.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=18,ShadowDepth=4,Opacity=.23};
                pop.Width=168;pop.VerticalAlignment=VerticalAlignment.Bottom;pop.HorizontalAlignment=HorizontalAlignment.Right;
                pop.Margin=new Thickness(0,0,16,48);sheet.Children.Add(pop);sheet.Visibility=Visibility.Visible;
                list.Children[Math.Max(0,Array.IndexOf(AirLyrics.Language.Codes,p.Locale))].Focus();
            }
            void Footer()
            {
                var line=new UniformGrid {Rows=1,Columns=3,Margin=new Thickness(0,-1,0,0)};
                void Item(string id,string glyph,string shortName,string full,Action action,bool quit=false)
                {
                    var row=Row();row.HorizontalAlignment=HorizontalAlignment.Center;
                    var icon=Symbol(glyph,quit?red:dim,15);icon.Margin=new Thickness(0,0,5,0);row.Children.Add(icon);
                    row.Children.Add(Text(T(shortName),12,quit?red:fg));
                    var b=ActionButton(row,T(full),()=>DismissThen(action),id,31,true);
                    b.IsEnabled=quit || host.track!=null;
                    line.Children.Add(b);
                }
                Item("import",Folder,"导入歌词","为本曲导入歌词…",host.Import);
                Item("retry",Refresh,"重新匹配","重新匹配歌词",()=>host.Fetch(true));
                Item("quit",Power,"退出轻词","退出轻词",host.Close,true);
                content.Children.Add(line);
            }
        }
    }
}
