using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AirLyrics
{
    internal sealed partial class Sources
    {
        internal sealed class PreloadResult
        {
            internal int Files,Eligible,Written,Stored,StoredLines,Revision;
        }

        // Independent of the current track. Never use a lyric resource ID, a file
        // date, a matching duration or a title fragment as proof of a catalog ID.
        // The only inputs are the player's own recognized JSON files and already
        // verified recording links. This path never opens a session or a URL.
        int storeRevision,storeGeneration,linkRevision;
        readonly SemaphoreSlim scanLock=new SemaphoreSlim(1,1);
        // A parsed line-only document need not be reopened on every file event.
        // A missing catalog ID, on the other hand, can become known later.
        readonly Dictionary<string,(long Size,DateTime Modified,int? Links)> preloaded=
            new Dictionary<string,(long,DateTime,int?)>(StringComparer.OrdinalIgnoreCase);

        internal int StoreRevision => Volatile.Read(ref storeRevision);
        internal int LinkRevision => Volatile.Read(ref linkRevision);

        internal int WordCount()
        {
            lock(cacheGate)return cacheEnabled && wordCache!=null ? wordCache.Count() : 0;
        }

        internal int LineCount()
        {
            lock(cacheGate)return cacheEnabled && lineCache!=null ? lineCache.Count() : 0;
        }

        bool HasPrivateLyrics()
        {
            lock(cacheGate)return cacheEnabled && wordCache!=null && (wordCache.Any() || lineCache.Any());
        }

        // All writes are serialized with Clear. A new entry invalidates negative
        // lookups (a song may already be playing when the batch reaches it).
        bool StoreWords(Lyrics song,bool preloading=false)
        {
            if(!cacheEnabled || wordCache==null)return false;
            bool written=wordCache.Save(song.Id,song,preloading);
            // Retire the line copy only after the same ID can be read back as
            // usable original word timing, including after an interrupted upgrade.
            bool retired=lineCache.Contains(song.Id) && WordQuality.Credible(wordCache.Load(song.Id)) &&
                lineCache.Remove(song.Id);
            if(written || retired)storeRevision++;
            return written;
        }

        internal async Task<PreloadResult> Preload(CancellationToken token,bool full=true)
        {
            var result=new PreloadResult();
            token.ThrowIfCancellationRequested();
            int generation;
            lock(cacheGate) {
                if(!cacheEnabled || wordCache==null)return result;
                generation=storeGeneration;
            }
            await scanLock.WaitAsync(token).ConfigureAwait(false);
            try {
                var candidates=Files(cacheRoot,token).Where(f=>f.Length>10 && f.Length<4194304)
                    .OrderByDescending(f=>f.LastWriteTimeUtc).ToArray();
                HashSet<long> links;
                int revision;
                lock(gate) {
                    links=new HashSet<long>(AppleLinks().Values);
                    revision=linkRevision;
                }
                var eligible=new HashSet<string>();
                var written=new HashSet<string>();
                if(full || preloaded.Count>candidates.Length+512)preloaded.Clear();
                foreach(var file in candidates) {
                    token.ThrowIfCancellationRequested();
                    if(!cacheEnabled || generation!=Volatile.Read(ref storeGeneration))break;
                    if(eligible.Count>=4096)break;
                    var stamp=(file.Length,file.LastWriteTimeUtc);
                    if(!full && preloaded.TryGetValue(file.FullName,out var seen) &&
                        seen.Size==stamp.Length && seen.Modified==stamp.LastWriteTimeUtc &&
                        (!seen.Links.HasValue || seen.Links.Value==revision))continue;
                    if(++result.Files%8==0)await Task.Delay(18,token).ConfigureAwait(false);
                    try {
                        if((File.GetAttributes(file.FullName)&FileAttributes.ReparsePoint)!=0)continue;
                        Lyrics song;
                        string catalog;
                        using(var input=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,
                            FileShare.ReadWrite|FileShare.Delete)) {
                            if(input.Length!=stamp.Length)continue;
                            using var reader=new StreamReader(input,Encoding.UTF8);
                            song=Lyrics.ParseApple(reader.ReadToEnd(),out catalog);
                        }
                        if(song==null)continue;
                        file.Refresh();
                        if(!file.Exists || file.Length!=stamp.Length || file.LastWriteTimeUtc!=stamp.LastWriteTimeUtc ||
                            file.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
                        if(!song.Lines.Any(WordQuality.HasWords) ||
                            !long.TryParse(song.Id,NumberStyles.None,CultureInfo.InvariantCulture,out var number) ||
                            number<=0 || song.Id!=number.ToString(CultureInfo.InvariantCulture)) {
                            preloaded[file.FullName]=(stamp.Length,stamp.LastWriteTimeUtc,null);
                            continue;
                        }
                        if(catalog!=song.Id && !links.Contains(number)) {
                            preloaded[file.FullName]=(stamp.Length,stamp.LastWriteTimeUtc,revision);
                            continue;
                        }
                        eligible.Add(song.Id);
                        lock(cacheGate) {
                            token.ThrowIfCancellationRequested();
                            if(!cacheEnabled || generation!=storeGeneration)break;
                            if(StoreWords(song,true))written.Add(song.Id);
                            if(wordCache.Contains(song.Id))preloaded[file.FullName]=(stamp.Length,stamp.LastWriteTimeUtc,null);
                        }
                    } catch(OperationCanceledException) {throw;}
                    catch { /* A damaged or half-written file cannot block the rest. */ }
                }
                result.Eligible=eligible.Count;
                result.Written=written.Count;
                lock(cacheGate) {
                    result.Stored=WordCount();
                    result.StoredLines=LineCount();
                    result.Revision=storeRevision;
                }
                return result;
            }
            finally {scanLock.Release();}
        }
    }
}
