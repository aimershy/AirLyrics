using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Forms=System.Windows.Forms;

namespace AirLyrics
{
    internal sealed partial class Overlay
    {
        static readonly Brush Hover=Caption.Ink("#35FFFFFF"), Pink=Caption.Ink("#FFFF7895");
        static readonly FontFamily Icons=new FontFamily("Segoe MDL2 Assets");
        int? previewTheme;
        readonly System.Collections.Generic.List<Border> buttons=new System.Collections.Generic.List<Border>();
        string T(string key)=>AirLyrics.Language.Text(key,prefs.Locale);
        string AppTitle=>T("轻词")+" · Apple Music "+T("桌面歌词");
        void SwitchLanguage(string code)
        {
            prefs.Locale=code;
            foreach(var button in buttons)button.ToolTip=T((string)button.Tag);
            noticeUntil=DateTime.MinValue;
            Save();Draw();
        }
        void PreviewColor(int? value)
        {
            if(previewTheme==value)return;
            previewTheme=value; Draw();
        }
        Border Button(string glyph,string tip,Action onClick,bool symbol=true)
        {
            var button=new Border{Width=32,Height=30,CornerRadius=new CornerRadius(10),ToolTip=T(tip),Tag=tip,
                Background=Brushes.Transparent,Cursor=Cursors.Hand,
                Child=new TextBlock { Text=glyph,FontFamily=symbol?Icons:new FontFamily("Segoe UI"),
                    FontSize=symbol?14:15,FontWeight=symbol?FontWeights.Normal:FontWeights.SemiBold,
                    Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,
                    VerticalAlignment=VerticalAlignment.Center }
            };
            ToolTipService.SetInitialShowDelay(button,280);
            button.MouseEnter+=(s,e)=>button.Background=Hover;
            button.MouseLeave+=(s,e)=>button.Background=Brushes.Transparent;
            button.MouseLeftButtonDown+=(s,e)=>e.Handled=true;
            button.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;onClick();};
            buttons.Add(button);
            return button;
        }
        void BuildBar()
        {
            toolbar.Height=40; toolbar.CornerRadius=new CornerRadius(20);
            toolbar.Background=Caption.Ink("#F323222B");toolbar.BorderBrush=Caption.Ink("#43FFFFFF");
            toolbar.BorderThickness=new Thickness(1);toolbar.Padding=new Thickness(14,0,6,0);
            toolbar.HorizontalAlignment=HorizontalAlignment.Center;
            toolbar.VerticalAlignment=VerticalAlignment.Center;
            toolbar.Visibility=Visibility.Hidden;
            toolbar.Cursor=Cursors.SizeAll;
            var dock=new DockPanel();
            var wave=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,
                Margin=new Thickness(1,0,10,0)};
            foreach(double h in new double[]{6,13,19,11,6})wave.Children.Add(new Border {
                Width=2.5,Height=h,CornerRadius=new CornerRadius(1.25),Background=Pink,Margin=new Thickness(.9,0,.9,0)});
            DockPanel.SetDock(wave,Dock.Left);dock.Children.Add(wave);
            var controls=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            controls.Children.Add(Button("A−","缩小字号",()=>ResizeText(-2),false));
            controls.Children.Add(Button("A+","放大字号",()=>ResizeText(2),false));
            controls.Children.Add(new Border { Width=1,Height=14,Background=Hover,Margin=new Thickness(5,0,5,0)});
            controls.Children.Add(Button("\uE72B","歌词延后 0.25 秒",()=>Offset(-.25)));
            controls.Children.Add(Button("\uE72A","歌词提前 0.25 秒",()=>Offset(.25)));
            controls.Children.Add(Button("\uE72E","锁定并穿透，单击托盘图标解锁",()=>SetLocked(true)));
            controls.Children.Add(Button("\uE712","歌词设置",OpenMenu));
            controls.Children.Add(Button("\uE921","隐藏到系统托盘",Hide));
            controls.Children.Add(Button("\uE8BB","退出轻词",Close));
            DockPanel.SetDock(controls,Dock.Right); dock.Children.Add(controls);
            info.FontSize=13;info.Foreground=Brushes.White;info.FontWeight=FontWeights.Medium;
            info.VerticalAlignment=VerticalAlignment.Center;info.TextTrimming=TextTrimming.CharacterEllipsis;
            info.Margin=new Thickness(0,0,7,0);dock.Children.Add(info);
            toolbar.Child=dock;grid.Children.Add(toolbar);
        }

        void OpenMenu()
        {
            if(preview)return;
            leave.Stop();menu.Show(Forms.Cursor.Position);
        }
        void Import()
        {
            string songKey=key;
            if(track==null)return;
            var dialog = new Microsoft.Win32.OpenFileDialog { Title=string.Format(T("为《{0}》选择同步歌词"),track.Title),
                Filter=T("同步歌词")+" (*.lrc, *.ttml)|*.lrc;*.ttml",Multiselect=false,CheckFileExists=true };
            if(dialog.ShowDialog(this)!=true)return;
            if(Sources.LoadFile(dialog.FileName)==null) {
                MessageBox.Show(this,T("文件中没有读到有效的时间戳。请选择 LRC 或 TTML 同步歌词。"),T("轻词"),
                    MessageBoxButton.OK,MessageBoxImage.Information); return;
            }
            prefs.LocalFiles[songKey]=dialog.FileName;Save();
            if(key==songKey)Fetch(true);
        }
        void BuildMenu()
        {
            while(menu.Items.Count>0) menu.Items[0].Dispose();
            Forms.ToolStripMenuItem Add(string label,Action click,bool check=false,bool enabled=true) {
                var item=new Forms.ToolStripMenuItem(T(label).Replace("&","&&")) { Checked=check,Enabled=enabled };
                if(click!=null)item.Click+=(s,e)=>click();
                menu.Items.Add(item);return item;
            }
            void Split()=>menu.Items.Add(new Forms.ToolStripSeparator());
            Add(track==null?T("轻词")+"  ·  Apple Music":(result?.Label(prefs.Highlight,prefs.Locale)??T("正在匹配歌词…")),null,false,false);
            Split();
            Add(IsVisible?"隐藏桌面歌词":"显示桌面歌词",()=>{ if(IsVisible)Hide();else Restore(); });
            Add(locked?"解锁并显示歌词":"锁定并允许鼠标穿透",()=>{if(locked)Restore();else SetLocked(true);},locked);
            Add("回到屏幕底部",()=>{
                prefs.Left=null;prefs.Top=null;Save();SizeOverlay(false);Restore();
            });
            Split();
            Add("显示第二行",()=>{prefs.Second=!prefs.Second;SizeOverlay(true);SavePosition();Draw();},prefs.Second);
            Add("第二行优先显示中文翻译",()=>{prefs.Translation=!prefs.Translation;Save();Draw();},prefs.Translation,prefs.Second);
            Add("逐字高亮",()=>{prefs.Highlight=!prefs.Highlight;Save();Draw();
                if(prefs.Highlight && prefs.OnlineEnabled && result?.Song!=null && !result.WordSync)Fetch(false);},prefs.Highlight);
            Add("半透明底色",()=>{prefs.Panel=!prefs.Panel;Save();Draw();},prefs.Panel);
            var theme=Add(T("歌词颜色")+"  ·  "+Palette.Name(prefs.Theme,prefs.Locale),null);
            var colors=(Forms.ToolStripDropDownMenu)theme.DropDown;
            colors.ShowCheckMargin=true;
            colors.ShowImageMargin=true;
            colors.Closed+=(s,e)=>PreviewColor(null);
            for(int i=0;i<Palette.Count;i++){
                int ix=i;
                var swatch=Palette.Swatch(i);
                var choice=new Forms.ToolStripMenuItem(Palette.Name(i,prefs.Locale),swatch){Checked=prefs.Theme==i};
                choice.Disposed+=(s,e)=>swatch.Dispose();
                choice.MouseEnter+=(s,e)=>PreviewColor(ix);
                choice.MouseLeave+=(s,e)=>PreviewColor(null);
                choice.Click+=(s,e)=>{prefs.Theme=ix;previewTheme=null;Save();Draw();};
                theme.DropDownItems.Add(choice);
            }
            var language=Add("界面语言 / Language",null);
            for(int i=0;i<AirLyrics.Language.Codes.Length;i++) {
                string code=AirLyrics.Language.Codes[i];
                var choice=new Forms.ToolStripMenuItem(AirLyrics.Language.Names[i]){Checked=code==prefs.Locale};
                choice.Click+=(s,e)=>SwitchLanguage(code);
                language.DropDownItems.Add(choice);
            }
            var font=Add(T("字号")+"  ·  "+prefs.Size,null);
            foreach(int size in new[]{20,24,28,30,32,34,36,40,44,48,54,60}) {
                var f=new Forms.ToolStripMenuItem(size.ToString()){Checked=prefs.Size==size};
                f.Click+=(s,e)=>ResizeText(size-prefs.Size);font.DropDownItems.Add(f);
            }
            Split();
            var delay=Add(OffsetLabel(),null,false,track!=null);
            delay.DropDownItems.Add(T("提前 0.25 秒"),null,(s,e)=>Offset(.25));
            delay.DropDownItems.Add(T("延后 0.25 秒"),null,(s,e)=>Offset(-.25));
            delay.DropDownItems.Add(T("恢复标准时间"),null,(s,e)=>Offset(double.NaN));
            Add("为本曲导入歌词…",Import,false,track!=null);
            if(prefs.LocalFiles.ContainsKey(key))Add("取消本曲的文件关联",()=>{prefs.LocalFiles.Remove(key);Save();Fetch(true);});
            Add("重新匹配歌词",()=>Fetch(true),false,track!=null);
            Add("允许联网补歌词",()=>{
                prefs.OnlineEnabled=!prefs.OnlineEnabled;Save();Fetch(true);
                Flash(T(prefs.OnlineEnabled?"允许联网查询歌名和歌手":"已切换到本机歌词"));
            },prefs.OnlineEnabled).ToolTipText=T("仅使用歌名和歌手向 Apple、网易云音乐或 AMLL 查询");
            Split();
            Add("退出轻词",Close);
        }
    }
}
