using System;
using System.Threading;
using System.Threading.Tasks;

namespace AirLyrics
{
    internal sealed partial class Overlay
    {
        void StartWatcher()
        {
            watchAfter=DateTime.UtcNow.AddMinutes(1);
            watcher=sources.WatchApple(()=>{
                Interlocked.Exchange(ref cacheChanged,1);
                Interlocked.Exchange(ref preloadPending,1);
            });
        }

        // An incoming cache file can belong to a different song. Index it even
        // when the current recording already has complete word timings.
        void CheckPreload()
        {
            if(closing || ephemeral)return;
            var now=DateTime.UtcNow;
            if(watcher==null && now>=watchAfter) {
                StartWatcher();
                // Include files created while the cache folder was unavailable.
                Interlocked.Exchange(ref preloadPending,1);
            }
            if(!prefs.CacheAppleWords || preloading || !cacheChange.IsCompleted || now<scanAfter)return;
            if(Volatile.Read(ref preloadPending)!=0 || displayedRevision!=sources.StoreRevision ||
                scannedLinks!=sources.LinkRevision)
                RunPreload(false);
        }

        void PreloadAppleWords()=>RunPreload(true);

        async void RunPreload(bool full)
        {
            if(closing || ephemeral || preloading || !prefs.CacheAppleWords || !cacheChange.IsCompleted)return;
            using var request=new CancellationTokenSource();
            preloadRequest=request;
            var token=request.Token;
            Interlocked.Exchange(ref preloadPending,0);
            preloading=true;
            menu?.RefreshAppleCache();
            try {
                if(!full)await Task.Delay(550,token);
                int revision=sources.LinkRevision;
                var result=await Task.Run(()=>sources.Preload(token,full),token);
                if(closing || token.IsCancellationRequested || preloadRequest!=request)return;
                cachedSongs=result.Stored;
                cachedLines=result.StoredLines;
                displayedRevision=result.Revision;
                scannedLinks=revision;
                if(result.Written>0)Interlocked.Exchange(ref cacheChanged,1);
            }
            catch(OperationCanceledException) {}
            catch {cachedSongs=cachedLines=-1;}
            finally {
                if(preloadRequest==request) {
                    preloadRequest=null;
                    preloading=false;
                    scanAfter=DateTime.UtcNow.AddSeconds(3);
                    if(!closing)menu?.RefreshAppleCache();
                }
            }
        }
    }
}
