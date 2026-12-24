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
            const string BatchNotice="轻词只处理 Apple Music 当前播放队列。每首歌都会实际播放。";
            Press batchButton,batchStart;
            TextBlock batchCount,batchMessage,batchHint;
            StackPanel batchLines;
            bool? showingStop;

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
                PaintBatch(host.BatchActive,host.BatchCount,host.BatchStatus,host.CanStartBatch);
            }
            void PaintBatch(bool active,int count,string message,bool ready)
            {
                if(showingStop!=active) {
                    showingStop=active;
                    string label=T(active?"停止批量缓存":"批量缓存");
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
                string value=active || count>0 ? string.Format(T("本批 {0} 首"),count) : "";
                message=message??"";
                if(batchMessage.Text!=message || batchCount.Text!=value) {
                    batchCount.Text=value;
                    batchMessage.Text=message;
                    AutomationProperties.SetItemStatus(batchButton,(value+" "+message).Trim());
                }
                batchMessage.Visibility=message.Length>0?Visibility.Visible:Visibility.Collapsed;
                if(batchStart!=null && sheet.Visibility==Visibility.Visible && batchStart.IsDescendantOf(sheet)) {
                    batchStart.IsEnabled=ready && !active;
                    batchHint.Visibility=ready?Visibility.Collapsed:Visibility.Visible;
                }
            }

            void ShowBatch()
            {
                sheet.Children.Clear();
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
                        host.BatchActive || !host.CanStartBatch)return;
                    // Make room for progress inside the open menu, even at the bottom of the screen.
                    if(IsVisible && ActualHeight>0)MaxHeight=Math.Min(MaxHeight,ActualHeight);
                    sheet.Visibility=Visibility.Collapsed;
                    host.StartBatch();
                    RefreshBatch();
                    if(batchButton.IsVisible)batchButton.BringIntoView();
                },true);
                actions.Children.Add(batchStart);
                DockTo(panel,actions,Dock.Bottom);
                batchHint=Paragraph("请先开启苹果逐字歌词缓存并播放歌曲。",red,12.5);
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
                Step("3","从想缓存的第一首歌开始播放。");
                var instructions=Box(Ink(Dark?"#10FFFFFF":"#0D0869D6"),12,steps);
                instructions.Margin=new Thickness(0,12,0,12);
                body.Children.Add(instructions);
                body.Children.Add(Paragraph("核实并缓存 Apple Music 原版逐字歌词后，才会切到下一首。",fg));
                var timeout=Paragraph("等 20 秒仍没有原版逐字歌词，轻词会停止批量缓存并尝试暂停当前歌曲。请手动处理后重新开始。",dim,12.5);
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
