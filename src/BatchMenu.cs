using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Press=System.Windows.Controls.Button;
using static AirLyrics.Caption;

namespace AirLyrics
{
    internal sealed partial class Overlay
    {
        internal sealed partial class GlassMenu
        {
            const string QueueIcon="M3 5 H21 M3 11 H12 M3 17 H10 M15 11 L22 16 L15 21 Z";
            const string StopIcon="M21 12 A9 9 0 1 1 3 12 A9 9 0 1 1 21 12 M9 9 H15 V15 H9 Z";
            const string SkipIcon="M5 4.5 L16 12 L5 19.5 Z M19 4.5 V19.5";
            const string BatchNotice="轻词只处理 Apple Music 当前播放队列。每首歌都会实际播放。";
            const string BatchRules="只计入已核实并保存的 Apple Music 原版歌词。逐字歌词确认后即可切歌。若只有逐行歌词，等满 20 秒才计入本批并切歌。";
            const string BatchSkipHint="等满 20 秒仍未核实苹果原版歌词时，开启则将本曲记入「未缓存歌曲」并切歌，关闭则停止批量缓存并尝试暂停。";
            const string BatchTimeout="等待期间若已临近曲末，轻词仍会停止并尝试暂停。其他平台补词和手动导入不算原版。";
            Press batchButton,batchStart,batchAutoSkip;
            TextBlock batchCount,batchMessage,batchHint,batchStartLabel;
            StackPanel batchLines;
            bool? showingStop;
            BatchStartMode? shownEntry;

            Press BatchRow()
            {
                batchLines=new StackPanel();
                showingStop=null;
                batchButton=ActionButton(batchLines,T("批量缓存"),()=>{
                    if(host.BatchActive) {
                        host.StopBatch();
                        RefreshBatch();
                    } else ShowBatch();
                },"apple-batch",double.NaN);
                RefreshBatch();
                return batchButton;
            }

            internal void RefreshBatch()
            {
                if(done || batchButton==null)return;
                PaintBatch(host.BatchActive,host.BatchCount,host.BatchMenuStatus,host.BatchEntry);
                RefreshRetry();
            }
            void PaintBatch(bool active,int count,string message,BatchStartMode entry)
            {
                if(showingStop!=active) {
                    showingStop=active;
                    string label=active && host.batch?.Retry==true ?
                        host.BatchText("停止重试","停止重試","Stop retry","再試行を停止") :
                        T(active?"停止批量缓存":"批量缓存");
                    var tail=Row();
                    batchCount=Text("",12,active?red:dim,active);
                    tail.Children.Add(batchCount);
                    if(!active)tail.Children.Add(Symbol("M9 5 L16 12 L9 19",dim,14));
                    batchLines.Children.Clear();
                    batchLines.Children.Add(Line(active?StopIcon:QueueIcon,label,tail,active?red:blue));
                    batchMessage=Text("",12,dim);
                    batchMessage.Margin=new Thickness(35,-3,9,7);
                    batchMessage.TextWrapping=TextWrapping.Wrap;
                    batchMessage.TextTrimming=TextTrimming.None;
                    batchLines.Children.Add(batchMessage);
                    AutomationProperties.SetName(batchButton,label);
                    batchButton.ToolTip=active?label:T(BatchNotice);
                }
                string value=host.batch?.Retry==true ? string.Format(
                    host.BatchText("已补 {0} 首","已補 {0} 首","{0} saved","保存済み {0} 曲"),count)
                    : active || count>0 ? string.Format(T("本批 {0} 首"),count) : "";
                message=message??"";
                if(batchMessage.Text!=message || batchCount.Text!=value) {
                    batchCount.Text=value;
                    batchMessage.Text=message;
                    AutomationProperties.SetItemStatus(batchButton,(value+" "+message).Trim());
                }
                batchMessage.Visibility=message.Length>0?Visibility.Visible:Visibility.Collapsed;
                if(batchStart!=null && sheet.Visibility==Visibility.Visible && batchStart.IsDescendantOf(sheet)) {
                    batchAutoSkip.IsEnabled=!active && entry!=BatchStartMode.Busy;
                    PaintBatchEntry(active?BatchStartMode.Busy:entry);
                }
            }

