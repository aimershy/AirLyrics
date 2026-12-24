using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static AirLyrics.Caption;

namespace AirLyrics
{
    internal sealed partial class Overlay
    {
        internal sealed partial class GlassMenu
        {
            const string ReportIcon="M4 5 H5 M9 5 H20 M4 12 H5 M9 12 H16 M4 19 H5 M9 19 H13 M20 12 V16 M20 19 V19.2";
            StackPanel reportRow;
            TextBlock reportCount;
            Button retryButton;
            TextBlock retryHint,routeStatus;
            BatchMiss[] retryItems;
            BatchStartMode? shownRetry;
            int shownSlot;
            long shownSession;
            bool shownOnline;
            string ReportTitle=>host.BatchText("未缓存歌曲","未快取歌曲","Uncached songs","未保存の曲");
            string ReportSize=>string.Format(host.BatchText("{0} 首","{0} 首","{0}","{0} 曲"),host.lastMisses.Length);

            StackPanel ReportRow()
            {
                reportRow=new StackPanel();
                Rule(reportRow);
                var tail=Row();
                reportCount=Text("",12,dim);
                tail.Children.Add(reportCount);
                tail.Children.Add(Symbol("M9 5 L16 12 L9 19",dim,14));
                reportRow.Children.Add(ActionButton(Line(ReportIcon,ReportTitle,tail,blue),ReportTitle,
                    ShowReport,"batch-report"));
                RefreshReport();
                return reportRow;
            }

            // Present the list inside the user's menu. A finished background run
            // must never activate a window or steal focus from another application.
            internal void RefreshReport(bool present=false)
            {
                if(done || reportRow==null)return;
                bool show=!host.BatchActive && p.CacheAppleWords && host.lastMisses.Length>0;
                reportRow.Visibility=show ? Visibility.Visible : Visibility.Collapsed;
                reportCount.Text=ReportSize;
                if(present && show && sheet.Visibility!=Visibility.Visible)ShowReport();
                else RefreshRetry();
            }

            bool RetryOpen=>!done && sheet.Visibility==Visibility.Visible && retryButton!=null &&
                retryButton.IsDescendantOf(sheet);

            internal void RefreshRetry()
            {
                if(!RetryOpen || retryButton.IsPressed)return;
                if(!ReferenceEquals(retryItems,host.lastMisses)) {
                    shownRetry=null;
                    retryButton.IsEnabled=false;
                    retryHint.Text=host.BatchText("清单已更新，请重新打开。","清單已更新，請重新開啟。",
                        "The list has changed. Reopen it to retry.","リストが更新されました。開き直してください。");
                    AutomationProperties.SetHelpText(retryButton,retryHint.Text);
                    return;
                }
                PaintRetry(host.RetryEntry);
            }

