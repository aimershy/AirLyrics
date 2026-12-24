using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Press=System.Windows.Controls.Button;
using System.Windows.Threading;

namespace AirLyrics
{
    internal sealed partial class Overlay
    {
        internal sealed partial class GlassMenu
        {
            static IEnumerable<FrameworkElement> All(DependencyObject o)
            {
                if(o is FrameworkElement item)yield return item;
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++)
                    foreach(var child in All(VisualTreeHelper.GetChild(o,i)))yield return child;
            }
            void Layout()
            {
                Surface.Measure(new Size(Width,900));
                Surface.Arrange(new Rect(0,0,Width,Surface.DesiredSize.Height));Surface.UpdateLayout();
            }
            internal void TestControls()
            {
                if(!host.preview)throw new Exception("menu tests require the isolated preview overlay");
                void Click(string id) {
                    Layout();
                    var widget=All(Surface).OfType<Press>().Single(b=>(string)b.Tag==id);
                    widget.RaiseEvent(new RoutedEventArgs(Press.ClickEvent));
                }
                var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
                var legacy=serializer.Deserialize<Preferences>("{}");
                var upgraded=serializer.Deserialize<Preferences>("{\"OpenApplePanel\":false,\"OnlineEnabled\":false}");
                var earlier=serializer.Deserialize<Preferences>("{\"AutoLoadApple\":true}");
                if(!p.CacheAppleWords || !legacy.CacheAppleWords || !upgraded.CacheAppleWords ||
                    upgraded.OnlineEnabled || !earlier.CacheAppleWords)
                    throw new Exception("Apple lyric caches must default on independently of old panel and network settings");
                if(p.AutoSkipMissing || legacy.AutoSkipMissing || earlier.AutoSkipMissing || upgraded.AutoSkipMissing)
                    throw new Exception("Auto-skip must default off on upgrade");
                if(!p.AutoSync || !legacy.AutoSync)
                    throw new Exception("automatic sync must default on with new and legacy settings");
                var appleTitles=new[]{"缓存苹果原版歌词","快取蘋果原版歌詞",
                    "Cache Apple Music lyrics","Apple Music の原版歌詞を保存"};
                var appleTips=new HashSet<string>();
                var scanTitles=new[]{"扫描本机原版歌词","掃描本機原版歌詞","Scan local lyrics","端末の歌詞を検索"};
                var scanCounts=new[]{"逐字 {0} · 逐行 {1}","逐字 {0} · 逐行 {1}",
                    "Word sync {0} · Line sync {1}","単語同期 {0} · 行同期 {1}"};
                var counting=new[]{"统计中…","統計中…","Counting…","集計中…"};
                var scanTips=new HashSet<string>();
                var batchTitles=new[]{"批量缓存","批次快取","Cache queue","一括保存"};
                var batchStarts=new[]{"开始自动切歌","開始自動切歌","Start auto-advance","自動で曲を進める"};
                var batchResumes=new[]{"继续播放并缓存","繼續播放並快取","Resume & cache","再生を再開して保存"};
                var batchStops=new[]{"停止批量缓存","停止批次快取","Stop caching","一括保存を停止"};
                var skipLabels=new[]{"自动跳过","自動跳過","Auto-skip","自動スキップ"};
                var reportLabels=new[]{"未缓存歌曲","未快取歌曲","Uncached songs","未保存の曲"};
                var retryLabels=new[]{"一键重试","一鍵重試","Retry all","まとめて再試行"};
                var batchHints=new HashSet<string>();
                var batchNotices=new HashSet<string>();
                var batchRules=new HashSet<string>();
                var batchTimeouts=new HashSet<string>();
                var lineWait=new[]{"等满 20 秒","等滿 20 秒","the full 20 seconds","20 秒待ってから"};
                var imports=new[]{"手动导入","手動匯入","manual imports","手動で読み込んだ"};
                var syncTitles=new[]{"自动校准","自動校準","Auto-sync","自動同期"};
                var syncTips=new HashSet<string>();
                int k=0;
                foreach(string code in AirLyrics.Language.Codes){
                    Click("language");Click("locale"+k);
                    if(p.Locale!=code || (string)host.buttons[0].ToolTip!=T("缩小字号"))throw new Exception("language");
                    Layout();
                    if(!All(Surface).OfType<TextBlock>().Any(m=>m.Text==T("显示第二行")))throw new Exception("menu");
                    var sync=All(Surface).OfType<Press>().Single(b=>(string)b.Tag=="auto-sync");
                    if(!sync.IsEnabled || AutomationProperties.GetItemStatus(sync)!="1" ||
                        AutomationProperties.GetName(sync)!=syncTitles[k] ||
                        !All(sync).OfType<TextBlock>().Any(b=>b.Text==syncTitles[k]) ||
                        !(sync.ToolTip is string tip) || string.IsNullOrWhiteSpace(tip) || !syncTips.Add(tip))
                        throw new Exception("automatic sync localization or initial state "+code);
                    var apple=All(Surface).OfType<Press>().Single(b=>(string)b.Tag=="apple-cache");
                    if(!apple.IsEnabled || AutomationProperties.GetItemStatus(apple)!="1" ||
                        AutomationProperties.GetName(apple)!=appleTitles[k] ||
                        !All(apple).OfType<TextBlock>().Any(b=>b.Text==appleTitles[k]) ||
                        !(apple.ToolTip is string hint) || !hint.Contains("Apple Music") || !appleTips.Add(hint) ||
                        AutomationProperties.GetHelpText(apple)!=hint ||
                        apple.TranslatePoint(new Point(),Surface).Y>=sync.TranslatePoint(new Point(),Surface).Y)
                        throw new Exception("Apple cache localization, placement or initial state "+code);
                    var scan=All(Surface).OfType<Press>().Single(b=>(string)b.Tag=="apple-scan");
                    var scanLabel=All(scan).OfType<TextBlock>().Single(b=>b.Text==scanTitles[k]);
                    string Counts(object words,object lines)=>string.Format(scanCounts[k],words,lines);
                    if(!scan.IsEnabled || AutomationProperties.GetName(scan)!=scanTitles[k] ||
                        !(scan.ToolTip is string scanHint) || !scanHint.Contains("Apple Music") || !scanTips.Add(scanHint) ||
                        AutomationProperties.GetHelpText(scan)!=scanHint ||
                        scan.TranslatePoint(new Point(),Surface).Y<=apple.TranslatePoint(new Point(),Surface).Y ||
                        scan.TranslatePoint(new Point(),Surface).Y>=sync.TranslatePoint(new Point(),Surface).Y)
                        throw new Exception("local scan placement or localization "+code);
                    host.cachedSongs=host.cachedLines=-1; RefreshAppleCache();
                    if(cacheStatus.Text!=counting[k])throw new Exception("unknown cache sizes "+code);
                    host.cachedLines=3; RefreshAppleCache();
                    if(cacheStatus.Text!=Counts(counting[k],3))
                        throw new Exception("pending word cache size "+code);
                    host.cachedSongs=28; RefreshAppleCache(); Layout();
                    if(cacheStatus.Text!=Counts(28,3) || AutomationProperties.GetItemStatus(scan)!=Counts(28,3) ||
                        (scanLabel.TranslatePoint(new Point(scanLabel.ActualWidth,0),scan).X>
                            cacheStatus.TranslatePoint(new Point(),scan).X &&
                        scanLabel.TranslatePoint(new Point(0,scanLabel.ActualHeight),scan).Y>
                            cacheStatus.TranslatePoint(new Point(),scan).Y))
                        throw new Exception("local scan count or layout "+code);
                    host.cachedLines=-1; RefreshAppleCache();
                    if(cacheStatus.Text!=Counts(28,counting[k]))
                        throw new Exception("pending line cache size "+code);
                    // With a narrow row and four-digit totals the count must flow below
                    // the action, stay fully visible, and shrink back when space returns.
                    double initialHeight=scan.ActualHeight;
                    scan.Width=224; host.cachedSongs=4096; host.cachedLines=1024; RefreshAppleCache(); Layout();
                    var countStart=cacheStatus.TranslatePoint(new Point(),scan);
                    var countEnd=cacheStatus.TranslatePoint(new Point(cacheStatus.ActualWidth,cacheStatus.ActualHeight),scan);
                    if(cacheStatus.Text!=Counts(4096,1024) ||
                        countStart.Y<scanLabel.TranslatePoint(new Point(0,scanLabel.ActualHeight),scan).Y ||
                        countStart.X<0 || countEnd.X>scan.ActualWidth || countEnd.Y>scan.ActualHeight ||
                        scan.ActualHeight<=LineHeight || cacheStatus.TextTrimming!=TextTrimming.None)
                        throw new Exception("narrow menu must keep both cache counts visible "+code);
                    scan.Width=double.NaN;host.cachedSongs=28;host.cachedLines=3; RefreshAppleCache(); Layout();
                    if(scan.ActualHeight!=initialHeight)throw new Exception("scan row must fit the available width "+code);
                    Click("apple-scan");
                    if(host.preloading || !scan.IsEnabled || done || host.cachedSongs!=28 || host.cachedLines!=3)
                        throw new Exception("isolated scan must leave the menu open without touching the real cache");
                    host.preloading=true; RefreshAppleCache();
                    if(scan.IsEnabled || cacheStatus.Text!=T("扫描中…"))throw new Exception("scan in progress");
                    host.preloading=false; host.cachedSongs=host.cachedLines=0; RefreshAppleCache();
                    if(!scan.IsEnabled || cacheStatus.Text!=Counts(0,0))
                        throw new Exception("scan complete with empty cache");
                    bool initialOnline=p.OnlineEnabled,initialHighlight=p.Highlight;
                    Flush();
                    Click("apple-cache");
                    if(p.CacheAppleWords || scan.IsEnabled || cacheStatus.Text!=T("缓存已关闭") ||
                        !dirty || AutomationProperties.GetItemStatus(apple)!="0" ||
                        serializer.Deserialize<Preferences>(serializer.Serialize(p)).CacheAppleWords ||
                        !p.AutoSync || p.OnlineEnabled!=initialOnline || p.Highlight!=initialHighlight)
                        throw new Exception("disabling the Apple cache must persist without changing other settings");
                    if(AutomationProperties.GetName(batchButton)!=batchTitles[k] ||
                        batchButton.TranslatePoint(new Point(),Surface).Y<=scan.TranslatePoint(new Point(),Surface).Y ||
                        batchButton.TranslatePoint(new Point(),Surface).Y>=sync.TranslatePoint(new Point(),Surface).Y)
                        throw new Exception("batch placement or localization "+code);
                    Click("apple-batch");
                    Layout();
                    var copy=All(sheet).OfType<TextBlock>().Select(t=>t.Text).ToArray();
                    if(sheet.Visibility!=Visibility.Visible || batchStart.IsEnabled || batchHint.Visibility!=Visibility.Visible ||
                        shownEntry!=BatchStartMode.CacheOff || batchHint.Text!=T("请先开启「缓存苹果原版歌词」。") ||
                        !batchHint.Text.Contains(appleTitles[k]) || !copy.Contains(T(BatchRules)) ||
                        !batchRules.Add(T(BatchRules)) || !T(BatchRules).Contains(lineWait[k]) ||
                        !copy.Contains(T(BatchTimeout)) || !T(BatchTimeout).Contains(imports[k]) ||
                        AutomationProperties.GetName(batchStart)!=batchStarts[k] || !copy.Contains(T(BatchNotice)) ||
                        !batchNotices.Add(T(BatchNotice)) || !batchTimeouts.Add(T(BatchTimeout)) ||
                        !copy.Contains("1") || !copy.Contains("2") || !copy.Contains("3") || host.BatchActive || done)
                        throw new Exception("batch instructions and disabled start "+code);
                    Click("batch-cancel");
                    if(host.BatchActive || sheet.Visibility!=Visibility.Collapsed || done)
                        throw new Exception("cancelling must leave the menu open without playback");
                    Click("apple-cache");
                    if(!p.CacheAppleWords || !scan.IsEnabled || AutomationProperties.GetItemStatus(apple)!="1" ||
                        !p.AutoSync || p.OnlineEnabled!=initialOnline || p.Highlight!=initialHighlight)
                        throw new Exception("Apple cache must be independent of online search, highlight and auto-sync");
                    host.cachedSongs=28;host.cachedLines=3; RefreshAppleCache();
                    // Paint sample states only. Never call the playback commands from a menu preview.
                    Click("apple-batch");
                    if(shownEntry==BatchStartMode.CacheOff || batchHint.Text==T("请先开启「缓存苹果原版歌词」。"))
                        throw new Exception("the cache is on, so the prompt must not suggest enabling it "+code);
                    foreach(BatchStartMode mode in Enum.GetValues(typeof(BatchStartMode))) {
                        PaintBatch(false,0,"",mode);
                        bool resume=mode==BatchStartMode.Resume,ready=mode==BatchStartMode.Ready;
                        string caption=resume?batchResumes[k]:batchStarts[k];
                        if(shownEntry!=mode || batchStart.IsEnabled!=(ready || resume) ||
                            AutomationProperties.GetName(batchStart)!=caption || batchStartLabel.Text!=caption ||
                            AutomationProperties.GetHelpText(batchStart)!=batchHint.Text ||
                            batchHint.Visibility!=(ready?Visibility.Collapsed:Visibility.Visible) ||
                            (batchHint.Text==T("请先开启「缓存苹果原版歌词」。"))!=(mode==BatchStartMode.CacheOff) ||
                            (mode==BatchStartMode.ManualPlay && batchHint.Text!=T("请在 Apple Music 中点播放，再开始缓存。")) ||
                            (resume && (batchHint.Foreground==red || batchHint.Text!=T("继续播放后会重新核对这首歌，不会直接跳过。"))) ||
                            (ready ? batchHint.Text.Length!=0 : string.IsNullOrWhiteSpace(batchHint.Text) || !batchHints.Add(batchHint.Text)))
                            throw new Exception("batch start mode and localized hint "+mode+" "+code);
                    }
                    PaintBatch(false,0,"",BatchStartMode.Ready);
                    Layout();
                    if(!batchStart.IsEnabled || batchStartLabel.Text!=batchStarts[k] ||
                        batchHint.Visibility!=Visibility.Collapsed || host.BatchActive)
                        throw new Exception("batch must wait for explicit confirmation "+code);
                    if(AutomationProperties.GetName(batchAutoSkip)!=skipLabels[k] ||
                        !AutomationProperties.GetHelpText(batchAutoSkip).Contains(reportLabels[k]) ||
                        AutomationProperties.GetItemStatus(batchAutoSkip)!="0")
                        throw new Exception("auto-skip description and initial state "+code);
                    Click("batch-auto-skip");
                    if(!p.AutoSkipMissing || host.BatchActive ||
                        !serializer.Deserialize<Preferences>(serializer.Serialize(p)).AutoSkipMissing ||
                        AutomationProperties.GetItemStatus(batchAutoSkip)!="1")
                        throw new Exception("auto-skip must persist without starting a run");
                    // Reopen the sheet to check the persisted position, after the switch animation.
                    Click("batch-cancel");Click("apple-batch");
                    PaintBatch(false,0,"",BatchStartMode.Ready);
                    if(AutomationProperties.GetItemStatus(batchAutoSkip)!="1")throw new Exception("reopen auto-skip");
                    if(k==0)RenderMenu("batch");
                    PaintBatch(true,0,"",BatchStartMode.Busy);
                    Click("batch-auto-skip");
                    if(batchAutoSkip.IsEnabled || !p.AutoSkipMissing)throw new Exception("changing a live run");
                    PaintBatch(false,0,"",BatchStartMode.Ready);
                    Click("batch-auto-skip");
                    if(p.AutoSkipMissing)throw new Exception("auto-skip remains optional");
                    PaintBatch(false,0,"",BatchStartMode.ManualPlay);
                    if(batchStart.IsEnabled || batchHint.Visibility!=Visibility.Visible)
                        throw new Exception("manual playback required "+code);
                    PaintBatch(false,0,"",BatchStartMode.Resume);
                    if(!batchStart.IsEnabled || batchStartLabel.Text!=batchResumes[k] || host.BatchActive)
                        throw new Exception("resume needs separate consent "+code);
                    if(k==0)RenderMenu("batch-resume");
                    // Constrain the root as OpenAt does on a short display. An unattached
                    // SizeToContent window otherwise remeasures it without a height limit.
                    Surface.MaxWidth=Width;Surface.MaxHeight=370;
                    Surface.Measure(new Size(Width,370));
                    Surface.Arrange(new Rect(0,0,Width,370));
                    Surface.UpdateLayout();
                    var bottom=batchStart.TranslatePoint(new Point(batchStart.ActualWidth,batchStart.ActualHeight),Surface);
                    if(bottom.Y>370 || bottom.X>Width || batchStart.ActualWidth<145 ||
                        All(sheet).OfType<ScrollViewer>().Single().ScrollableHeight<=0)
                        throw new Exception($"compact batch instructions and fixed actions {code} {bottom.X} {bottom.Y} {batchStart.ActualWidth} scroll={All(sheet).OfType<ScrollViewer>().Single().ScrollableHeight}");
                    Surface.MaxWidth=Surface.MaxHeight=double.PositiveInfinity;
                    Click("batch-cancel");
                    PaintBatch(true,120,"18 s",BatchStartMode.Busy);
                    Layout();
                    if(!batchButton.IsEnabled || AutomationProperties.GetName(batchButton)!=batchStops[k] ||
                        !batchCount.Text.Contains("120") || batchMessage.Text!="18 s" ||
                        batchMessage.Visibility!=Visibility.Visible || sheet.Visibility!=Visibility.Collapsed)
                        throw new Exception("batch progress and one-click stop affordance "+code);
                    PaintBatch(false,120,"Paused",BatchStartMode.Resume);
                    if(AutomationProperties.GetName(batchButton)!=batchTitles[k] || batchMessage.Text!="Paused" ||
                        !batchCount.Text.Contains("120") || host.BatchActive || done)
                        throw new Exception("batch result must remain visible "+code);
                    RefreshBatch();
                    if(reportRow.Visibility!=Visibility.Collapsed)throw new Exception("no stale report entry");
                    if(k==0)TestReportCompletion();
                    var fixture=new[]{
                        new BatchMiss(new Track {Title="晚风来信",Artist="林间",Album="海岸线",Duration=242}),
                        new BatchMiss(new Track {Title="A Quiet Crossing",Artist="Luna North",Album="Tides",Duration=196}),
                        new BatchMiss(new Track {Title="晚风来信",Artist="林间",Album="城市现场",Duration=273}),
                        new BatchMiss(new Track {Title="星光以北",Artist="许舟",Album="返航",Duration=229})
                    };
                    // Reconstruct the list in another session with a matched
                    // intermediate recording. Do not touch a real media player.
                    var previous=host.track;
                    var savedRoute=new BatchRoute(711);
                    for(int i=0;i<fixture.Length;i++) {
                        var t=fixture[i].Recording();t.SessionId=711;
                        savedRoute.Record(t);
                        if(i<fixture.Length-1)savedRoute.Record(new Track {Title="Between "+i,
                            Artist="Sample",Album="Demo",Duration=190,SessionId=711});
                    }
                    host.SetBatchReport(fixture,savedRoute);
                    if(host.lastRoute?.Count!=7 || host.lastRoute==savedRoute)
                        throw new Exception("queue order must be detached before display");
                    RefreshReport(host.reportPending);
                    Layout();
                    var report=All(sheet).OfType<ReportList>().Single();
                    var rows=All(report).OfType<TextBlock>().Select(x=>x.Text).ToArray();
                    if(reportRow.Visibility!=Visibility.Visible || ReportTitle!=reportLabels[k] ||
                        sheet.Visibility!=Visibility.Visible || host.reportPending || report.Items.Count!=4 ||
                        rows.Count(t=>t=="晚风来信")!=2 || !rows.Contains("4:02") || !rows.Contains("4:33") ||
                        !rows.Contains("林间 · 城市现场") || !rows.Contains("林间 · 海岸线"))
                        throw new Exception("misses preserve editions, credits and durations "+code);
                    if(!retryButton.IsEnabled || AutomationProperties.GetName(retryButton)!=retryLabels[k] ||
                        string.IsNullOrEmpty(retryHint.Text) || retryHint.Text.Contains("20"))
                        throw new Exception("retry from a saved report must not promise playback "+code);
                    string offline=retryHint.Text;
                    if(!routeStatus.Text.Contains("7") || shownSlot!=-1)
                        throw new Exception("saved queue count without location");
                    if(k==0)RenderMenu("batch-retry-local");
                    PaintRetry(BatchStartMode.Busy);
                    if(retryButton.IsEnabled)throw new Exception("busy retry");
                    host.track=fixture[3].Recording();
                    host.track.SessionId=712;host.track.CanPrevious=true;
                    host.track.Paused=host.track.CanPlay=true;
                    PaintRetry(BatchStartMode.Resume);
                    string resumeCopy=retryHint.Text;
                    if(!retryButton.IsEnabled || !resumeCopy.Contains("20") || resumeCopy==offline)
                        throw new Exception("retry must explain resuming "+code);
                    host.track=new Track {Title="Between 1",Artist="Sample",Album="Demo",Duration=190,
                        SessionId=712,CanPrevious=true,CanSkip=true,Playing=true};
                    PaintRetry(BatchStartMode.Ready);Layout();
                    if(shownSlot!=3 || shownSession!=712 || !routeStatus.Text.Contains("4") ||
                        !routeStatus.Text.Contains("7") || !host.lastRoute.Available(host.track,fixture))
                        throw new Exception("matched queue progress "+code);
                    if(!retryButton.IsEnabled || retryHint.Text==resumeCopy || !retryHint.Text.Contains("20") ||
                        AutomationProperties.GetHelpText(retryButton)!=retryHint.Text ||
                        retryButton.ActualHeight<34 || retryButton.ActualWidth<150)
                        throw new Exception("retry controls "+code);
                    if(k==0)RenderMenu("batch-report");
                    host.track=previous;
                    Click("batch-retry");
                    if(host.BatchActive || sheet.Visibility!=Visibility.Visible || retryHint.Text!=offline)
                        throw new Exception("stale playback mode must consume the click safely");
                    host.SetBatchReport(fixture.ToArray());RefreshRetry();
                    if(retryButton.IsEnabled)throw new Exception("retry cannot replace a newer list");
                    Click("batch-report-close");
                    if(sheet.Visibility!=Visibility.Collapsed)throw new Exception("report dismiss");
                    host.SetBatchReport(Enumerable.Repeat(fixture[0],4096).ToArray());
                    RefreshReport();
                    Click("batch-report");Layout();
                    report=All(sheet).OfType<ReportList>().Single();
                    if(report.Items.Count!=4096 || All(report).OfType<ListBoxItem>().Count()>60)
                        throw new Exception("avoid building all long queue rows");
                    report.ScrollIntoView(report.Items[4095]);
                    Layout();
                    if(!All(report).OfType<TextBlock>().Any(x=>x.Text=="4096"))
                        throw new Exception("last uncached song is reachable");
                    Surface.MaxHeight=370;Layout();
                    var at=retryButton.TranslatePoint(new Point(),Surface);
                    if(at.Y<=0 || at.Y+retryButton.ActualHeight>370 || report.ActualHeight<45)
                        throw new Exception("retry pinned on a short display "+code);
                    Surface.MaxHeight=double.PositiveInfinity;Layout();
                    Click("batch-report-close");
                    host.SetBatchReport(Array.Empty<BatchMiss>());RefreshReport();
                    if(reportRow.Visibility!=Visibility.Collapsed || host.reportPending || host.BatchActive)
                        throw new Exception("clean run replaces previous misses");
                    for(int i=0;i<Palette.Count;i++){
                        int before=p.Theme;
                        host.PreviewColor(i);
                        if(p.Theme!=before || host.previewTheme!=i)throw new Exception("preview isolation");
                        host.PreviewColor(null);
                        Click("theme"+i);
                        if(p.Theme!=i || host.previewTheme!=null)throw new Exception("theme");
                    }
                    Click("font");
                    if(k==0)RenderMenu("fonts");
                    var search=All(Surface).OfType<TextBox>().Single(b=>(string)b.Tag=="font-search");
                    search.Text="zzzzaaabbbXXX2026";
                    Layout();
                    if(!All(Surface).OfType<TextBlock>().Any(b=>b.Text==T("未找到匹配的字体")))throw new Exception("font miss");
                    search.Text="Consolas";
                    Click("font-0");
                    if(p.FontName!="Consolas" || sheet.Visibility!=Visibility.Collapsed)throw new Exception("font search");
                    host.PreviewFont("Arial");
                    if(p.FontName!="Consolas")throw new Exception("hover persisted");
                    host.PreviewFont(null);
                    Click("second");if(p.Second)throw new Exception("toggle");
                    if(All(Surface).OfType<Fader>().Single(b=>(string)b.Tag=="line-gap").IsEnabled)throw new Exception("single gap");
                    Click("second"); if(!p.Second)throw new Exception("toggle");
                    double anchorBottom=host.Top+host.Height;
                    Click("line-gap-up");if(p.LineGap!=9)throw new Exception("line gap up");
                    Click("line-gap-down");if(p.LineGap!=8)throw new Exception("line gap down");
                    var gap=All(Surface).OfType<Fader>().Single(b=>(string)b.Tag=="line-gap");
                    gap.Value=48;
                    if(p.LineGap!=48 || Math.Abs(host.Top+host.Height-anchorBottom)>.01)throw new Exception("gap anchored");
                    Click("time-up");Click("trim-down");
                    if(host.TotalAdvance!=.2 || p.GlobalAdvance!=.25)throw new Exception("summed calibration");
                    host.LoadAdjustment(Track.From("Different","Artist",""));
                    if(host.TotalAdvance!=.25)throw new Exception("global after skip");
                    host.LoadAdjustment(host.track);
                    if(host.TotalAdvance!=.2)throw new Exception("specific trim restored");
                    // Choosing a font rebuilds the menu, including all of its switch controls.
                    sync=All(Surface).OfType<Press>().Single(b=>(string)b.Tag=="auto-sync");
                    Flush();
                    Click("auto-sync");
                    if(p.AutoSync || !dirty || AutomationProperties.GetItemStatus(sync)!="0" || host.TotalAdvance!=.2)
                        throw new Exception("disable auto-sync without losing manual offsets");
                    if(serializer.Deserialize<Preferences>(serializer.Serialize(p)).AutoSync)
                        throw new Exception("disabled auto-sync not retained");
                    Click("auto-sync");
                    if(!p.AutoSync || AutomationProperties.GetItemStatus(sync)!="1" || host.TotalAdvance!=.2)
                        throw new Exception("enable auto-sync with manual offsets");
                    Click("spacing-up"); if(p.Spacing!=2.5)throw new Exception("step");
                    Click("spacing-down");if(p.Spacing!=2)throw new Exception("spacing down");
                    var range=All(Surface).OfType<Fader>().Single(b=>(string)b.Tag=="spacing");
                    range.Value=7.5;
                    var restored=serializer.Deserialize<Preferences>(serializer.Serialize(p));
                    if(!restored.CacheAppleWords || !restored.AutoSync || restored.Theme!=9 ||
                        restored.Locale!=code || restored.Spacing!=7.5)throw new Exception("saved preferences");
                    if(restored.FontName!="Consolas" || restored.LineGap!=48 || restored.GlobalAdvance!=.25 ||
                        restored.Adjustments[host.key]!=-.05)throw new Exception("calibration and type settings");
                    Click("time-reset");
                    if(host.TotalAdvance!=-.05)throw new Exception("retain song adjustment");
                    Click("trim-reset");
                    if(host.TotalAdvance!=0 || p.Adjustments.ContainsKey(host.key))throw new Exception("trim reset");
                    Click("line-gap-reset");if(p.LineGap!=8)throw new Exception("line gap reset");
                    Click("font");Click("font-default");if(p.FontName!="")throw new Exception("font reset");
                    Click("spacing-reset");if(p.Spacing!=2)throw new Exception("reset");
                    Console.WriteLine("PASS "+code+" menu, 10 colors, font search, line gap, Apple word and line caches, local scan, batch confirmation and progress, auto-sync, calibration across tracks, reset and saved preferences");
                    k++;
                }
                Flush();
                Surface.Measure(new Size(Width,440));
                Surface.Arrange(new Rect(0,0,Width,440));
                Surface.UpdateLayout();
                if(scroll.ScrollableHeight<=0 || scroll.ComputedVerticalScrollBarVisibility!=Visibility.Visible)
                    throw new Exception("small-screen settings must scroll");
            }
            void TestReportCompletion()
            {
                // Use the real completion path without a playback session or media commands.
                var sample=new Track {Title="Synthetic last track",Artist="Sample",Duration=184,
                    SessionId=1,Playing=true,CanSkip=false,CanPause=true};
                var run=host.batch=new QueueBatch(sample,0,autoSkip:true);
                for(int i=1;i<=20;i++)
                    if(run.Observe(sample,i)==BatchAction.Check)run.Checked(run.Index,i,SavedLyrics.None);
                if(run.Observe(sample,20.2)!=BatchAction.None || run.Stage!=BatchStage.End)
                    throw new Exception("last track should finish the queue");
                host.menu=this;
                host.FinishBatch();Layout();
                if(host.lastMisses.Length!=1 || host.BatchFailed!=1 || host.BatchCount!=0 ||
                    host.lastRoute?.Count!=1 || host.lastRoute.Plan(sample,host.lastMisses)!=null ||
                    host.reportPending || sheet.Visibility!=Visibility.Visible ||
                    !All(sheet).OfType<TextBlock>().Any(t=>t.Text==sample.Title))
                    throw new Exception("end-of-run list in open settings");
                sheet.Visibility=Visibility.Collapsed;
                host.menu=null;host.batch=null;
                host.SetBatchReport(Array.Empty<BatchMiss>());
                host.noticeUntil=DateTime.MinValue;
                RefreshBatch();RefreshReport();
                Console.WriteLine("PASS batch summary for an uncached last song");
                var items=new[]{new BatchMiss(sample),new BatchMiss(new Track {Title="Miss"}),
                    new BatchMiss(new Track {Title="Later"})};
                host.SetBatchReport(items);
                var local=host.batch=new QueueBatch(items);
                local.Rematched(items[0],SavedLyrics.Line);
                local.Rematched(items[1],SavedLyrics.None);
                host.StopBatch();
                local.Rematched(items[2],SavedLyrics.Word);
                if(host.BatchCount!=1 || !host.lastMisses.SequenceEqual(items.Skip(1)) || !host.reportPending)
                    throw new Exception("cancel preserves pending and missed songs");
                local=host.batch=new QueueBatch(host.lastMisses);
                local.Rematched(items[1],SavedLyrics.Word);
                local.Rematched(items[2],SavedLyrics.Line);
                host.FinishBatch();
                if(host.BatchActive || host.lastMisses.Length!=0 || host.lastRoute!=null ||
                    host.reportPending || host.BatchCount!=2)
                    throw new Exception("successful retry clears report");
                host.batch=null;host.noticeUntil=DateTime.MinValue;
                Console.WriteLine("PASS retry completion and cancellation keep missed and unattempted songs");
            }