            void PaintBatchEntry(BatchStartMode entry)
            {
                // Keep the consent label stable between pressing and releasing the button.
                if(shownEntry==entry || batchStart.IsPressed)return;
                shownEntry=entry;
                bool resume=entry==BatchStartMode.Resume;
                string hint=entry switch {
                    BatchStartMode.CacheOff=>T("请先开启「缓存苹果原版歌词」。"),
                    BatchStartMode.CacheBusy=>T("正在准备本机缓存，请稍候。"),
                    BatchStartMode.NoSession=>T("未检测到当前曲目，请先在 Apple Music 播放一首歌。"),
                    BatchStartMode.NoDuration=>T("正在等待 Apple Music 提供歌曲时长。"),
                    BatchStartMode.Modes=>T("请在 Apple Music 中关闭随机播放和循环播放。"),
                    BatchStartMode.ManualPlay=>T("请在 Apple Music 中点播放，再开始缓存。"),
                    BatchStartMode.Resume=>T("继续播放后会重新核对这首歌，不会直接跳过。"),
                    BatchStartMode.Ready=>"",
                    _=>T("正在处理，请稍候。")
                };
                batchStartLabel.Text=T(resume?"继续播放并缓存":"开始自动切歌");
                batchHint.Text=hint;
                batchHint.Foreground=resume?Ink(Dark?"#FF94C6FF":"#FF145FAF"):dim;
                batchHint.Visibility=hint.Length==0?Visibility.Collapsed:Visibility.Visible;
                batchStart.IsEnabled=resume || entry==BatchStartMode.Ready;
                AutomationProperties.SetName(batchStart,batchStartLabel.Text);
                AutomationProperties.SetHelpText(batchStart,hint);
            }

            void ShowBatch()
            {
                sheet.Children.Clear();
                shownEntry=null;
                var panel=new DockPanel {Margin=new Thickness(17,17,17,16)};
                var pop=Box(Ink(Dark?"#FF30323B":"#FFF8FAFE"),18,panel);
                pop.Margin=new Thickness(15);pop.MaxWidth=Math.Max(1,Width-30);pop.VerticalAlignment=VerticalAlignment.Center;
                pop.BorderBrush=stroke;pop.BorderThickness=new Thickness(1);
                pop.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=24,ShadowDepth=5,Opacity=.26};
                KeyboardNavigation.SetTabNavigation(pop,KeyboardNavigationMode.Cycle);
                var head=new DockPanel {Margin=new Thickness(0,0,0,11)};
                var tile=Box(Ink(Dark?"#302589FF":"#16087CFA"),9,Symbol(QueueIcon,blue,21));
                tile.Width=tile.Height=32;tile.Margin=new Thickness(0,0,10,0);
                DockTo(head,tile);head.Children.Add(Text(T("批量缓存"),17,fg,true));
                DockTo(panel,head,Dock.Top);

                TextBlock Paragraph(string key,Brush brush,double size=13) {
                    var line=Text(T(key),size,brush);
                    line.TextWrapping=TextWrapping.Wrap;line.TextTrimming=TextTrimming.None;
                    line.LineHeight=19;
                    return line;
                }
                var actions=new DockPanel {Margin=new Thickness(0,14,0,0)};
                Press Command(string key,string tag,Action run,bool primary) {
                    var label=Text(T(key),13,primary?Brushes.White:fg,true);
                    if(primary)batchStartLabel=label;
                    label.TextAlignment=TextAlignment.Center;
                    var face=Box(primary?Ink("#FF0869D6"):mute,9,label);
                    face.Height=36;
                    var button=ActionButton(face,T(key),run,tag,36);
                    button.MouseEnter+=(s,e)=>face.Opacity=.85;
                    button.MouseLeave+=(s,e)=>face.Opacity=1;
                    return button;
                }
                var cancel=Command("取消","batch-cancel",()=>sheet.Visibility=Visibility.Collapsed,false);
                cancel.Width=91;cancel.Margin=new Thickness(0,0,8,0);
                DockTo(actions,cancel);
                batchStart=Command("开始自动切歌","batch-start",()=>{
                    if(done || sheet.Visibility!=Visibility.Visible || !batchStart.IsEnabled ||
                        !shownEntry.HasValue || !batchStart.IsDescendantOf(sheet))return;
                    var shown=shownEntry.Value;
                    if(host.BatchActive || shown!=host.BatchEntry) {
                        RefreshBatch();
                        return;
                    }
                    // Make room for progress inside the open menu, even at the bottom of the screen.
                    if(IsVisible && ActualHeight>0)MaxHeight=Math.Min(MaxHeight,ActualHeight);
                    sheet.Visibility=Visibility.Collapsed;
                    host.StartBatch(shown);
                    RefreshBatch();
                    if(batchButton.IsVisible)batchButton.BringIntoView();
                },true);
                actions.Children.Add(batchStart);
                DockTo(panel,actions,Dock.Bottom);
                batchHint=Paragraph("",dim,12.5);
                batchHint.Margin=new Thickness(0,9,0,0);
                DockTo(panel,batchHint,Dock.Bottom);

