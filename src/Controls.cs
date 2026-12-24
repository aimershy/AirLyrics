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
            controls.Children.Add(Button("\uE72B","所有歌曲延后 0.25 秒",()=>Offset(-.25)));
            controls.Children.Add(Button("\uE72A","所有歌曲提前 0.25 秒",()=>Offset(.25)));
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
            if(menu?.IsVisible==true) {menu.Close();return;}
            leave.Stop();
            var panel=new GlassMenu(this);
            menu=panel;
            panel.Closed+=(s,e)=>{
                if(menu==panel)menu=null;
                PreviewColor(null);
                EnsureLayer();
                if(!closing && !IsMouseOver)leave.Start();
            };
            panel.OpenAt(Forms.Cursor.Position);
            panel.RefreshReport(reportPending);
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
    }
}
