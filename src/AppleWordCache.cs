using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    // Sources verifies the recording and the Apple ID before using this store.
    // Never persist merged, calibrated or estimated timings here.
    internal sealed class AppleWordCache
    {
        const int MaxFile=1024*1024, MaxSongs=4096, MaxTotal=256*1024*1024;
        const int MaxLineSongs=1024, MaxLineTotal=32*1024*1024;
        readonly string folder,prefix;
        readonly bool lineOnly;
        readonly Regex owned;
        readonly int maxSongs,maxBytes;
        // Sources serializes access. Build the oldest-first index once per directory
        // generation so a full store still takes O(log n) work per insertion.
        SortedSet<(DateTime Written,string Path,long Size)> entries;
        DateTime changed;
        long total;

        internal AppleWordCache(string folder) : this(folder,MaxSongs,MaxTotal) {}

        internal AppleWordCache(string folder,int maxSongs,int maxBytes) : this(folder,maxSongs,maxBytes,false) {}

        AppleWordCache(string folder,int maxSongs,int maxBytes,bool lineOnly)
        {
            this.folder=folder;
            this.lineOnly=lineOnly;
            prefix=lineOnly ? "apple-lines-v1-" : "apple-words-v1-";
            owned=new Regex(@"\A"+prefix+@"[0-9A-F]{32}\.bin(?:\.[0-9a-f]{32}\.tmp)?\z");
            this.maxSongs=Math.Max(1,Math.Min(maxSongs,MaxSongs));
            this.maxBytes=Math.Max(1,Math.Min(maxBytes,MaxTotal));
        }

        // Line-only originals have their own quota, namespace and DPAPI entropy.
        // A word cache may be cleared independently without traversing this folder.
        internal AppleWordCache LineStore() => lineOnly ? this :
            new AppleWordCache(folder,MaxLineSongs,MaxLineTotal,true);

        static bool ValidId(string id) => id!=null && id.Length<=19 &&
            long.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out long number) &&
            number>0 && id==number.ToString(CultureInfo.InvariantCulture);

        byte[] Entropy(string id) => Encoding.UTF8.GetBytes("AirLyrics/"+prefix+id);
        static JavaScriptSerializer Serializer() => new JavaScriptSerializer {
            MaxJsonLength=MaxFile,RecursionLimit=10
        };

        bool Valid(string id,Lyrics song)
        {
            if(song?.Id!=id || !(song.Duration>0 && song.Duration<=86400) ||
                song.Lines==null || song.Lines.Count==0 || song.Lines.Count>20000)return false;
            double start=0;
            foreach(var line in song.Lines) {
                if(line==null || string.IsNullOrEmpty(line.Text) || line.Words==null ||
                    !(line.Start>=start && line.End>line.Start && line.End<=86400))return false;
                if(lineOnly && (line.Words.Count!=0 || string.IsNullOrWhiteSpace(line.Text) ||
                    line.Text.Length>16384 || line.Translation?.Length>16384))return false;
                start=line.Start;
                double onset=0;
                int next=0;
                foreach(var word in line.Words) {
                    if(word==null || word.Index<next || word.Length<1 ||
                        word.Index>line.Text.Length-word.Length ||
                        !(word.Start>=onset && word.End>word.Start && word.End<=86400))return false;
                    onset=word.Start;
                    next=word.Index+word.Length;
                }
            }
            return lineOnly || song.Lines.Any(WordQuality.HasWords);
        }

        // A dense, evenly divided grid can have more tags than genuine timing.
        (bool Credible,int Timed,int Words,int Translated) Quality(Lyrics song) =>
            (!lineOnly && WordQuality.Credible(song),lineOnly ? song.Lines.Count : song.Lines.Count(WordQuality.HasWords),
                song.Lines.Sum(l=>l.Words.Count),
                song.Lines.Count(l=>!string.IsNullOrWhiteSpace(l.Translation)));

        // Reject junctions in the entire path, including an existing parent of a new directory.
        DirectoryInfo Folder(bool create)
        {
            if(string.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder))return null;
            var dir=new DirectoryInfo(folder);
            if(dir.Parent==null || dir.FullName.StartsWith(@"\\",StringComparison.Ordinal))return null;
            if(lineOnly)dir=new DirectoryInfo(Path.Combine(dir.FullName,"lines"));
            for(var part=dir;part!=null;part=part.Parent) {
                try {
                    if((File.GetAttributes(part.FullName)&(FileAttributes.Directory|FileAttributes.ReparsePoint))
                        !=FileAttributes.Directory)return null;
                }
                catch(FileNotFoundException) when(create) {}
                catch(DirectoryNotFoundException) when(create) {}
            }
            if(create)Directory.CreateDirectory(dir.FullName);
            return dir;
        }

        string PathFor(DirectoryInfo dir,string id) =>
            Path.Combine(dir.FullName,prefix+Preferences.Hash(id)+".bin");

        static bool Regular(string path) =>
            (File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory))==0;

        IEnumerable<FileInfo> Files(DirectoryInfo dir,bool includeTemps=false) =>
            dir.EnumerateFiles(prefix+"*").Where(f=>(includeTemps || f.Extension==".bin") &&
                owned.IsMatch(f.Name) && !f.Attributes.HasFlag(FileAttributes.ReparsePoint));

        static (DateTime Written,string Path,long Size) Item(FileInfo file) =>
            (file.LastWriteTimeUtc,file.FullName,file.Length);

        void Index(DirectoryInfo dir,FileInfo prior=null)
        {
            dir.Refresh();
            var stamp=dir.LastWriteTimeUtc;
            if(entries!=null && stamp==changed && (prior==null || entries.Contains(Item(prior))))return;
            var next=new SortedSet<(DateTime Written,string Path,long Size)>();
            long sum=0;
            foreach(var file in Files(dir)) {
                if(next.Add(Item(file)))sum+=file.Length;
            }
            entries=next;
            total=sum;
            changed=stamp;
        }

        internal int Count()
        {
            try {
                var dir=Folder(false);
                if(dir==null)return 0;
                Index(dir);
                return entries.Count;
            }
            catch {entries=null;return 0;}
        }

        internal bool Any()
        {
            try {
                var dir=Folder(false);
                return dir!=null && Files(dir).Any();
            }
            catch {return false;}
        }

        // A cheap prefetch hint only. Load still checks DPAPI integrity, ID and timings.
        internal bool Contains(string id)
        {
            try {
                if(!ValidId(id))return false;
                var dir=Folder(false);
                if(dir==null)return false;
                var file=new FileInfo(PathFor(dir,id));
                return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                    file.Length>0 && file.Length<=MaxFile;
            }
            catch {return false;}
        }

        Lyrics Read(string path,string id)
        {
            using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            if(input.Length<=0 || input.Length>MaxFile)return null;
            using var reader=new BinaryReader(input);
            var bytes=reader.ReadBytes((int)input.Length);
            try {
                var plain=ProtectedData.Unprotect(bytes,Entropy(id),DataProtectionScope.CurrentUser);
                if(plain.Length>MaxFile)return null;
                var song=Serializer().Deserialize<Lyrics>(Encoding.UTF8.GetString(plain));
                return Valid(id,song) ? song : null;
            }
            catch(CryptographicException) {return null;}
            catch(ArgumentException) {return null;}
            catch(InvalidOperationException) {return null;}
        }

        internal Lyrics Load(string id)
        {
            try {
                if(!ValidId(id))return null;
                var dir=Folder(false);
                if(dir==null)return null;
                string path=PathFor(dir,id);
                return Regular(path) ? Read(path,id) : null;
            }
            catch {return null;}
        }

        // Exclude the entry being replaced. Recheck each eviction candidate against
        // its current metadata before deleting it, and abort if it was swapped out.
        void MakeRoom(FileInfo prior,int size)
        {
            if(prior!=null) {
                if(!entries.Remove(Item(prior)))throw new IOException();
                total-=prior.Length;
            }
            while(entries.Count>=maxSongs || total>maxBytes-size) {
                var oldest=entries.Min;
                var file=new FileInfo(oldest.Path);
                if(!Regular(oldest.Path) || Item(file)!=oldest)throw new IOException();
                file.Delete();
                entries.Remove(oldest);
                total-=oldest.Size;
            }
        }

        internal bool Save(string id,Lyrics song,bool preloading=false)
        {
            try {
                if(!ValidId(id) || !Valid(id,song))return false;
                var dir=Folder(true);
                if(dir==null)return false;
                string path=PathFor(dir,id);
                var old=new FileInfo(path);
                if(old.Exists) {
                    if(!Regular(path) || old.Attributes.HasFlag(FileAttributes.ReadOnly))return false;
                    var prior=Read(path,id);
                    if(prior!=null && Quality(prior).CompareTo(Quality(song))>=0)return false;
                } else {
                    if(Directory.Exists(path))return false;
                    old=null;
                }
                var plain=Encoding.UTF8.GetBytes(Serializer().Serialize(song));
                if(plain.Length>MaxFile)return false;
                var bytes=ProtectedData.Protect(plain,Entropy(id),DataProtectionScope.CurrentUser);
                if(bytes.Length>MaxFile || bytes.Length>maxBytes)return false;
                Index(dir,old);
                // Backfill scans run newest first. Only an active playback
                // match may evict another recording to make room.
                if(preloading && ((old==null && entries.Count>=maxSongs) ||
                    total-(old?.Length??0)>maxBytes-bytes.Length))return false;
                string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                bool written=false;
                try {
                    using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                        written=true;
                        stream.Write(bytes,0,bytes.Length);
                    }
                    if(old!=null && (!Regular(path) || Item(new FileInfo(path))!=Item(old)))
                        throw new IOException();
                    MakeRoom(old,bytes.Length);
                    if(old!=null) {
                        File.Replace(temp,path,null);
                    } else File.Move(temp,path);
                    written=false;
                }
                finally {if(written && Regular(temp))File.Delete(temp);}
                entries.Add(Item(new FileInfo(path)));
                total+=bytes.Length;
                dir.Refresh();
                changed=dir.LastWriteTimeUtc;
                return true;
            }
            catch {entries=null;return false;}
        }

        internal bool Remove(string id)
        {
            try {
                if(!ValidId(id))return false;
                var dir=Folder(false);
                if(dir==null)return false;
                var file=new FileInfo(PathFor(dir,id));
                if(!file.Exists || !Regular(file.FullName) || file.IsReadOnly)return false;
                var entry=Item(file);
                bool indexed=entries!=null && dir.LastWriteTimeUtc==changed;
                file.Delete();
                if(indexed && entries.Remove(entry)) {
                    total-=entry.Size;
                    dir.Refresh();
                    changed=dir.LastWriteTimeUtc;
                } else entries=null;
                return true;
            }
            catch {entries=null;return false;}
        }

        // Only our own flat namespace is eligible, including interrupted encrypted writes.
        internal void Clear()
        {
            entries=null;
            try {
                var dir=Folder(false);
                if(dir==null)return;
                foreach(var file in Files(dir,true).ToArray()) {
                    try {if(Regular(file.FullName))file.Delete();}catch {}
                }
            } catch {}
        }
    }
}