                var body=new StackPanel();
                body.Children.Add(Paragraph(BatchNotice,fg));
                var steps=new StackPanel {Margin=new Thickness(11,6,9,7)};
                void Step(string n,string key) {
                    var row=new DockPanel {Margin=new Thickness(0,4,0,4)};
                    var number=Text(n,12,Dark?Ink("#FF83BDFF"):Ink("#FF0865CA"),true);
                    number.TextAlignment=TextAlignment.Center;
                    var badge=Box(Ink(Dark?"#302589FF":"#19087CFA"),10,number);
                    badge.Width=badge.Height=20;badge.VerticalAlignment=VerticalAlignment.Top;
                    badge.Margin=new Thickness(0,0,8,0);
                    DockTo(row,badge);row.Children.Add(Paragraph(key,fg));
                    steps.Children.Add(row);
                }
                Step("1","手动打开 Apple Music 歌词面板。");
                Step("2","关闭随机播放、循环播放和自动播放。");
                Step("3","选好要缓存的第一首歌。");
                var instructions=Box(Ink(Dark?"#10FFFFFF":"#0D0869D6"),12,steps);
                instructions.Margin=new Thickness(0,12,0,12);
                body.Children.Add(instructions);
                body.Children.Add(Paragraph(BatchRules,fg));
                var skipOptions=new StackPanel {Margin=new Thickness(3,2,3,9)};
                batchAutoSkip=Toggle("batch-auto-skip",SkipIcon,T("自动跳过"),()=>p.AutoSkipMissing,value=>{
                    if(!done && !host.BatchActive && batchAutoSkip.IsEnabled && sheet.Visibility==Visibility.Visible)
                        p.AutoSkipMissing=value;
                });
                var skipHint=Paragraph(BatchSkipHint,dim,12.5);
                skipHint.Margin=new Thickness(9,0,9,0);
                AutomationProperties.SetHelpText(batchAutoSkip,skipHint.Text);
                skipOptions.Children.Add(batchAutoSkip);
                skipOptions.Children.Add(skipHint);
                var skipCard=Box(Ink(Dark?"#10FFFFFF":"#0C222F4F"),12,skipOptions);
                skipCard.Margin=new Thickness(0,11,0,3);
                body.Children.Add(skipCard);
                var timeout=Paragraph(BatchTimeout,dim,12.5);
                timeout.Margin=new Thickness(0,7,0,0);
                body.Children.Add(timeout);
                var details=new ScrollViewer {Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
                var bar=new Style(typeof(ScrollBar));
                bar.Setters.Add(new Setter(TemplateProperty,SlimBar));
                bar.Setters.Add(new Setter(ForegroundProperty,dim));
                bar.Setters.Add(new Setter(WidthProperty,9d));
                details.Resources.Add(typeof(ScrollBar),bar);
                panel.Children.Add(details);
                sheet.Children.Add(pop);
                sheet.Visibility=Visibility.Visible;
                RefreshBatch();
                cancel.Focus();
            }
        }
    }
}
