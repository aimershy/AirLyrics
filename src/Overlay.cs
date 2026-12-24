using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

namespace AirLyrics
{
    internal sealed partial class Overlay : Window
    {
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetStyle(IntPtr hwnd,int index);
        [DllImport("user32.dll",EntryPoint="SetWindowLongW")] static extern int SetStyle(IntPtr hwnd,int index,int style);
        const int EXSTYLE=-20, Transparent=0x20, ToolWindow=0x80;
        readonly Sources sources;
        readonly Playback player=new Playback();
        CancellationTokenSource wordRequest;
        Sources.NativeLookup nativeLookup;
        System.IO.FileSystemWatcher watcher;
        int cacheChanged,preloadPending,cachedSongs=-1,cachedLines=-1,displayedRevision=-1,scannedLinks=-1;
        bool preloading;
        DateTime scanAfter,watchAfter;
        CancellationTokenSource preloadRequest;
        DateTime nextEventCheck;
        Task cacheChange=Task.CompletedTask;
        readonly PlayClock clock=new PlayClock();
        readonly DispatcherTimer poll=new DispatcherTimer(), tick=new DispatcherTimer(), leave=new DispatcherTimer();
        readonly Preferences prefs;
        readonly Caption caption=new Caption { Cursor=Cursors.SizeAll };
        readonly TextBlock info=new TextBlock();
        readonly Border toolbar=new Border();
        static readonly Brush Bridge=Caption.Ink("#01000000");
        readonly Grid grid=new Grid();
        GlassMenu menu;
        readonly bool preview, ephemeral;
        Forms.NotifyIcon tray;
        Drawing.Icon icon;
        IntPtr hwnd;
        bool locked,dragging,reading,closing,checking,loading,retryBypass;
        int misses;
        DateTime nextCheck=DateTime.MaxValue, idleSince=DateTime.UtcNow;
        DateTime noticeUntil=DateTime.MinValue, timingUntil=DateTime.MinValue;
        string notice="",key="",previousAppleId;
        CancellationTokenSource lookup;
        Track track;
        MatchResult result;
        double adjustment;
        readonly LyricTransition transition=new LyricTransition();
        Lyrics lastReference;
        int referenceChecks;
        internal Overlay(bool testing=false,bool automatic=false,PlayerLifetime lifetime=null)
        {
            preview=testing; ephemeral=testing || lifetime!=null;
            prefs=ephemeral?new Preferences():Preferences.Load();
            sources=new Sources(!ephemeral && prefs.CacheAppleWords);
            if(!ephemeral && !prefs.CacheAppleWords)
                cacheChange=Task.Run(()=>sources.SetWordCache(false));
            clock.Automatic=prefs.AutoSync;
            Title=AppTitle;
            WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize; AllowsTransparency=true;
            Background=null; ShowInTaskbar=false; ShowActivated=false; Topmost=true;
            WindowStartupLocation=WindowStartupLocation.Manual;
            FontFamily=new FontFamily("Microsoft YaHei UI");
            Content=grid;
            grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(46)});
            grid.RowDefinitions.Add(new RowDefinition());
            grid.Children.Add(caption); Grid.SetRow(caption,1);
            BuildBar(); SizeOverlay(false);
            if(preview)return;
            lifetime=lifetime??new PlayerLifetime();
            var life=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(850)};
            life.Tick+=(s,e)=>{if(!closing && lifetime.ShouldExit())Close();};
            SourceInitialized+=(s,e)=>{
                hwnd=new WindowInteropHelper(this).Handle;
                SetStyle(hwnd,EXSTYLE,GetStyle(hwnd,EXSTYLE)|ToolWindow);
                icon=Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath);
                tray=new Forms.NotifyIcon { Icon=icon, Visible=true,Text=T("轻词")+" · "+T("单击显示并解锁，右键设置") };
                tray.MouseClick+=(o,m)=>{ if(m.Button==Forms.MouseButtons.Left)Restore();else if(m.Button==Forms.MouseButtons.Right)Dispatcher.BeginInvoke(new Action(OpenMenu)); };
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=DisplayChanged;
            };
            MouseEnter+=(s,e)=> { if(!locked) ShowTools(true); };
            MouseLeave+=(s,e)=>leave.Start();
            MouseLeftButtonDown+=(s,e)=>{
                if(locked || e.LeftButton!=MouseButtonState.Pressed)return;
                if(e.ClickCount==2){SetLocked(true);return;}
                dragging=true;
                try { DragMove(); } catch(InvalidOperationException) {}
                finally { dragging=false; SavePosition(); if(!IsMouseOver) leave.Start(); }
            };
            MouseRightButtonUp+=(s,e)=>{if(!locked)OpenMenu();};
            MouseWheel+=(s,e)=>{ if(!locked) ResizeText(e.Delta>0?2:-2); };
            leave.Interval=TimeSpan.FromMilliseconds(420);
            leave.Tick+=(s,e)=>{leave.Stop();if(!dragging&&!IsMouseOver&&menu?.IsVisible!=true)ShowTools(false);};
            tick.Interval=TimeSpan.FromMilliseconds(33); tick.Tick+=(s,e)=>Draw();
            poll.Interval=TimeSpan.FromMilliseconds(420); poll.Tick+=(s,e)=>{EnsureLayer();Poll();CheckPreload();};
            Loaded+=(s,e)=>{
                if(automatic && prefs.LockOnStart)SetLocked(true,false);
                else EnsureLayer(true);
                if(!ephemeral) {
                    ReadBatchReport();
                    StartWatcher();
                    if(prefs.CacheAppleWords)PreloadAppleWords();
                }
                Draw();Poll();tick.Start();poll.Start();life.Start();
            };
            Closed+=(s,e)=>{
                closing=true;StopBatch();preloadRequest?.Cancel();watcher?.Dispose();life.Stop();tick.Stop();poll.Stop();leave.Stop();lookup?.Cancel();lookup?.Dispose();player.Dispose();
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=DisplayChanged;
                if(tray!=null){tray.Visible=false;tray.Dispose();}
                menu?.Close();icon?.Dispose();
                // Closing Apple Music can end the run. Let its last local write finish.
                if(!reportWrite.IsCompleted)reportWrite.Wait(1500);
            };
        }
        void DisplayChanged(object s,EventArgs e) => Dispatcher.BeginInvoke(new Action(()=>{SizeOverlay(true);EnsureLayer(true);}));
        void SizeOverlay(bool preserve)
        {
            var area=SystemParameters.WorkArea;
            double before=Top+Height;
            Width=Math.Min(1060,Math.Max(320,area.Width-20));
            Height=46+Caption.RequiredHeight(prefs);
            bool usePrior=preserve&& !double.IsNaN(before);
            double l=usePrior ? Left : prefs.Left??(area.Left+(area.Width-Width)/2);
            double t=usePrior ? before-Height : prefs.Top??(area.Bottom-Height-44);
            double scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
            bool visible=Forms.Screen.AllScreens.Any(screen=> {
                var r=screen.WorkingArea;
                double cx=(l+Width/2)*scale;
                return cx>=r.Left+Math.Min(180,r.Width/3)&&cx<=r.Right-Math.Min(180,r.Width/3)
                    && (t+22)*scale>=r.Top && (t+Height-9)*scale<=r.Bottom;
            });
            if(!visible) {l=area.Left+(area.Width-Width)/2;t=area.Bottom-Height-44;}
            Left=l;Top=t;
            toolbar.Width=Math.Min(530,Width-12);
        }
        void SavePosition(){ prefs.Left=Left;prefs.Top=Top;Save(); }
        void Save(){ if(!ephemeral && !prefs.Save()) Flash(T("设置未能保存")); }
        void ResizeText(int amount) {
            prefs.Size=Math.Min(60,Math.Max(18,prefs.Size+amount));
            SizeOverlay(true);SavePosition();Flash(T("字号")+"  "+prefs.Size);
        }
        async void SetCacheAppleWords(bool enabled)
        {
            prefs.CacheAppleWords=enabled;
            if(!enabled) {
                StopBatch();
                SetBatchReport(Array.Empty<BatchMiss>());
            }
            if(ephemeral)return;
            lookup?.Cancel();
            preloadRequest?.Cancel();
            preloadRequest=null;
            cachedSongs=cachedLines=-1;
            preloading=false;
            menu?.RefreshAppleCache();
            // Serialize rapid off/on toggles so clearing always precedes re-enabling.
            var change=cacheChange=cacheChange.ContinueWith(_=>sources.SetWordCache(enabled),TaskScheduler.Default);
            await change;
            if(closing || cacheChange!=change)return;
            if(enabled)PreloadAppleWords();
            if(track!=null)Fetch(false);
        }
        void SetHighlight(bool enabled)
        {
            prefs.Highlight=enabled;
            if(enabled)SupplementWords(false);
            else wordRequest?.Cancel();
        }
        // Run independently of painting and the local Apple cache poll. Only
        // a new transcript (or an explicit setting change) schedules a lookup.
        async void SupplementWords(bool refresh)
        {
            var current=result;
            if(ephemeral || closing || lookup==null || track==null || !prefs.OnlineEnabled ||
                !prefs.Highlight || !Sources.NeedsWords(current))return;
            var t=track;
            bool auto=prefs.AutoSync;
            wordRequest?.Cancel();
            using var request=CancellationTokenSource.CreateLinkedTokenSource(lookup.Token);
            wordRequest=request;
            try {
                var ct=request.Token;
                var better=await Task.Run(()=>sources.AddWords(t,current,refresh,ct,auto),ct);
                if(ct.IsCancellationRequested || closing || current!=result || !t.SameRecording(track) ||
                    !prefs.OnlineEnabled || !prefs.Highlight || auto!=prefs.AutoSync || better==current)return;
                result=better;
                if(current.Source=="Apple Music")lastReference=current.Song;
                ScheduleCheck();
                Draw();
            }
            catch { /* A provider failure must leave the active lines intact. */ }
            finally {if(wordRequest==request)wordRequest=null;}
        }
        void SetAutoSync(bool enabled)
        {
            prefs.AutoSync=enabled;
            clock.Automatic=enabled;
            if(wordRequest!=null)SupplementWords(false);
            referenceChecks=0;
            if(!loading && track!=null)ScheduleCheck();
        }
        void ScheduleCheck()
        {
            // A non-Apple result, even with word timing or manual clock settings,
            // must not stop the search for late native data.
            int delay=referenceChecks==0 ? 1 : referenceChecks<3 ? 4 : referenceChecks<5 ? 15 : 60;
            if(QueueActive)delay=Math.Min(delay,3);
            nextCheck=Sources.Complete(result) ? DateTime.MaxValue : DateTime.UtcNow.AddSeconds(delay);
        }
        double TotalAdvance=>Math.Round(prefs.GlobalAdvance+adjustment,2);
        void LoadAdjustment(Track t) {
            key=Preferences.Hash(t.Key);
            prefs.Adjustments.TryGetValue(key,out adjustment);
        }
        void Offset(double delta,bool perTrack=false) {
            if(perTrack && track==null)return;
            double value=perTrack ? adjustment : prefs.GlobalAdvance;
            value=double.IsNaN(delta)?0:Math.Max(-20,Math.Min(20,Math.Round(value+delta,2)));
            if(perTrack) {
                adjustment=value;
                if(value==0)prefs.Adjustments.Remove(key);
                else prefs.Adjustments[key]=value;
            } else prefs.GlobalAdvance=value;
            Save();
            // Keep the current line and translation visible while fine-tuning.
            timingUntil=DateTime.UtcNow.AddSeconds(1.8);
            Draw();
        }
        string TimeLabel(double advance)=>advance==0 ? T("标准") :
            string.Format(T(advance>0?"提前 {0} 秒":"延后 {0} 秒"),Math.Abs(advance).ToString("0.00"));
        void Flash(string text){notice=text;noticeUntil=DateTime.UtcNow.AddSeconds(1.8);Draw();}
        void ShowTools(bool visible)
        {
            leave.Stop();
            toolbar.Visibility=visible?Visibility.Visible:Visibility.Hidden;
            // Only capture the bridge while the pointer is travelling between text and toolbar.
            grid.Background=visible?Bridge:null;
            Draw();
        }
        void SetLocked(bool value,bool userAction=true)
        {
            locked=value;
            if(locked)ShowTools(false);
            int s=GetStyle(hwnd,EXSTYLE);
            SetStyle(hwnd,EXSTYLE,locked?(s|Transparent):(s&~Transparent));
            EnsureLayer(true);
            if(userAction && prefs.LockOnStart!=value) {prefs.LockOnStart=value; Save();}
            if(locked && userAction) Flash(T("已锁定  ·  单击托盘图标或重开快捷方式解锁"));
        }
        public void Restore()
        {
            if(closing)return;
            if(!IsVisible)Show();
            idleSince=DateTime.UtcNow;SetLocked(false);Topmost=true; SizeOverlay(true);
            ShowTools(true);leave.Start();
            Poll();
        }

        async void Poll()
        {
            if(reading||closing||(!IsVisible && !QueueActive && menu?.IsVisible!=true))return;
            reading=true;
            try {
                Track t = null;
                try { t=await Task.Run(player.Read); } catch {}
                if(closing)return;
                if(t==null) {
                    if(QueueActive)await BatchPoll(null);
                    if(++misses>=3 && track!=null) {
                        idleSince=DateTime.UtcNow;lookup?.Cancel();track=null;key="";result=null;adjustment=0;
                        clock.Reset();transition.Reset();lastReference=null;
                        nextCheck=DateTime.MaxValue;Draw();
                    }
                    menu?.RefreshBatch();
                    return;
                }
                misses=0;
                bool changed=!t.SameRecording(track);
                // Metadata sometimes advances before the timeline. Don't assign
                // the previous song's final packet to the incoming recording.
                if(changed && track!=null && t.Playing && t.Position>1 && t.Position==track.Position &&
                    t.Updated==track.Updated && (DateTimeOffset.UtcNow-t.Updated).TotalSeconds<1.6)return;
                if(!changed && track.Playing && t.Playing && t.Updated<track.Updated)return;
                if(!changed && t.Duration<=0) {
                    if(QueueActive) {await BatchPoll(null);return;}
                    t.Duration=track.Duration;
                }
                if(QueueActive && !changed && Sources.CacheKey(t)!=Sources.CacheKey(track))changed=true;
                if(clock.Sync(t))transition.Reset();
                if(changed) {
                    // A skip can leave a just-written file from the previous recording.
                    previousAppleId=track!=null && track.Key!=t.Key
                        ? (result?.Source=="Apple Music" ? result.Song?.Id : lastReference?.Id)??previousAppleId : null;
                }
                track=t;
                if(changed) {
                    timingUntil=DateTime.MinValue;
                    LoadAdjustment(t);
                    // Intermediate songs can briefly play while stepping to
                    // a retry target. Never launch a lyric search for them.
                    if(batch?.Bypass(t)==true) {
                        retryBypass=true;
                        lookup?.Cancel();
                        result=null;loading=false;lastReference=null;
                        nextCheck=DateTime.MaxValue;
                    }
                    else Fetch(QueueActive && batch.Retry);
                }
                if(QueueActive)await BatchPoll(t);
                else menu?.RefreshBatch();
                if(closing || changed || retryBypass)return;
                if(!loading && !checking && !Sources.Complete(result)) {
                    var now=DateTime.UtcNow;
                    if(now>=nextCheck || (now>=nextEventCheck && Volatile.Read(ref cacheChanged)!=0)) {
                        Interlocked.Exchange(ref cacheChanged,0);
                        nextEventCheck=now.AddSeconds(1);
                        Recheck();
                    }
                }
            }
            finally { reading=false; }
        }
        async void Fetch(bool refresh)
        {
            retryBypass=false;
            batch?.Invalidate();
            lookup?.Cancel();lookup?.Dispose();lookup=new CancellationTokenSource();
            var token=lookup.Token;
            var t=track;
            if(t==null)return;
            result=null;loading=true;nextCheck=DateTime.MaxValue;
            transition.Reset();lastReference=null;referenceChecks=0;
            bool network=prefs.OnlineEnabled;
            var request=nativeLookup=new Sources.NativeLookup(network,previousAppleId);
            prefs.LocalFiles.TryGetValue(key,out var local);
            Draw();
            try {
                // Debounce track skips before sending any request.
                await Task.Delay(320,token);
                // A provisional zero duration can be filled in by the next poll.
                // Use the final metadata once instead of doing two lookups.
                for(int i=0;i<8 && track?.Duration<=0;i++)await Task.Delay(150,token);
                token.ThrowIfCancellationRequested();
                if(track==null || closing)return;
                t=track;
                var match=await Task.Run(()=>sources.Resolve(t,local,network,refresh,token,request),token);
                if(token.IsCancellationRequested || closing)return;
                result=match;
                Draw();
                SupplementWords(refresh);
            }
            catch(OperationCanceledException) when (token.IsCancellationRequested) {}
            catch { if(!token.IsCancellationRequested) result=new MatchResult(null,"暂时无法读取歌词，右键重试"); }
            finally {
                if(!token.IsCancellationRequested && !closing) {
                    loading=false;
                    ScheduleCheck();
                    Draw();
                }
            }
        }
        async void Recheck()
        {
            if(lookup==null || track==null)return;
            var t=track;var token=lookup.Token;
            nextCheck=DateTime.MaxValue;
            checking=true;
            var current=result;
            var reference=lastReference;
            bool auto=prefs.AutoSync;
            double position=clock.Seconds+TotalAdvance;
            try {
                var request=nativeLookup;
                var update=await Task.Run(async ()=>{
                    var native=await sources.Probe(t,request,current,token);
                    double shift=0,scale=1;
                    var aligned=current;
                    if(native?.Song!=null && (current?.Song==null || native.Song!=reference ||
                        (current.Source=="Apple Music" && !current.VerifiedApple && native.VerifiedApple)))
                        aligned=Sources.PreferApple(current,native,auto,position,out shift,out scale);
                    return (native,aligned,shift,scale);
                },token);
                if(token.IsCancellationRequested || closing || current!=result || auto!=prefs.AutoSync)return;
                if(update.native!=null)lastReference=update.native.Song;
                if(update.aligned!=current) {
                    double media=clock.Seconds;
                    var frame=Frame.Pick(t,current,media+TotalAdvance,prefs.Translation,prefs.Locale);
                    if(frame.Active!=null)
                        transition.Align(media,TotalAdvance,update.shift,update.scale);
                    wordRequest?.Cancel();
                    result=update.aligned;
                    Draw();
                    if(result.Source=="Apple Music")SupplementWords(false);
                }
            } catch(OperationCanceledException) when(token.IsCancellationRequested) {}
              catch { /* Keep the working transcript if a local file is still being written. */ }
            finally {
                checking=false;
                if(!token.IsCancellationRequested && !closing) {
                    referenceChecks++;
                    ScheduleCheck();
                }
            }
        }

        void Draw()
        {
            if(closing || (!IsVisible && !preview))return;
            string currentStatus=track==null?T("等待播放"):(result==null?T("正在匹配"):result.Song==null?T("暂无同步歌词"):result.Label(prefs.Highlight,prefs.Locale));
            if(BatchActive)currentStatus=BatchLabel;
            string label=AppTitle+"  |  "+currentStatus;
            if (Title!=label) {
                Title=label;
                if(tray!=null) {
                    var tooltip=T("轻词")+"  ·  "+currentStatus+"\n"+T("单击显示并解锁，右键设置");
                    if(tooltip.Length>63)tooltip=T("轻词")+"  ·  "+currentStatus;
                    tray.Text=tooltip.Length<=63?tooltip:tooltip.Substring(0,62)+"…";
                }
            }
            menu?.RefreshStatus(currentStatus);
            bool idle=!previewTheme.HasValue && track==null && (DateTime.UtcNow-idleSince).TotalSeconds>10 && !IsMouseOver;
            caption.Visibility=idle?Visibility.Hidden:Visibility.Visible;
            int interval=track==null?400:(!track.Playing?150:33);
            if(!preview && tick.Interval.TotalMilliseconds!=interval)tick.Interval=TimeSpan.FromMilliseconds(interval);
            if(idle)return;
            double time=track==null?0:transition.Read(clock.Seconds,TotalAdvance);
            var frame=Frame.Pick(track,result,time,prefs.Translation,prefs.Locale);
            if(BatchActive && prefs.Second)frame.Below=BatchLabel;
            if(DateTime.UtcNow < noticeUntil) {
                if(prefs.Second)frame.Below=notice;
                else frame=new Frame(notice,"");
            }
            caption.Set(frame.Main,frame.Below,frame.Active,time,prefs,Width,previewTheme,previewFont);
            if(toolbar.Visibility==Visibility.Visible) {
                string subtitle=track==null?T("轻词")+"  ·  Apple Music":(track.Playing?"":T("已暂停")+"  ·  ")+track.Label;
                if(DateTime.UtcNow<timingUntil)
                    subtitle=T(adjustment==0?"全局校准":"本曲总校准")+"  ·  "+TimeLabel(TotalAdvance);
                if(info.Text!=subtitle)info.Text=subtitle;
            }
        }
    }
}
