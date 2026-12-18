using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using static AirLyrics.Caption;

namespace AirLyrics
{
    internal sealed partial class Overlay
    {
        string previewFont;
        void PreviewFont(string value)
        {
            if(value==previewFont)return;
            previewFont=value;
            Draw();
        }

        internal sealed partial class GlassMenu
        {
            sealed class FontOption
            {
                public string Name,Label;
                public FontFamily Family;
            }
            static readonly string[] Favorites={
                "Microsoft YaHei UI","Microsoft YaHei","DengXian","SimSun","KaiTi","FangSong","SimHei",
                "Source Han Sans CN","Source Han Serif CN","Noto Sans CJK SC","STKaiti","STSong","Segoe UI","Georgia"
            };
            static string LocalName(FontFamily f,string code)
            {
                if(f.FamilyNames.TryGetValue(XmlLanguage.GetLanguage(code),out var label))return label;
                return f.Source;
            }
            void FontRow(StackPanel group)
            {
                var current=Fonts.SystemFontFamilies.FirstOrDefault(f=>string.Equals(f.Source,p.FontName,
                    StringComparison.OrdinalIgnoreCase));
                var label=current==null?T("默认字体"):LocalName(current,p.Locale);
                var name=Text(label,12,dim);
                name.MaxWidth=178;
                var holder=Row();
                holder.Children.Add(name);
                var arrow=Symbol("M9 5 L16 12 L9 19",dim,14);
                arrow.Margin=new Thickness(6,0,0,0);
                holder.Children.Add(arrow);
                group.Children.Add(ActionButton(Line("M4 6 V4 H20 V6 M12 4 V20 M8 20 H16",T("字体"),holder),
                    T("字体")+"  ·  "+label,ShowFonts,"font"));
            }

