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
                summary.Children.Add(Text(host.BatchText("最近一批 · 按播放顺序","最近一批 · 依播放順序",
                    "Last batch · Queue order","直近の一括保存 · 再生順"),12,dim));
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
                var rows=Box(Ink(Dark?"#10FFFFFF":"#0B222F4F"),11,list);
                rows.Padding=new Thickness(2,1,2,1);
                panel.Children.Add(rows);
                var pop=Box(Ink(Dark?"#FF30323B":"#FFF8FAFE"),18,panel);
                pop.Margin=new Thickness(15);pop.MaxWidth=Math.Max(1,Width-30);
                pop.VerticalAlignment=VerticalAlignment.Center;
                pop.BorderBrush=stroke;pop.BorderThickness=new Thickness(1);
                pop.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=24,ShadowDepth=5,Opacity=.26};
                KeyboardNavigation.SetTabNavigation(pop,KeyboardNavigationMode.Cycle);
                sheet.Children.Add(pop);
                sheet.Visibility=Visibility.Visible;
                close.Focus();
            }
        }
    }
}