            void PaintRetry(BatchStartMode entry)
            {
                if(!RetryOpen || retryButton.IsPressed)return;
                var route=host.lastRoute;
                bool canMove=entry==BatchStartMode.Ready || entry==BatchStartMode.Resume;
                int slot=canMove ? route?.Position(host.track)??-1 : -1;
                long session=canMove ? host.track?.SessionId??0 : 0;
                if(shownRetry==entry && shownOnline==p.OnlineEnabled &&
                    shownSlot==slot && shownSession==session)return;
                shownRetry=entry;
                shownOnline=p.OnlineEnabled;
                shownSlot=slot;
                shownSession=session;
                routeStatus.Foreground=slot>=0 ? blue : dim;
                routeStatus.Text=route==null ? host.BatchText("最近一批 · 按播放顺序","最近一批 · 依播放順序",
                    "Last batch · Queue order","直近の一括保存 · 再生順") :
                    slot<0 ? string.Format(host.BatchText("原队列已保存 · {0} 首","原佇列已儲存 · {0} 首",
                        "Saved queue · {0} tracks","保存済みのキュー · {0} 曲"),route.Count) :
                    string.Format(host.BatchText("已定位 · 第 {0} / {1} 首","已定位 · 第 {0} / {1} 首",
                        "Matched · {0} of {1}","曲を確認 · {0} / {1}"),slot+1,route.Count);
                bool enabled=entry!=BatchStartMode.CacheOff && entry!=BatchStartMode.CacheBusy &&
                    entry!=BatchStartMode.Busy;
                string hint=entry switch {
                    BatchStartMode.CacheOff=>T("请先开启「缓存苹果原版歌词」。"),
                    BatchStartMode.CacheBusy=>T("正在准备本机缓存，请稍候。"),
                    BatchStartMode.Busy=>T("正在处理，请稍候。"),
                    BatchStartMode.Ready=>host.BatchText(
                        "请先打开 Apple Music 歌词面板。重试会实际播放，沿原队列自动切歌，每首最多等 20 秒。",
                        "請先開啟 Apple Music 歌詞面板。重試會實際播放，沿原佇列自動切歌，每首最多等 20 秒。",
                        "Open the Apple Music lyrics panel. Songs will play and advance in the original queue. Each retry waits up to 20 seconds.",
                        "Apple Music の歌詞パネルを開いてください。元のキューで実際に再生し、自動で次の曲に進みます。各曲の待ち時間は最長 20 秒です。"),
                    BatchStartMode.Resume=>host.BatchText(
                        "请先打开 Apple Music 歌词面板。重试会恢复播放，沿原队列自动切歌，每首最多等 20 秒。",
                        "請先開啟 Apple Music 歌詞面板。重試會繼續播放，沿原佇列自動切歌，每首最多等 20 秒。",
                        "Open the Apple Music lyrics panel. Playback will resume and advance in the original queue. Each retry waits up to 20 seconds.",
                        "Apple Music の歌詞パネルを開いてください。元のキューで再生を再開し、自動で次の曲に進みます。各曲の待ち時間は最長 20 秒です。"),
                    BatchStartMode.Modes when route!=null=>host.BatchText(
                        "请关闭随机和循环播放，再回到原列表。当前只重试本机歌词，不切歌。",
                        "請關閉隨機和循環播放，再回到原列表。目前只重試本機歌詞，不切歌。",
                        "Turn off shuffle and repeat in the original queue. For now, retry only checks local lyrics.",
                        "元のキューでシャッフルとリピートをオフにしてください。現在は曲を切り替えず端末内の歌詞だけ確認します。"),
                    _ when route!=null=>host.BatchText(
                        "当前只重试本机歌词，不切歌。要自动切歌，请在 Apple Music 原播放列表中播放清单里的任意一首。",
                        "目前只重試本機歌詞，不切歌。若要自動切歌，請在 Apple Music 原播放列表中播放清單裡的任一首。",
                        "Retry checks local lyrics without changing playback. To enable auto-skip, play a song listed here from the original Apple Music queue.",
                        "現在は端末内の歌詞だけ確認します。自動で曲を切り替えるには、元のキューから一覧の曲を1曲再生してください。"),
                    _=>host.BatchText(
                        "无法定位原队列。只重新匹配本机的 Apple Music 原版歌词，不切歌。",
                        "無法定位原佇列。只重新比對本機的 Apple Music 原版歌詞，不切歌。",
                        "Original queue unavailable. Retry checks local Apple Music lyrics without changing playback.",
                        "元のキューが見つかりません。端末内の Apple Music の歌詞だけを照合し、曲は切り替えません。")
                };
                if(enabled && shownOnline)hint+=host.BatchText(
                    "联网只按歌名和歌手匹配曲目编号。","連網只按歌名和歌手比對曲目編號。",
                    " Online ID lookup uses only song title and artist.","曲 ID のオンライン検索には曲名とアーティスト名のみを使います。");
                retryHint.Text=hint;
                retryButton.IsEnabled=enabled;
                AutomationProperties.SetHelpText(retryButton,hint);
            }