            // Keep the native track, thumb dragging, keyboard scrolling and page clicks.
            static readonly ControlTemplate SlimBar=(ControlTemplate)XamlReader.Parse(@"
                <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                                 TargetType='ScrollBar'>
                  <Track Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True'>
                    <Track.DecreaseRepeatButton>
                      <RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0'/>
                    </Track.DecreaseRepeatButton>
                    <Track.Thumb>
                      <Thumb Background='{TemplateBinding Foreground}'>
                        <Thumb.Template>
                          <ControlTemplate TargetType='Thumb'>
                            <Border Background='{TemplateBinding Background}' Margin='2,1' CornerRadius='3' Opacity='.42'/>
                          </ControlTemplate>
                        </Thumb.Template>
                      </Thumb>
                    </Track.Thumb>
                    <Track.IncreaseRepeatButton>
                      <RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0'/>
                    </Track.IncreaseRepeatButton>
                  </Track>
                </ControlTemplate>");
            void ShowFonts()
            {
                sheet.Children.Clear();
                var options=Fonts.SystemFontFamilies.Where(f=>!string.IsNullOrWhiteSpace(f.Source))
                    .Select(f=>new FontOption { Name=f.Source,Label=LocalName(f,p.Locale),Family=f })
                    .OrderBy(f=>{
                        if(f.Name==p.FontName)return -1;
                        int index=Array.IndexOf(Favorites,f.Name);
                        return index>=0?index:int.MaxValue;
                    })
                    .ThenBy(f=>f.Label,StringComparer.CurrentCultureIgnoreCase).ToList();
                var normal=new FontOption {Name="",Label=T("默认字体"),
                    Family=new FontFamily("Segoe UI, Microsoft YaHei UI, Microsoft YaHei")};
                options.Insert(0,normal);

                var panel=new DockPanel { Margin=new Thickness(8) };
                var head=new DockPanel { Height=33, Margin=new Thickness(9,0,1,4) };
                var close=ActionButton(Symbol("M6 6 L18 18 M6 18 L18 6",dim,16),"Esc",
                    ()=>sheet.Visibility=Visibility.Collapsed,"font-close",27);
                close.Width=28;
                DockTo(head,close,Dock.Right);
                head.Children.Add(Text(T("字体"),15,fg,true));
                DockTo(panel,head,Dock.Top);
                var search=new TextBox { Tag="font-search",FontSize=13,Foreground=fg,Background=Clear,
                    BorderThickness=new Thickness(0),VerticalContentAlignment=VerticalAlignment.Center,
                    Padding=new Thickness(0),CaretBrush=fg,SelectionBrush=blue,MaxLength=120 };
                AutomationProperties.SetName(search,T("搜索本机字体"));
                var placeholder=Text(T("搜索本机字体"),12.5,dim);
                placeholder.Margin=new Thickness(2,0,0,0);placeholder.IsHitTestVisible=false;
                var field=new Grid();
                field.Children.Add(placeholder);field.Children.Add(search);
                var searchBar=new DockPanel { Margin=new Thickness(9,0,8,0) };
                var lens=Symbol("M16.5 16.5 L21 21 M18 10.5 A7.5 7.5 0 1 1 3 10.5 A7.5 7.5 0 1 1 18 10.5",dim,16);
                lens.Margin=new Thickness(0,0,5,0);
                DockTo(searchBar,lens);
                searchBar.Children.Add(field);
                var well=Box(Ink(Dark?"#18FFFFFF":"#1010244A"),9,searchBar);
                well.Height=32;well.Margin=new Thickness(3,0,3,6);
                DockTo(panel,well,Dock.Top);
                var rows=new StackPanel();
                var list=new ScrollViewer { Content=rows, Height=306,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false };
                var bar=new Style(typeof(ScrollBar));
                bar.Setters.Add(new Setter(TemplateProperty,SlimBar));
                bar.Setters.Add(new Setter(ForegroundProperty,dim));
                bar.Setters.Add(new Setter(WidthProperty,9d));
                list.Resources.Add(typeof(ScrollBar),bar);
                panel.Children.Add(list);
                var pop=Box(Ink(Dark?"#FF33353E":"#FFF8FAFE"),16,panel);
                pop.BorderBrush=stroke;pop.BorderThickness=new Thickness(1);
                pop.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=20,ShadowDepth=5,Opacity=.24};
                pop.Margin=new Thickness(17);pop.VerticalAlignment=VerticalAlignment.Center;
                sheet.Children.Add(pop);
                var matches=new List<FontOption>();
                int next=0;
                void Choose(FontOption item) {
                    p.FontName=item.Name;
                    host.PreviewFont(null);
                    sheet.Visibility=Visibility.Collapsed;
                    Compose();Change();
                }
                void More() {
                    // Materialize previews in small batches, even on machines with thousands of fonts.
                    int end=Math.Min(next+20,matches.Count);
                    while(next<end) {
                        int index=next++;
                        var item=matches[index];
                        var row=new DockPanel {Margin=new Thickness(7,0,8,0)};
                        var mark=Symbol(Check,blue,16);
                        if(item.Name!=p.FontName)mark.Visibility=Visibility.Hidden;
                        mark.Margin=new Thickness(0,0,6,0);DockTo(row,mark);
                        var sample=Text("春风 Aa",15,fg,true);
                        sample.FontFamily=item.Family;sample.MaxWidth=81;
                        sample.Margin=new Thickness(5,0,0,0);
                        sample.Language=XmlLanguage.GetLanguage(p.Locale);
                        DockTo(row,sample,Dock.Right);
                        row.Children.Add(Text(item.Label,12.5,item.Name==p.FontName?blue:fg));
                        var b=ActionButton(row,item.Label,()=>Choose(item),
                            item.Name==""?"font-default":"font-"+index,34);
                        b.MouseEnter+=(s,e)=>host.PreviewFont(item.Name);
                        b.MouseLeave+=(s,e)=>host.PreviewFont(null);
                        rows.Children.Add(b);
                    }
                }
                void Filter() {
                    host.PreviewFont(null);
                    string query=search.Text.Trim();
                    placeholder.Visibility=search.Text.Length==0?Visibility.Visible:Visibility.Hidden;
                    bool Includes(string s)=>s.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
                    matches=options.Where(o=>Includes(o.Name) || Includes(o.Label) ||
                        (o.Name!="" && o.Family.FamilyNames.Values.Any(Includes))).ToList();
                    next=0;rows.Children.Clear();
                    list.ScrollToTop();More();
                    if(matches.Count==0) {
                        var none=Text(T("未找到匹配的字体"),13,dim);
                        none.Margin=new Thickness(11);rows.Children.Add(none);
                    }
                }
                list.ScrollChanged+=(s,e)=>{if(list.ScrollableHeight-list.VerticalOffset<65)More();};
                search.TextChanged+=(s,e)=>Filter();
                search.KeyDown+=(s,e)=>{
                    if(e.Key==Key.Enter && matches.Count>0) {Choose(matches[0]);e.Handled=true;}
                    if(e.Key==Key.Down && matches.Count>0) {rows.Children[0].Focus();e.Handled=true;}
                };
                Filter();
                sheet.Visibility=Visibility.Visible;
                search.Focus();
            }
        }
    }
}