            internal void RenderMenu(string name)
            {
                Layout();
                int w=(int)Surface.ActualWidth,h=(int)Surface.ActualHeight;
                Console.WriteLine(name+" "+w+"x"+h);
                var bg=new DrawingVisual();
                using(var dc=bg.RenderOpen()){
                    var tint=new LinearGradientBrush(Dark?Color.FromRgb(26,30,55):Color.FromRgb(218,232,252),
                        Dark?Color.FromRgb(53,36,52):Color.FromRgb(253,226,232),50);
                    tint.GradientStops.Add(new GradientStop(Dark?Color.FromRgb(26,31,40):Color.FromRgb(229,232,241),.55));
                    var bounds=new Rect(0,0,w,h);
                    dc.PushClip(new RectangleGeometry(bounds,9,9));
                    dc.DrawRectangle(tint,null,bounds);
                    dc.DrawRectangle(new VisualBrush(Surface){AutoLayoutContent=false},null,bounds);
                    dc.Pop();
                }
                var bmp=new RenderTargetBitmap(2*w,2*h,192,192,PixelFormats.Pbgra32);bmp.Render(bg);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
                using var stream=File.Create("build/"+name+".png");encoder.Save(stream);
            }
        }
        void Fixture()
        {
            track=Track.From("山海之间","轻词","晚风来信");
            result=new MatchResult(Lyrics.ParseLrc("[00:01.00]<00:01.00>晴<00:01.50>天<00:02.00>"),"Apple Music");
            LoadAdjustment(track);
            prefs.Theme=4;prefs.OnlineEnabled=true;prefs.Size=32;
            cachedSongs=28;cachedLines=3;
        }
        internal void TestMenus()
        {
            Fixture();
            var panel=new GlassMenu(this,false);
            panel.RenderMenu("menu");
            panel.TestControls();
            panel.Close();
            prefs.Locale="en-US";
            var darkMenu=new GlassMenu(this,true);
            darkMenu.RenderMenu("menu-dark");darkMenu.Close();
            prefs.Locale="zh-CN";prefs.Theme=0;prefs.OnlineEnabled=false;prefs.Size=34;
            noticeUntil=timingUntil=DateTime.MinValue;SizeOverlay(true);
        }
        // Optional native smoke test uses an isolated overlay and synthetic lyrics.
        internal static void CheckBackdrop()
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var w=new Overlay(true);w.Fixture();
            var m=new GlassMenu(w);w.menu=m;
            var stop=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(2200)};
            m.Loaded+=(s,e)=>{
                Console.WriteLine("Native menu active="+m.IsActive+" acrylic="+m.Acrylic+" window="+m.ActualWidth+"x"+m.ActualHeight);
                stop.Start();
            };
            stop.Tick+=(s,e)=>{stop.Stop();Console.WriteLine("Before dismiss: active="+m.IsActive+" acrylic="+m.Acrylic);m.Close();};
            m.Closed+=(s,e)=>app.Shutdown();
            app.Startup+=(s,e)=>m.OpenAt(System.Windows.Forms.Cursor.Position);
            app.Run();
        }
    }
}