            Button RetryAction(BatchMiss[] items)
            {
                var title=host.BatchText("一键重试","一鍵重試","Retry all","まとめて再試行");
                var content=Row();
                content.HorizontalAlignment=HorizontalAlignment.Center;
                var icon=Symbol(Refresh,Brushes.White,16);
                icon.Margin=new Thickness(0,0,7,0);
                content.Children.Add(icon);
                content.Children.Add(Text(title,13,Brushes.White,true));
                var face=Box(Ink("#FF0869D6"),9,content);
                face.Height=36;
                Button button=null;
                button=ActionButton(face,title,()=>{
                    if(!RetryOpen || button!=retryButton || !button.IsEnabled || !shownRetry.HasValue)return;
                    var shown=shownRetry.Value;
                    bool stale=shownSlot>=0 && (shownSession!=host.track?.SessionId ||
                        shownSlot!=host.lastRoute?.Position(host.track));
                    if(stale || !ReferenceEquals(items,host.lastMisses) || host.BatchActive || !p.CacheAppleWords ||
                        shownOnline!=p.OnlineEnabled || shown!=host.RetryEntry) {
                        RefreshRetry();
                        return;
                    }
                    sheet.Visibility=Visibility.Collapsed;
                    host.StartRetry(items,shown);
                    RefreshBatch();
                    if(batchButton.IsVisible)batchButton.BringIntoView();
                },"batch-retry",36);
                void Highlight()=>face.Opacity=button.IsMouseOver || button.IsKeyboardFocused ? .86 : 1;
                button.MouseEnter+=(s,e)=>Highlight();
                button.MouseLeave+=(s,e)=>Highlight();
                button.GotKeyboardFocus+=(s,e)=>Highlight();
                button.LostKeyboardFocus+=(s,e)=>Highlight();
                return button;
            }

            // The queue can contain thousands of tracks. Create visuals only
            // for visible rows and recycle their containers while scrolling.
            sealed class ReportList : ListBox
            {
                internal Func<int,UIElement> RowFor;
                protected override void PrepareContainerForItemOverride(DependencyObject element,object item)
                {
                    base.PrepareContainerForItemOverride(element,item);
                    var row=(ListBoxItem)element;
                    row.Content=RowFor((int)item);
                    row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    row.Padding=new Thickness(0);
                    row.BorderThickness=new Thickness(0);
                    row.Focusable=false;
                }
            }

            UIElement ReportItem(BatchMiss item,int i,int total)
            {
                var row=new DockPanel {Margin=new Thickness(8,0,8,0),Height=54};
                var index=Text((i+1).ToString("00"),11.5,dim);
                index.Width=total>999 ? 38 : total>99 ? 30 : 23;
                DockTo(row,index);
                int seconds=(int)Math.Round(item.Duration);
                var time=Text(seconds>0 ? $"{seconds/60}:{seconds%60:00}" : "—",11.5,dim);
                time.Margin=new Thickness(6,0,0,0);
                DockTo(row,time,Dock.Right);
                var lines=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
                lines.Children.Add(Text(item.Title,13,fg,true));
                var credit=string.Join(" · ",new[]{item.Artist,item.Album}.Where(x=>!string.IsNullOrWhiteSpace(x)));
                var detail=Text(credit,11.5,dim);
                detail.Margin=new Thickness(0,2,0,0);
                lines.Children.Add(detail);
                row.Children.Add(lines);
                row.ToolTip=item.Title+Environment.NewLine+credit;
                AutomationProperties.SetName(row,item.Title+" "+credit+" "+time.Text);
                return new Border {Child=row,BorderBrush=mute,BorderThickness=new Thickness(0,0,0,i+1==total?0:1)};
            }

