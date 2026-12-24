using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AirLyrics
{
    // Snapshot only the fields needed to identify a missed recording.
    internal sealed class BatchMiss
    {
        public string Title {get;}
        public string Artist {get;}
        public string Album {get;}
        public double Duration {get;}
        internal Track Recording()=>new Track {Title=Title,Artist=Artist,Album=Album,Duration=Duration};
        internal string Key=>Sources.CacheKey(Recording());

        internal BatchMiss(Track t)
        {
            Title=t.Title??"";
            Artist=t.Artist??"";
            Album=t.Album??"";
            Duration=t.Duration;
        }
    }

    internal sealed class BatchReportStore
    {
        const string Name="batch-misses.bin";
        const int MaxRows=4096,MaxChars=512,MaxBytes=20*1024*1024;
        static readonly byte[] Entropy=Encoding.UTF8.GetBytes("AirLyrics/batch-misses-v1");
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static readonly Regex TempName=new Regex(@"\Abatch-misses\.bin\.[0-9a-f]{32}\.tmp\z");
        readonly string folder;
        static readonly object gate=new object();

        internal BatchReportStore(string folder) {this.folder=folder;}

        // Check existing ancestors even when the application directory is new.
        DirectoryInfo Folder()
        {
            if(string.IsNullOrWhiteSpace(folder) || Path.GetPathRoot(folder).Length!=3)throw new IOException();
            var dir=new DirectoryInfo(folder);
            if(dir.Parent==null || dir.FullName.StartsWith(@"\\",StringComparison.Ordinal))throw new IOException();
            for(var part=dir;part!=null;part=part.Parent) {
                try {
                    if((File.GetAttributes(part.FullName)&(FileAttributes.Directory|FileAttributes.ReparsePoint))
                        !=FileAttributes.Directory)throw new IOException();
                }
                catch(FileNotFoundException) {}
                catch(DirectoryNotFoundException) {}
            }
            return dir;
        }

        static bool Exists(string path)
        {
            try {
                if((File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)
                    throw new IOException();
                return true;
            }
            catch(FileNotFoundException) {return false;}
            catch(DirectoryNotFoundException) {return false;}
        }

        static void CleanTemps(DirectoryInfo dir)
        {
            foreach(var file in dir.GetFiles(Name+".*.tmp"))
                if(TempName.IsMatch(file.Name) && Exists(file.FullName))file.Delete();
        }

        static bool Valid(BatchMiss row) => row!=null && !string.IsNullOrWhiteSpace(row.Title) &&
            row.Title.Length<=MaxChars && row.Artist.Length<=MaxChars && row.Album.Length<=MaxChars &&
            row.Duration>=0 && row.Duration<=86400;

        // Lengths are bounded before any allocation. No player state, timing
        // samples, cache IDs or lyrics are included in the encrypted payload.
        static void WriteText(BinaryWriter writer,string text)
        {
            var bytes=Utf8.GetBytes(text);
            writer.Write((ushort)bytes.Length);
            writer.Write(bytes);
        }

        static string ReadText(BinaryReader reader)
        {
            int size=reader.ReadUInt16();
            if(size>MaxChars*3)throw new InvalidDataException();
            var bytes=reader.ReadBytes(size);
            if(bytes.Length!=size)throw new EndOfStreamException();
            return Utf8.GetString(bytes);
        }

        internal BatchMiss[] Load()
        {
            lock(gate)try {
                string path=Path.Combine(Folder().FullName,Name);
                if(!Exists(path))return Array.Empty<BatchMiss>();
                using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
                if(input.Length<=0 || input.Length>MaxBytes)return Array.Empty<BatchMiss>();
                using var cipher=new BinaryReader(input);
                var plain=ProtectedData.Unprotect(cipher.ReadBytes((int)input.Length),Entropy,DataProtectionScope.CurrentUser);
                using var data=new MemoryStream(plain,false);
                using var reader=new BinaryReader(data);
                int count=reader.ReadUInt16();
                if(count==0 || count>MaxRows)return Array.Empty<BatchMiss>();
                var result=new BatchMiss[count];
                for(int i=0;i<count;i++) {
                    result[i]=new BatchMiss(new Track {
                        Title=ReadText(reader),Artist=ReadText(reader),Album=ReadText(reader),Duration=reader.ReadDouble()
                    });
                    if(!Valid(result[i]))return Array.Empty<BatchMiss>();
                }
                return data.Position==data.Length ? result : Array.Empty<BatchMiss>();
            }
            catch {return Array.Empty<BatchMiss>();}
        }

        internal bool Save(IReadOnlyList<BatchMiss> misses)
        {
            lock(gate)try {
                int count=misses?.Count??-1;
                if(count<0 || count>MaxRows)return false;
                if(count==0)return Clear();
                using var data=new MemoryStream();
                using(var writer=new BinaryWriter(data,Utf8,true)) {
                    writer.Write((ushort)count);
                    for(int i=0;i<count;i++) {
                        var row=misses[i];
                        if(!Valid(row))return false;
                        WriteText(writer,row.Title);
                        WriteText(writer,row.Artist);
                        WriteText(writer,row.Album);
                        writer.Write(row.Duration);
                    }
                }
                var bytes=ProtectedData.Protect(data.ToArray(),Entropy,DataProtectionScope.CurrentUser);
                if(bytes.Length>MaxBytes)return false;
                var dir=Folder();
                if(!dir.Exists) {
                    Directory.CreateDirectory(dir.FullName);
                    dir=Folder();
                }
                string path=Path.Combine(dir.FullName,Name);
                bool replace=Exists(path);
                CleanTemps(dir);
                string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                bool created=false;
                try {
                    using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                        created=true;
                        output.Write(bytes,0,bytes.Length);
                        output.Flush(true);
                    }
                    if(!Exists(temp) || Exists(path)!=replace)return false;
                    if(replace)File.Replace(temp,path,null);
                    else File.Move(temp,path);
                    created=false;
                    return true;
                }
                finally {if(created && Exists(temp))File.Delete(temp);}
            }
            catch {return false;}
        }

        internal bool Clear()
        {
            lock(gate)try {
                var dir=Folder();
                string path=Path.Combine(dir.FullName,Name);
                if(Exists(path))File.Delete(path);
                if(dir.Exists)CleanTemps(dir);
                return true;
            }
            catch {return false;}
        }
    }
}
