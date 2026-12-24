using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Press=System.Windows.Controls.Button;
using static AirLyrics.Caption;

namespace AirLyrics
{
    internal sealed partial class Overlay
    {
        internal sealed partial class GlassMenu : GlassWindow
        {
            readonly Brush fg,dim,blue,mute,fill,hover,stroke,red;
            readonly Overlay host;
            readonly Preferences p;
            readonly ContentControl body=new ContentControl {HorizontalContentAlignment=HorizontalAlignment.Stretch};
            readonly Grid sheet=new Grid {Visibility=Visibility.Collapsed};
            readonly ScrollViewer scroll=new ScrollViewer {HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false};
            readonly TextBlock status=new TextBlock();
            readonly DispatcherTimer delayedSave=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
            TextBlock colorName,delay,trim;
            DockPanel songTiming;
            double lastAll,lastLocal;
            StackPanel content;
            bool dirty,done;
            const double LineHeight=34;
            string T(string key)=>host.T(key);
            static readonly Brush Clear=Brushes.Transparent;

            internal GlassMenu(Overlay parent,bool? theme=null):base(theme)
            {
                host=parent;p=parent.prefs;
                Width=342;
                Title=host.T("歌词设置");
                fg=Ink(Dark?"#FFF7F8FC":"#FF181B25");
                dim=Ink(Dark?"#FFC0C4CF":"#FF555C6D");
                blue=Ink(Dark?"#FF2589FF":"#FF087CFA");
                red=Ink(Dark?"#FFFF8988":"#FFD53043");
                mute=Ink(Dark?"#35FFFFFF":"#240D182A");
                fill=Ink(Dark?"#18FFFFFF":"#65FFFFFF");
                hover=Ink(Dark?"#21FFFFFF":"#11022252");
                stroke=Ink(Dark?"#19FFFFFF":"#8AFFFFFF");
                Foreground=fg;
                TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
                scroll.Content=body;
                Surface.Children.Add(scroll);Surface.Children.Add(sheet);
                sheet.Background=Ink("#180E1120");
                sheet.IsVisibleChanged+=(s,e)=>{if(!sheet.IsVisible)host.PreviewFont(null);};
                sheet.MouseLeftButtonDown+=(s,e)=>{if(e.OriginalSource==sheet){sheet.Visibility=Visibility.Collapsed;e.Handled=true;}};
                delayedSave.Tick+=(s,e)=>Flush();
                Deactivated+=(s,e)=>{if(IsVisible && !done)Close();};
                PreviewKeyDown+=(s,e)=>{
                    if(e.Key!=Key.Escape)return;
                    if(sheet.IsVisible)sheet.Visibility=Visibility.Collapsed;
                    else Close();
                    e.Handled=true;
                };
                Closed+=(s,e)=>{done=true;Flush();host.PreviewColor(null);host.PreviewFont(null);};
                Compose();
            }
            void Flush() { delayedSave.Stop();if(dirty){dirty=false;host.Save();} }
            void Change()
            {
                host.Draw();
                dirty=true;delayedSave.Stop();delayedSave.Start();
            }
            internal void RefreshStatus(string label)
            {
                if(status.Text!=label) {status.Text=label;status.ToolTip=label;}
                if(delay!=null) {
                    if(lastAll==p.GlobalAdvance && lastLocal==host.adjustment && songTiming.IsEnabled==(host.track!=null))return;
                    lastAll=p.GlobalAdvance;lastLocal=host.adjustment;
                    string all=host.TimeLabel(p.GlobalAdvance),local=host.TimeLabel(host.adjustment);
                    if(delay.Text!=all)delay.Text=all;
                    if(trim.Text!=local)trim.Text=local;
                    songTiming.IsEnabled=host.track!=null;
                    songTiming.Opacity=songTiming.IsEnabled?1:.5;
                    songTiming.ToolTip=T("本曲总校准")+"  ·  "+host.TimeLabel(host.TotalAdvance);
                }
            }
            TextBlock Text(string text,double size=13,Brush brush=null,bool medium=false)
            {
                return new TextBlock{Text=text,FontSize=size,Foreground=brush??fg,VerticalAlignment=VerticalAlignment.Center,
                    FontWeight=medium?FontWeights.SemiBold:FontWeights.Normal,TextTrimming=TextTrimming.CharacterEllipsis};
            }
            static Border Box(Brush b,double radius,UIElement child=null)
                =>new Border { Background=b,CornerRadius=new CornerRadius(radius),Child=child };
            static StackPanel Row()=>new StackPanel { Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center };
            static void DockTo(DockPanel row, UIElement element, Dock where=Dock.Left)
            {
                DockPanel.SetDock(element,where);row.Children.Add(element);
            }
            static Viewbox Symbol(string data,Brush color,double size=16)
            {
                var canvas=new Canvas {Width=24,Height=24};
                canvas.Children.Add(new Path{Data=Geometry.Parse(data),Stroke=color,StrokeThickness=1.8,
                    StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round});
                return new Viewbox{Child=canvas,Width=size,Height=size,VerticalAlignment=VerticalAlignment.Center};
            }
            static readonly ControlTemplate Flat=ButtonTemplate();
            static ControlTemplate ButtonTemplate()
            {
                var border=new FrameworkElementFactory(typeof(Border));
                border.SetValue(Border.CornerRadiusProperty,new CornerRadius(7));
                border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Press.BackgroundProperty));
                var label=new FrameworkElementFactory(typeof(ContentPresenter));
                label.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
                border.AppendChild(label);
                return new ControlTemplate(typeof(Press)){VisualTree=border};
            }
            Press ActionButton(UIElement child,string title,Action click,string id,double h=LineHeight,bool tip=false)
            {
                var b=new Press{Content=child,Height=h,Cursor=Cursors.Hand,Template=Flat,Background=Clear,Tag=id};
                AutomationProperties.SetName(b,title);
                if(tip) { b.ToolTip=title;ToolTipService.SetInitialShowDelay(b,350); }
                void Shade()=>b.Background=b.IsMouseOver || b.IsKeyboardFocused?hover:Clear;
                b.MouseEnter+=(s,e)=>Shade();b.MouseLeave+=(s,e)=>Shade();
                b.GotKeyboardFocus+=(s,e)=>Shade();b.LostKeyboardFocus+=(s,e)=>Shade();
                b.IsEnabledChanged+=(s,e)=>b.Opacity=b.IsEnabled?1:.4;
                b.Click+=(s,e)=>click();
                return b;
            }
            StackPanel Group()
            {
                var items=new StackPanel {Margin=new Thickness(4,4,4,4)};
                var box=Box(fill,14,items);
                box.BorderThickness=new Thickness(1);
                box.BorderBrush=stroke;
                box.Margin=new Thickness(0,0,0,8);
                content.Children.Add(box);
                return items;
            }
            void Rule(StackPanel group,double indent=32)
            {
                group.Children.Add(new Border{Height=1,Background=mute,Opacity=.52,Margin=new Thickness(indent,0,9,0)});
            }
            DockPanel Line(string symbol,string label,UIElement right,Brush accent=null)
            {
                var view=new DockPanel {LastChildFill=true,Margin=new Thickness(9,0,9,0),Height=LineHeight};
                var glyph=Symbol(symbol,accent??dim,17);glyph.Margin=new Thickness(0,0,9,0);
                DockTo(view,glyph);
                if(right!=null)DockTo(view,right,Dock.Right);
                var text=Text(label,13,accent);text.Margin=new Thickness(0,0,6,0);
                view.Children.Add(text);return view;
            }
            Press Toggle(string id,string symbol,string title,Func<bool> read,Action<bool> apply)
            {
                var knob=new Ellipse {Width=15,Height=15,Fill=Brushes.White,
                    HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,
                    Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=3,ShadowDepth=1,Opacity=.18,Direction=270}};
                var shift=new TranslateTransform(read()?15:0,0);knob.RenderTransform=shift;
                var toggle=Box(read()?blue:mute,10,knob);
                toggle.Height=19;toggle.Width=34;toggle.Padding=new Thickness(2,0,2,0);
                var b=ActionButton(Line(symbol,title,toggle),title,()=>{
                    apply(!read());
                    toggle.Background=read()?blue:mute;
                    shift.BeginAnimation(TranslateTransform.XProperty,
                        new DoubleAnimation(read()?15:0, TimeSpan.FromMilliseconds(125)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
                    Change();
                },id);
                b.Click+=(s,e)=>AutomationProperties.SetItemStatus(b,read()?"1":"0");
                AutomationProperties.SetItemStatus(b,read()?"1":"0");
                return b;
            }
            Border Stepper(string id,TextBlock number,double numberWidth,Action less,Action more,Action reset,
                string lessTip=null,string moreTip=null)
            {
                var row=Row();number.Width=numberWidth;number.TextAlignment=TextAlignment.Center;
                row.Children.Add(ActionButton(Symbol("M5 12 H19",fg,15),lessTip??T("减小"),less,id+"-down",25,true));
                row.Children.Add(ActionButton(number,T("恢复默认值"),reset,id+"-reset",25,true));
                row.Children.Add(ActionButton(Symbol("M5 12 H19 M12 5 V19",fg,15),moreTip??T("增大"),more,id+"-up",25,true));
                ((Press)row.Children[0]).Width=26;((Press)row.Children[2]).Width=26;
                var box=Box(Ink(Dark?"#17FFFFFF":"#0F10244A"),8,row);
                box.VerticalAlignment=VerticalAlignment.Center;
                return box;
            }
            DockPanel Adjuster(StackPanel group,string label,string id,double low,double high,double step,
                          double current,double normal,Action<double> change)
            {
                var row=new DockPanel{Height=35,Margin=new Thickness(10,0,7,0)};
                var text=Text(T(label));text.Width=69;
                DockTo(row,text);
                var slider=new Fader(low,high,step,current,mute,blue){Tag=id};
                AutomationProperties.SetName(slider,T(label));
                var value=Text(current.ToString("0.#"),12.5,fg,true);
                var control=Stepper(id,value,32,()=>slider.Value-=step,()=>slider.Value+=step,()=>slider.Value=normal);
                DockTo(row,control,Dock.Right);
                slider.Margin=new Thickness(2,0,11,0);
                slider.ValueChanged+=(s,e)=>{
                    value.Text=e.NewValue.ToString("0.#");
                    change(e.NewValue);
                    Change();
                };
                row.Children.Add(slider);
                group.Children.Add(row);
                return row;
            }
        }
    }
}
