using System;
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
        const int MaxFile=1024*1024, MaxSongs=512, MaxTotal=64*1024*1024;
        const string Prefix="apple-words-v1-";
        static readonly Regex Owned=new Regex(@"\A"+Prefix+@"[0-9A-F]{32}\.bin(?:\.[0-9a-f]{32}\.tmp)?\z");
        readonly string folder;

        internal AppleWordCache(string folder) { this.folder=folder; }

        static bool ValidId(string id) => id!=null && id.Length<=19 &&
            long.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out long number) &&
            number>0 && id==number.ToString(CultureInfo.InvariantCulture);

        static byte[] Entropy(string id) => Encoding.UTF8.GetBytes("AirLyrics/"+Prefix+id);
        static JavaScriptSerializer Serializer() => new JavaScriptSerializer {
            MaxJsonLength=MaxFile,RecursionLimit=10
        };

        static bool Valid(string id,Lyrics song)
        {
            if(song?.Id!=id || !(song.Duration>0 && song.Duration<=86400) ||
                song.Lines==null || song.Lines.Count>20000)return false;
            double start=0;
            foreach(var line in song.Lines) {
                if(line==null || string.IsNullOrEmpty(line.Text) || line.Words==null ||
                    !(line.Start>=start && line.End>line.Start && line.End<=86400))return false;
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
            return song.Lines.Any(WordQuality.HasWords);
        }

        static (int Timed,int Words,int Translated) Quality(Lyrics song) =>
            (song.Lines.Count(WordQuality.HasWords),song.Lines.Sum(l=>l.Words.Count),
                song.Lines.Count(l=>!string.IsNullOrWhiteSpace(l.Translation)));

        // Reject junctions in the entire path, including an existing parent of a new directory.
        DirectoryInfo Folder(bool create)
        {
            if(string.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder))return null;
            var dir=new DirectoryInfo(folder);
            if(dir.Parent==null || dir.FullName.StartsWith(@"\\",StringComparison.Ordinal))return null;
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

        static string PathFor(DirectoryInfo dir,string id) =>
            Path.Combine(dir.FullName,Prefix+Preferences.Hash(id)+".bin");

        static bool Regular(string path) =>
            (File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory))==0;

        static Lyrics Read(string path,string id)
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

        internal void Save(string id,Lyrics song)
        {
            try {
                if(!ValidId(id) || !Valid(id,song))return;
                var dir=Folder(true);
                if(dir==null)return;
                string path=PathFor(dir,id);
                bool exists=File.Exists(path);
                if(exists) {
                    if(!Regular(path))return;
                    var prior=Read(path,id);
                    if(prior!=null && Quality(prior).CompareTo(Quality(song))>=0)return;
                }
                var plain=Encoding.UTF8.GetBytes(Serializer().Serialize(song));
                if(plain.Length>MaxFile)return;
                var bytes=ProtectedData.Protect(plain,Entropy(id),DataProtectionScope.CurrentUser);
                if(bytes.Length>MaxFile)return;
                string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                bool written=false;
                try {
                    using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                        written=true;
                        stream.Write(bytes,0,bytes.Length);
                    }
                    if(exists) {
                        if(!Regular(path))return;
                        File.Replace(temp,path,null);
                    } else File.Move(temp,path);
                    written=false;
                }
                finally {if(written && Regular(temp))File.Delete(temp);}
                Trim(path);
            }
            catch { /* Disk or DPAPI failure must not affect live lyrics. */ }
        }

        // Only our own flat namespace is eligible, including interrupted encrypted writes.
        void Trim(string keep)
        {
            var dir=Folder(false);
            if(dir==null)return;
            long total=0;
            int count=0;
            var files=dir.EnumerateFiles(Prefix+"*").Where(f=>Owned.IsMatch(f.Name) &&
                !f.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .OrderByDescending(f=>f.FullName==keep).ThenByDescending(f=>f.LastWriteTimeUtc);
            foreach(var file in files) {
                if(keep!=null && file.Extension==".bin" && count<MaxSongs && file.Length<=MaxTotal-total) {
                    total+=file.Length;
                    count++;
                    continue;
                }
                try {if(Regular(file.FullName))file.Delete();}catch {}
            }
        }

        internal void Clear()
        {
            try {Trim(null);}catch {}
        }
    }
}
