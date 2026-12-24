using System;
using System.IO;
using System.Linq;
using System.Text;

namespace AirLyrics
{
    internal static class BatchReportStoreTests
    {
        static void Check(bool ok,string reason)
        {
            if(!ok)throw new Exception("Batch report: "+reason);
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
                Console.WriteLine("PASS encrypted batch report, limits, replacement, corruption and scoped cleanup");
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
