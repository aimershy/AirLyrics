using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AirLyrics
{
    internal sealed partial class Overlay
    {
        QueueBatch batch;
        CancellationTokenSource batchRequest;
        bool BatchActive=>batch?.Active==true;
        bool QueueActive=>BatchActive && batch.Stage!=BatchStage.Rematching;
        int BatchCount=>batch?.Count??0;
        int BatchFailed=>batch?.Missed.Count??0;
        readonly BatchReportStore reportStore=new BatchReportStore(Preferences.Folder);
        BatchMiss[] lastMisses=Array.Empty<BatchMiss>();
        BatchRoute lastRoute;
        bool reportPending;
        Task<bool> reportWrite=Task.FromResult(true);

        async void ReadBatchReport()
        {
            if(ephemeral)return;
            if(!prefs.CacheAppleWords) {SetBatchReport(Array.Empty<BatchMiss>());return;}
            var revision=reportWrite;
            var saved=await Task.Run(()=>{
                var report=reportStore.LoadReport();
                return (report.Items,Route:BatchRoute.Restore(report.Order,report.Items));
            });
            if(closing || revision!=reportWrite || !prefs.CacheAppleWords)return;
            lastMisses=saved.Items;
            lastRoute=saved.Route;
            menu?.RefreshReport();
        }

        // Keep exactly one completed batch. Serialize replacement and cache-off
        // cleanup so that an older background write cannot restore a cleared list.
        void SetBatchReport(BatchMiss[] items,BatchRoute route=null)
        {
            lastMisses=items;
            // Never carry a running session into another attempt. Capture the
            // exact same immutable order for the open menu and the disk write.
            var order=items.Length>0 ? route?.Snapshot() : null;
            lastRoute=BatchRoute.Restore(order,items);
            if(lastRoute==null)order=null;
            reportPending=items.Length>0;
            if(!closing)menu?.RefreshReport();
            WriteBatchReport(items,order);
        }

        async void WriteBatchReport(BatchMiss[] items,string[] order)
        {
            if(ephemeral)return;
            var write=reportWrite=reportWrite.ContinueWith(_=>reportStore.Save(items,order),TaskScheduler.Default);
            if(!await write && !closing && write==reportWrite)
                Flash(BatchText("未缓存清单未能写入磁盘","未快取清單未能寫入磁碟",
                    "Could not save the report","一覧を保存できませんでした"));
        }

        // A long run can outlive either app. Save a bounded checkpoint after
        // the first miss and as the route grows, without showing a partial
        // report in the menu. Stop/close always queues the final snapshot.
        void Checkpoint(QueueBatch run)
        {
            if(ephemeral || closing || run!=batch || !prefs.CacheAppleWords ||
                !reportWrite.IsCompleted || !run.ShouldSave(BatchTime))return;
            WriteBatchReport(run.Missed.ToArray(),(run.Route??lastRoute)?.Snapshot());
        }

        BatchStartMode BatchEntry=>QueueBatch.Entry(
            ephemeral || misses>0 || (track!=null && BatchTime-track.ReadAt>3) ? null : track,
            prefs.CacheAppleWords,cacheChange.IsCompleted,closing || BatchActive);
        BatchStartMode RetryEntry {
            get {
                var mode=BatchEntry;
                if(mode!=BatchStartMode.Ready && mode!=BatchStartMode.Resume)return mode;
                return lastRoute?.Available(track,lastMisses)==true ? mode : BatchStartMode.NoSession;
            }
        }
        static double BatchTime=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;

        string BatchText(string cn,string tw,string en,string jp) =>
            prefs.Locale=="en-US" ? en : prefs.Locale=="zh-TW" ? tw : prefs.Locale=="ja-JP" ? jp : cn;

        string BatchStatus {
            get {
                if(batch==null)return "";
                switch(batch.Stage) {
                    case BatchStage.Rematching:
                        return string.Format(BatchText("正在重新匹配 {0}/{1}","正在重新比對 {0}/{1}",
                            "Rechecking {0}/{1}","再照合中 {0}/{1}"),batch.Attempts+1,batch.Total);
                    case BatchStage.Retried:
                        return BatchFailed==0 ? BatchText("重试完成，已全部缓存","重試完成，已全部快取",
                            "Retry complete · All saved","再試行完了 · すべて保存済み") :
                            string.Format(BatchText("重试完成，仍有 {0} 首未缓存","重試完成，仍有 {0} 首未快取",
                                "Retry complete · {0} uncached","再試行完了 · 未保存 {0} 曲"),BatchFailed);
                    case BatchStage.ReadyToResume:
                    case BatchStage.SendingResume:
                    case BatchStage.AwaitingResume:
                        return BatchText("正在继续播放本曲","正在繼續播放本曲","Resuming this song","この曲の再生を再開中");
                    case BatchStage.NoResume:
                        return BatchText("未确认恢复，请手动播放后重试","未確認恢復，請手動播放後重試",
                            "Play manually and try again","手動で再生してから再試行");
                    case BatchStage.Waiting:
                        if(batch.Passing)return BatchText("正在定位未缓存歌曲","正在定位未快取歌曲",
                            "Finding the next uncached song","未保存の曲を検索中");
                        if(batch.FinalCheck)return BatchText("正在复核本曲缓存","正在複核本曲快取",
                            "Checking saved lyrics","保存した歌詞を確認中");
                        if(batch.Retry && batch.Attempts+1==batch.Total)
                            return string.Format(batch.HasLines
                                ? BatchText("已存逐行 · {0} 秒后复核","已存逐行 · {0} 秒後複核",
                                    "Lines saved · verify in {0}s","行を保存済み · {0} 秒後に確認")
                                : BatchText("重试最后一首 · {0} 秒","重試最後一首 · {0} 秒",
                                    "Last retry · {0}s","最後の曲を再試行 · {0} 秒"),batch.Remaining(BatchTime));
                        if(batch.HasLines)return string.Format(BatchText("已存逐行 · {0} 秒后切歌","已存逐行 · {0} 秒後切歌",
                            "Lines saved · next in {0}s","行を保存済み · {0} 秒後に次の曲へ"),batch.Remaining(BatchTime));
                        if(batch.AutoSkip)return string.Format(BatchText("未缓存 · {0} 秒后跳过","未快取 · {0} 秒後略過",
                            "Pending · skip in {0}s","未保存 · あと {0} 秒でスキップ"),batch.Remaining(BatchTime));
                        return string.Format(BatchText("等待原版 · {0} 秒","等待原版 · {0} 秒",
                            "Checking · {0}s","原版を確認中 · {0} 秒"),batch.Remaining(BatchTime));
                    case BatchStage.SendingNext:
                    case BatchStage.AwaitingTrack:
                        if(batch.GoingBack)return BatchText("等待上一首","等待上一首",
                            "Waiting for previous track","前の曲を待機中");
                        return BatchText("等待下一首","等待下一首","Waiting for next track","次の曲を待機中");
                    case BatchStage.SendingPause:
                    case BatchStage.AwaitingPause:
                        return BatchText("正在暂停","正在暫停","Pausing","一時停止中");
                    case BatchStage.Paused:
                        if(batch.HasLines)return BatchText("已存逐行，已暂停","已存逐行，已暫停",
                            "Lines saved · paused","行を保存済み · 一時停止");
                        return BatchText("未确认原版，已暂停","未確認原版，已暫停","Unverified · paused","未確認のため一時停止");
                    case BatchStage.NoPause:
                        if(batch.HasLines)return BatchText("已存逐行，请手动暂停","已存逐行，請手動暫停",
                            "Lines saved · pause manually","行を保存済み · 手動で一時停止");
                        return BatchText("已停止，请手动暂停","已停止，請手動暫停","Stopped · pause manually","終了 · 手動で一時停止");
                    case BatchStage.Changed:
                        return BatchText("曲目改变，已停止","曲目改變，已停止","Track changed · stopped","曲が変わったため終了");
                    case BatchStage.Lost:
                        return BatchText("播放会话已改变","播放工作階段已變更","Session changed","再生セッションが変更");
                    case BatchStage.Modes:
                        return BatchText("请关闭随机和循环","請關閉隨機和循環","Turn off shuffle and repeat","シャッフルとリピートをオフに");
                    case BatchStage.Loop:
                        return BatchText("曲目重复，已停止","曲目重複，已停止","Repeated track · stopped","曲が重複したため終了");
                    case BatchStage.End:
                        return BatchText("没有可切换的下一首","沒有可切換的下一首","No next track","次の曲がありません");
                    case BatchStage.Limit:
                        return BatchText("已达单次缓存上限","已達單次快取上限","Batch limit reached","処理上限に到達");
                    case BatchStage.NoNext:
                    case BatchStage.Stalled:
                        return BatchText("切歌未确认，已停止","切歌未確認，已停止","Next track not confirmed","切り替え未確認のため終了");
                    case BatchStage.Interrupted:
                        return BatchText("任务中断，已停止","任務中斷，已停止","Batch interrupted","処理を中断しました");
                    default:
                        return BatchText("已停止","已停止","Stopped","停止しました");
                }
            }
        }

        string BatchTotals=>BatchFailed==0
            ? string.Format(BatchText("已确认 {0} 首","已確認 {0} 首","{0} verified","{0} 曲を確認"),BatchCount)
            : string.Format(BatchText("已确认 {0} · 未缓存 {1}","已確認 {0} · 未快取 {1}",
                "{0} verified · {1} uncached","確認済み {0} · 未保存 {1}"),BatchCount,BatchFailed);
        string BatchLabel=>batch?.Stage==BatchStage.Retried ? BatchStatus : BatchTotals+"  ·  "+BatchStatus;
        string BatchMenuStatus=>BatchActive && batch.Retry && batch.Stage!=BatchStage.Rematching
            ? string.Format(BatchText("重试 {0}/{1}","重試 {0}/{1}","Retry {0}/{1}","再試行 {0}/{1}"),
                Math.Min(batch.Attempts+1,batch.Total),batch.Total)+" · "+BatchStatus
            : BatchActive && BatchFailed>0
            ? string.Format(BatchText("未缓存 {0}","未快取 {0}","{0} uncached","未保存 {0}"),BatchFailed)+" · "+BatchStatus
            : BatchStatus;

        void StartBatch(BatchStartMode shown)
        {
            if((shown!=BatchStartMode.Ready && shown!=BatchStartMode.Resume) || BatchEntry!=shown)return;
            batchRequest=new CancellationTokenSource();
            batch=new QueueBatch(track,BatchTime,shown,prefs.AutoSkipMissing);
            menu?.RefreshReport();
            if(!BatchActive)FinishBatch();
            else {
                // Regular playback may have backed off to a minute between
                // probes. Recheck promptly even when the file watcher is idle.
                nextCheck=DateTime.UtcNow;
                if(shown==BatchStartMode.Resume)noticeUntil=DateTime.MinValue;
                else Flash(BatchText("批量缓存已开始，右键可停止","批量快取已開始，按右鍵可停止",
                    "Batch started · Right-click to stop","一括保存を開始 · 右クリックで停止"));
                menu?.RefreshBatch();
            }
        }

        void StartRetry(BatchMiss[] items,BatchStartMode shown)
        {
            if(ephemeral || closing || BatchActive || !prefs.CacheAppleWords || !cacheChange.IsCompleted ||
                items.Length==0 || items!=lastMisses || shown!=RetryEntry)return;
            bool replay=shown==BatchStartMode.Ready || shown==BatchStartMode.Resume;
            var bound=replay ? lastRoute?.Bind(track,items) : null;
            if(replay && bound==null)return;
            var run=batch=replay ? new QueueBatch(track,BatchTime,shown,retry:items,route:bound) :
                new QueueBatch(items);
            batchRequest=new CancellationTokenSource();
            reportPending=false;
            noticeUntil=DateTime.MinValue;
            menu?.RefreshReport();
            menu?.RefreshBatch();
            if(!run.Active) {FinishBatch();return;}
            if(!replay)RetryLocal(run,items,batchRequest.Token);
            else if(shown==BatchStartMode.Ready && !run.Passing)Fetch(true);
            Draw();
        }

        // Without a matching live queue, retry those recordings serially,
        // without touching the transport or reusing a live track's lookup.
        async void RetryLocal(QueueBatch run,BatchMiss[] items,CancellationToken token)
        {
            bool online=prefs.OnlineEnabled;
            double searchAfter=0;
            var request=new Sources.NativeLookup(online);
            var search=request.Search;
            request.Search=async (song,region,ct)=>{
                // Space out catalog lookups, including a second region.
                int delay=(int)Math.Ceiling(Math.Max(0,searchAfter-BatchTime)*1000);
                if(delay>0)await Task.Delay(delay,ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                searchAfter=BatchTime+3.2;
                return await search(song,region,ct).ConfigureAwait(false);
            };
            try {
                foreach(var item in items) {
                    if(token.IsCancellationRequested || closing || batch!=run || items!=lastMisses)return;
                    var saved=SavedLyrics.None;
                    try {
                        using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);
                        budget.CancelAfter(TimeSpan.FromSeconds(20));
                        var ct=budget.Token;
                        saved=await Task.Run(()=>sources.RetryCache(item.Recording(),request,ct),ct);
                    }
                    catch { /* Preserve this entry, including failed or timed-out reads. */ }
                    if(token.IsCancellationRequested || closing || batch!=run || items!=lastMisses)return;
                    run.Rematched(item,saved);
                    Checkpoint(run);
                    menu?.RefreshBatch();
                }
            } finally {
                if(batch==run && !token.IsCancellationRequested) {
                    if(run.Active)run.Stop(BatchStage.Interrupted);
                    FinishBatch();
                }
            }
        }

        void StopBatch()
        {
            if(!BatchActive)return;
            batch.Stop();
            FinishBatch();
        }

        void FinishBatch()
        {
            var request=batchRequest;
            batchRequest=null;
            request?.Cancel();
            request?.Dispose();
            bool completed=prefs.CacheAppleWords && (BatchCount>0 || BatchFailed>0);
            if(completed) {
                // Losing Apple Music invalidates the running session, not the
                // confirmed history. Never append a new, unexpected neighbor.
                // An original batch containing a repeated recording is ambiguous.
                var route=batch.Retry ? lastRoute : batch.Stage==BatchStage.Loop ? null : batch.Route;
                SetBatchReport(batch.Missed.ToArray(),route);
            }
            if(closing)return;
            if(retryBypass && track!=null && prefs.CacheAppleWords)Fetch(false);
            menu?.RefreshBatch();
            menu?.RefreshReport(completed && BatchFailed>0);
            notice=BatchLabel;
            if(completed && reportPending)notice+="  ·  "+BatchText("右键查看清单","右鍵查看清單",
                "Right-click for list","右クリックで一覧");
            noticeUntil=DateTime.UtcNow.AddSeconds(8);
            Draw();
        }

        // A pending proof belongs to exactly one run, one track and one lookup.
        // Keep the normal rendering and media polls live while reading the disk.
        async void CheckBatchCache(Track t,QueueBatch run,CancellationToken token)
        {
            int index=run.Index;
            var request=nativeLookup;
            var saved=SavedLyrics.None;
            bool manual=!run.FinalCheck && result?.Source=="本地文件" && !loading && !checking;
            try {
                using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,lookup.Token);
                var ct=linked.Token;
                var proof=await Task.Run(async ()=>{
                    var status=sources.BatchCache(t,ct);
                    if(status==SavedLyrics.Word)return status;
                    // Manual imports override the display but never authorize Next.
                    // Regular tracks already have a native lookup running in Fetch.
                    if(manual && request!=null) {
                        await sources.Probe(t,request,null,ct).ConfigureAwait(false);
                        return sources.BatchCache(t,ct);
                    }
                    return status;
                },ct);
                if(!ct.IsCancellationRequested && run==batch && request==nativeLookup &&
                    track!=null && Sources.CacheKey(t)==Sources.CacheKey(track) &&
                    t.SessionId==track.SessionId && t.MediaRevision==track.MediaRevision &&
                    t.SessionRevision==track.SessionRevision)saved=proof;
            }
            catch { /* A failed read never counts as a verified original. */ }
            finally {if(run==batch)run.Checked(index,BatchTime,saved);}
        }

        async Task BatchPoll(Track sample)
        {
            if(!BatchActive || batch.Stage==BatchStage.Rematching)return;
            if(!prefs.CacheAppleWords || closing) {StopBatch();return;}
            var run=batch;
            var token=batchRequest.Token;
            bool resuming=run.Stage==BatchStage.ReadyToResume || run.Stage==BatchStage.AwaitingResume;
            var action=run.Observe(sample,BatchTime);
            if(resuming && run.Stage==BatchStage.Waiting) {
                // Retry this track, including a failed catalog lookup from the
                // previous run. Never trigger another Resume from a lookup.
                if(run.Retry && !run.Passing)Fetch(true);
                else if(!run.Passing && !loading && !checking && !Sources.Complete(result))Fetch(false);
                else nextCheck=DateTime.UtcNow;
            }
            if(!run.Active) {FinishBatch();return;}
            Checkpoint(run);
            if(action==BatchAction.Check)CheckBatchCache(sample,run,token);
            else if(action==BatchAction.Next || action==BatchAction.Previous ||
                action==BatchAction.Pause || action==BatchAction.Resume) {
                menu?.RefreshBatch();
                bool ok=false;
                try {
                    ok=await player.SendBatchCommand(sample,action,token);
                } catch { /* No blind retries after a transport error. */ }
                if(token.IsCancellationRequested || batch!=run || closing)return;
                run.CommandFinished(ok,BatchTime);
                if(!run.Active)FinishBatch();
            }
            menu?.RefreshBatch();
        }
    }
}
