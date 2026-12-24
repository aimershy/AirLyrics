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
        internal string Fingerprint {get;}

        internal BatchMiss(Track t)
        {
            Title=t.Title??"";
            Artist=t.Artist??"";
            Album=t.Album??"";
            Duration=t.Duration;
            Fingerprint=Preferences.Hash(Key);
        }
    }

    internal sealed class BatchReportStore
    {
        const string Name="batch-misses.bin";
        const int MaxRows=4096,MaxChars=512,MaxBytes=20*1024*1024;
        // v1 starts with the miss count (1..4096). The marker and ordered
        // digests are inside the same authenticated DPAPI envelope as the rows.
        const ushort WithOrder=0xA102;
        const int DigestLength=32;
        static readonly Regex Digest=new Regex(@"\A[0-9A-F]{32}\z");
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

        internal static bool ValidOrder(IReadOnlyList<string> order,IReadOnlyList<BatchMiss> items)
        {
            if(order==null || items==null || items.Count<1 || order.Count<items.Count ||
                order.Count>MaxRows)return false;
            var positions=new Dictionary<string,int>(StringComparer.Ordinal);
            for(int i=0;i<order.Count;i++) {
                string key=order[i];
                if(key==null || key.Length!=DigestLength || !Digest.IsMatch(key) ||
                    positions.ContainsKey(key))return false;
                positions.Add(key,i);
            }
            int previous=-1;
            foreach(var item in items) {
                if(!Valid(item) || !positions.TryGetValue(item.Fingerprint,out int at) ||
                    at<=previous)return false;
                previous=at;
            }
            return true;
        }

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

        internal BatchMiss[] Load()=>LoadReport().Items;

        internal (BatchMiss[] Items,string[] Order) LoadReport()
        {
            var empty=(Array.Empty<BatchMiss>(),Array.Empty<string>());
            lock(gate)try {
                string path=Path.Combine(Folder().FullName,Name);
                if(!Exists(path))return empty;
                using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
                if(input.Length<=0 || input.Length>MaxBytes)return empty;
                using var cipher=new BinaryReader(input);
                var plain=ProtectedData.Unprotect(cipher.ReadBytes((int)input.Length),Entropy,DataProtectionScope.CurrentUser);
                using var data=new MemoryStream(plain,false);
                using var reader=new BinaryReader(data);
                int count=reader.ReadUInt16();
                bool ordered=count==WithOrder;
                if(ordered)count=reader.ReadUInt16();
                if(count==0 || count>MaxRows)return empty;
                var result=new BatchMiss[count];
                for(int i=0;i<count;i++) {
                    result[i]=new BatchMiss(new Track {
                        Title=ReadText(reader),Artist=ReadText(reader),Album=ReadText(reader),Duration=reader.ReadDouble()
                    });
                    if(!Valid(result[i]))return empty;
                }
                if(!ordered)return data.Position==data.Length ? (result,Array.Empty<string>()) : empty;
                int size=reader.ReadUInt16();
                if(size<count || size>MaxRows || data.Length-data.Position!=size*DigestLength)return empty;
                var order=new string[size];
                for(int i=0;i<size;i++)order[i]=Utf8.GetString(reader.ReadBytes(DigestLength));
                return ValidOrder(order,result) ? (result,order) : empty;
            }
            catch {return empty;}
        }

        internal bool Save(IReadOnlyList<BatchMiss> misses)=>Save(misses,null);

        internal bool Save(IReadOnlyList<BatchMiss> misses,IReadOnlyList<string> order)
        {
            lock(gate)try {
                int count=misses?.Count??-1;
                if(count<0 || count>MaxRows)return false;
                if(count==0)return Clear();
                int size=order?.Count??0;
                if(size<0 || size>MaxRows)return false;
                var rows=new BatchMiss[count];
                for(int i=0;i<count;i++) {
                    rows[i]=misses[i];
                    if(!Valid(rows[i]))return false;
                }
                var keys=new string[size];
                for(int i=0;i<size;i++)keys[i]=order[i];
                if(size!=0 && !ValidOrder(keys,rows))return false;
                using var data=new MemoryStream();
                using(var writer=new BinaryWriter(data,Utf8,true)) {
                    if(size!=0)writer.Write(WithOrder);
                    writer.Write((ushort)count);
                    foreach(var row in rows) {
                        WriteText(writer,row.Title);
                        WriteText(writer,row.Artist);
                        WriteText(writer,row.Album);
                        writer.Write(row.Duration);
                    }
                    if(size!=0) {
                        writer.Write((ushort)size);
                        foreach(string key in keys)writer.Write(Utf8.GetBytes(key));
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
