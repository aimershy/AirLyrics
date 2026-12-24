using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AirLyrics
{
    internal static class BatchReportStoreTests
    {
        static void Check(bool ok,string reason)
        {
            if(!ok)throw new Exception("Batch report: "+reason);
        }

        static void CheckOrder(string root,string path,BatchMiss first,BatchMiss next)
        {
            var store=new BatchReportStore(root);
            var items=new[]{first,next};
            var entropy=Encoding.UTF8.GetBytes("AirLyrics/batch-misses-v1");
            void Seal(byte[] data)=>File.WriteAllBytes(path,
                ProtectedData.Protect(data,entropy,DataProtectionScope.CurrentUser));
            void Empty(string reason) {
                var report=store.LoadReport();
                Check(report.Items.Length==0 && report.Order.Length==0,reason);
            }
            // An independent v1 fixture has no order, marker or session.
            using(var old=new MemoryStream()) {
                using(var writer=new BinaryWriter(old,Encoding.UTF8,true)) {
                    writer.Write((ushort)1);
                    foreach(string text in new[]{first.Title,first.Artist,first.Album}) {
                        var bytes=Encoding.UTF8.GetBytes(text);
                        writer.Write((ushort)bytes.Length);
                        writer.Write(bytes);
                    }
                    writer.Write(first.Duration);
                }
                Seal(old.ToArray());
            }
            var legacy=store.LoadReport();
            Check(legacy.Items.Single().Key==first.Key && legacy.Order.Length==0 &&
                !BatchReportStore.ValidOrder(legacy.Order,legacy.Items),"v1 restores only the report");

            var other=new Track {Title="Do not store this title",Artist="Other artist",Album="Private album",
                Duration=77.125,SessionId=4511,Position=22,Playing=true};
            string a=Preferences.Hash(first.Key),b=Preferences.Hash(next.Key),
                middle=Preferences.Hash(Sources.CacheKey(other));
            var order=new[]{a,middle,b};
            Check(store.Save(items,order),"atomic ordered report");
            var restart=new BatchReportStore(root);
            var current=restart.LoadReport();
            Check(current.Order.SequenceEqual(order) && current.Items.Select(x=>x.Key).SequenceEqual(items.Select(x=>x.Key)) &&
                restart.Load().Length==2,"restore ordered report after restart");
            var original=File.ReadAllBytes(path);
            var plain=ProtectedData.Unprotect(original,entropy,DataProtectionScope.CurrentUser);
            Check(!Encoding.UTF8.GetString(plain).Contains(other.Title) &&
                !Encoding.UTF8.GetString(original).Contains(middle),"only encrypted digests for successful songs");

            foreach(var invalid in new[] {
                new[]{b,middle,a},new[]{a,middle},new[]{a,middle,middle,b},new[]{a,null,b},
                new[]{a,new string('a',32),b},new[]{a,new string('G',32),b},new[]{a,"1234",b}
            }) {
                Check(!BatchReportStore.ValidOrder(invalid,items) && !store.Save(items,invalid),
                    "reject wrong order, missing targets, duplicates and invalid digests");
            }
            Check(!store.Save(new[]{first,first},order) && File.ReadAllBytes(path).SequenceEqual(original),
                "invalid updates keep the previous encrypted report");
            // Reject a well-protected but semantically invalid payload on read too.
            Encoding.ASCII.GetBytes(b).CopyTo(plain,plain.Length-96);
            Encoding.ASCII.GetBytes(a).CopyTo(plain,plain.Length-32);
            Seal(plain);
            Empty("reversed targets cannot authorize replay");
            Seal(plain.Take(plain.Length-1).ToArray());
            Empty("truncated order");
            original[original.Length-1]^=1;
            File.WriteAllBytes(path,original);
            Empty("damaged ordered report");

            var full=Enumerable.Range(1,4096).Select(i=>i.ToString("X32")).ToArray();
            full[0]=a;full[4095]=b;
            Check(store.Save(items,full) && restart.LoadReport().Order.SequenceEqual(full) &&
                !store.Save(items,full.Concat(new[]{middle}).ToArray()) &&
                restart.LoadReport().Order.SequenceEqual(full),"queue size limit and failed replacement");
            Check(store.Save(items,Array.Empty<string>()) && restart.LoadReport().Order.Length==0 &&
                store.Save(items,order) && store.Save(items) && restart.LoadReport().Order.Length==0,
                "a list-only update cannot inherit stale order");
            Check(store.Save(items,order) && store.Save(Array.Empty<BatchMiss>(),order) && !File.Exists(path),
                "no misses removes the whole report");
            Empty("absent report returns two empty arrays");
        }

        public static void Run()
        {
            string root=Path.Combine(Path.GetTempPath(),"airlyrics-report-test-"+Guid.NewGuid().ToString("N"));
            string path=Path.Combine(root,"batch-misses.bin");
            var store=new BatchReportStore(root);
            var track=new Track {Title="Report fixture",Artist="测试歌手",Album="计时样本 🎵",Duration=123.75,
                Playing=true,SessionId=452,Position=38};
            var first=new BatchMiss(track);
            track.Title="Second sample";
            track.Album=null;
            var next=new BatchMiss(track);
            try {
                Check(store.Load().Length==0 && store.Clear() && !Directory.Exists(root),
                    "empty reads and clears never create a directory");
                Check(store.Save(new[]{first,next}),"initial save");
                var original=File.ReadAllBytes(path);
                Check(!Encoding.UTF8.GetString(original).Contains("Report fixture") &&
                    !Encoding.Unicode.GetString(original).Contains("测试歌手"),"no plaintext on disk");
                var saved=new BatchReportStore(root).Load();
                Check(saved.Length==2 && saved[0].Title=="Report fixture" && saved[0].Artist=="测试歌手" &&
                    saved[0].Album=="计时样本 🎵" && saved[0].Duration==123.75 &&
                    saved[1].Title==track.Title && saved[1].Album=="","immutable ordered snapshots after restart");
                Check(!store.Save(null) && !store.Save(new BatchMiss[]{null}) &&
                    !store.Save(new[]{new BatchMiss(new Track {Title=" ",Duration=123})}) &&
                    !store.Save(new[]{new BatchMiss(new Track {Title=new string('x',513),Duration=123})}) &&
                    !store.Save(new[]{new BatchMiss(new Track {Title="Invalid",Duration=double.NaN})}) &&
                    !store.Save(Enumerable.Repeat(first,4097).ToArray()) &&
                    File.ReadAllBytes(path).SequenceEqual(original),"invalid reports never replace the previous one");

                string neighbor=Path.Combine(root,"settings.json"),other=path+".other.tmp";
                File.WriteAllText(neighbor,"unchanged");
                File.WriteAllText(other,"unrelated");
                var blocked=new BatchReportStore(neighbor);
                Check(!blocked.Save(new[]{first}) && !blocked.Clear() && blocked.Load().Length==0,
                    "a file cannot become a report folder");
                using(var held=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None)) {
                    Check(!store.Save(new[]{next}) && !store.Clear() && store.Load().Length==0,
                        "locked report is unavailable");
                }
                Check(File.ReadAllBytes(path).SequenceEqual(original) && Directory.GetFiles(root).Length==3,
                    "failed replacement leaves no temporary file");
                Check(store.Save(Enumerable.Repeat(first,4096).ToArray()) && store.Load().Length==4096,
                    "maximum supported batch");
                Check(store.Save(new[]{next}) && store.Load().Single().Title==next.Title,
                    "new report replaces the previous batch");

                original[original.Length-1]^=1;
                File.WriteAllBytes(path,original);
                Check(store.Load().Length==0,"corrupt report returns no rows");
                File.WriteAllBytes(path,new byte[]{1,2,3});
                Check(store.Load().Length==0 && store.Save(new[]{first}),"invalid report can be replaced");
                string interrupted=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                File.Copy(path,interrupted);
                Check(store.Save(Array.Empty<BatchMiss>()) && !File.Exists(path) && !File.Exists(interrupted) &&
                    store.Load().Length==0 && store.Clear(),"empty batch clears report and abandoned writes");
                Check(store.Save(new[]{next}) && store.Clear() && !File.Exists(path) &&
                    File.ReadAllText(neighbor)=="unchanged" && File.ReadAllText(other)=="unrelated",
                    "scoped removal preserves unrelated settings and files");
                CheckOrder(root,path,first,next);
                Console.WriteLine("PASS encrypted batch report, legacy and ordered restart, limits and scoped cleanup");
            }
            finally {
                if(Directory.Exists(root)) {
                    foreach(var file in Directory.GetFiles(root))File.Delete(file);
                    Directory.Delete(root);
                }
            }
        }
    }
}