            void ShowReport()
            {
                var items=host.lastMisses;
                if(done || items.Length==0 || host.BatchActive || !p.CacheAppleWords)return;
                host.reportPending=false;
                sheet.Children.Clear();
                var panel=new DockPanel {Margin=new Thickness(15)};
                var head=new DockPanel();
                var close=ActionButton(Symbol("M6 6 L18 18 M6 18 L18 6",dim,15),"Esc",
                    ()=>sheet.Visibility=Visibility.Collapsed,"batch-report-close",28);
                close.Width=28;
                DockTo(head,close,Dock.Right);
                var tile=Box(Ink(Dark?"#302589FF":"#16087CFA"),9,Symbol(ReportIcon,blue,20));
                tile.Width=tile.Height=32;
                tile.Margin=new Thickness(0,0,10,0);DockTo(head,tile);
                head.Children.Add(Text(ReportTitle,17,fg,true));
                DockTo(panel,head,Dock.Top);
                var summary=new DockPanel {Margin=new Thickness(1,12,3,9)};
                DockTo(summary,Text(ReportSize,12,dim,true),Dock.Right);
                routeStatus=Text("",12,dim,true);
                routeStatus.Tag="batch-queue-position";
                routeStatus.TextWrapping=TextWrapping.Wrap;
                routeStatus.TextTrimming=TextTrimming.None;
                summary.Children.Add(routeStatus);
                DockTo(panel,summary,Dock.Top);
                var list=new ReportList {
                    Tag="batch-report-list",RowFor=i=>ReportItem(items[i],i,items.Length),
                    ItemsSource=Enumerable.Range(0,items.Length).ToArray(),
                    BorderThickness=new Thickness(0),Background=Clear,MaxHeight=385,
                    IsTextSearchEnabled=false,Focusable=false
                };
                ScrollViewer.SetVerticalScrollBarVisibility(list,ScrollBarVisibility.Auto);
                ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
                ScrollViewer.SetCanContentScroll(list,true);
                VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
                VirtualizingPanel.SetScrollUnit(list,ScrollUnit.Pixel);
                var bar=new Style(typeof(ScrollBar));
                bar.Setters.Add(new Setter(TemplateProperty,SlimBar));
                bar.Setters.Add(new Setter(ForegroundProperty,dim));
                bar.Setters.Add(new Setter(WidthProperty,9d));
                list.Resources.Add(typeof(ScrollBar),bar);
                retryItems=items;
                shownRetry=null;
                retryButton=RetryAction(items);
                retryButton.Margin=new Thickness(0,10,0,0);
                DockTo(panel,retryButton,Dock.Bottom);
                retryHint=Text("",12,dim);
                retryHint.Tag="batch-retry-hint";
                retryHint.TextTrimming=TextTrimming.None;
                retryHint.TextWrapping=TextWrapping.Wrap;
                retryHint.LineHeight=17;
                var hintArea=new ScrollViewer {Content=retryHint,Margin=new Thickness(1,10,1,0),
                    VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                    MaxHeight=102,Focusable=false};
                hintArea.Resources.Add(typeof(ScrollBar),bar);
                DockTo(panel,hintArea,Dock.Bottom);
                var rows=Box(Ink(Dark?"#10FFFFFF":"#0B222F4F"),11,list);
                rows.Padding=new Thickness(2,1,2,1);
                panel.Children.Add(rows);
                var pop=Box(Ink(Dark?"#FF30323B":"#FFF8FAFE"),18,panel);
                pop.Margin=new Thickness(15);pop.MaxWidth=Math.Max(1,Width-30);
                pop.VerticalAlignment=VerticalAlignment.Center;
                pop.BorderBrush=stroke;pop.BorderThickness=new Thickness(1);
                pop.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=24,ShadowDepth=5,Opacity=.26};
                KeyboardNavigation.SetTabNavigation(pop,KeyboardNavigationMode.Cycle);
                // Keep Tab for the two actions. Arrow and paging keys browse the virtual list.
                pop.PreviewKeyDown+=(s,e)=>{
                    if(Keyboard.Modifiers!=ModifierKeys.None)return;
                    int page=Math.Max(1,(int)(list.ActualHeight/55));
                    int current=Math.Max(0,list.SelectedIndex);
                    int next=e.Key switch {
                        Key.Home=>0,Key.End=>items.Length-1,
                        Key.Down=>list.SelectedIndex+1,Key.Up=>current-1,
                        Key.PageDown=>current+page,Key.PageUp=>current-page,
                        _=>int.MinValue
                    };
                    if(next==int.MinValue)return;
                    list.SelectedIndex=Math.Max(0,Math.Min(items.Length-1,next));
                    list.ScrollIntoView(list.SelectedItem);
                    e.Handled=true;
                };
                sheet.Children.Add(pop);
                sheet.Visibility=Visibility.Visible;
                RefreshRetry();
                close.Focus();
            }
        }
    }
}
