using System;
using System.Linq;
using System.Threading;

namespace AirLyrics
{
    internal static class WordTimingTests
    {
        static void Check(bool ok,string label)
        {
            if(!ok)throw new Exception("Word timing: "+label);
        }

        static MatchResult Sample(bool donor,bool extra=false)
        {
            var text=new[]{"风吹过山坡","北岸有轻舟","今夜微风送走湖面最后一盏灯","一路向东方","晨光映满窗"};
            var song=new Lyrics { Id=donor?"":"103",Duration=55 };
            for(int i=0;i<text.Length;i++) {
                double start=5+10*i+(donor?.5:0);
                string row=text[i];
                if(!donor && i==0)row="風吹過， 山坡";
                if(donor && i==2 && extra)row=row.Insert(2,"呀");
                var line=new Line {Start=start,End=start+7,Text=row};
                if(!donor)line.Translation="line "+i;
                if(donor)for(int j=0;j<row.Length;j++)line.Words.Add(new Word {
                    Index=j,Length=1,Start=start+j*.4,End=start+j*.4+(j%2==0?.1:.36)
                });
                song.Lines.Add(line);
            }
            return new MatchResult(song,donor?"酷狗音乐":"Apple Music");
        }

        internal static void Run()
        {
            var apple=Sample(false);
            var donor=Sample(true,true);
            var early=new MatchResult(Sample(false).Song,"AMLL");
            var late=Sources.CalibrateAgainstApple(early,apple);
            Check(late.Source=="Apple Music" && Sources.NeedsWords(late),"retry when native line timing arrives late");
            var next=Sources.AttachWords(apple,donor);
            Check(next.Source=="酷狗音乐" && next.TimedLines==5 && !next.Partial,"complete word coverage");
            Check(next.Song.Id=="103" && next.Song.Lines[0].Translation=="line 0" &&
                next.Song.Lines[0].Text=="風吹過， 山坡" && next.Song.Lines[0].Words[3].Index==5,
                "Apple identity, script, punctuation and translation");
            Check(next.Song.Lines[2].Words.Count==apple.Song.Lines[2].Text.Length &&
                Math.Abs(next.Song.Lines[2].Words[2].Start-26.2)<.001,"skip an extra donor syllable without interpolation");
            Check(apple.Song.Lines[0].Words.Count==0 && Math.Abs(donor.Song.Lines[0].Words[0].Start-5.5)<.001,
                "no source mutation");
            Check(!Sources.NeedsWords(next) && Sources.NeedsWords(apple),"avoid repeat requests");
            var line=apple.Song.Lines[1];
            line.Words.Add(new Word{Index=0,Length=2,Start=15,End=15.8});
            line.Words.Add(new Word{Index=2,Length=3,Start=16.4,End=17});
            var mixed=new MatchResult(apple.Song,"Apple Music");
            Check(mixed.Partial && Sources.NeedsWords(mixed),"partially timed Apple lyrics");
            var filled=Sources.AttachWords(mixed,donor);
            Check(filled.TimedLines==5 && filled.Song.Lines[1].Words[1].Start==16.4,"keep existing Apple stamps");
            var manual=new MatchResult(apple.Song,"本地文件");
            Check(!Sources.NeedsWords(manual) && Sources.AttachWords(manual,donor)==manual,"manual lyrics win");
            var unrelated=Sample(true);
            foreach(var row in unrelated.Song.Lines)row.Text=new string('猫',row.Text.Length);
            Check(Sources.AttachWords(mixed,unrelated)==mixed,"reject unrelated recording");
            Check(Sources.AttachWords(mixed,null)==mixed,"retain lyrics on miss");

            var track=Track.From("Test track","Test credit","local album");
            track.Duration=55;
            const string catalog=@"{""results"":[{""trackId"":103,""artistName"":""合成歌手"",""trackName"":""窗边"",""trackTimeMillis"":55400}]}";
            Check(Sources.LocalName(catalog,track,"103").Title=="窗边" &&
                Sources.LocalName(catalog,track,"104").Title==track.Title,"localize only a verified catalog ID");
            const string hash="12345678901234567890123456789012";
            const string json=@"{""status"":1,""data"":{""lists"":[{""FileHash"":"""+hash+@""",""SongName"":""窗边 (3D环绕版)"",""SingerName"":""合成歌手"",""Duration"":55}]}}";
            Check(KugouWords.Pick(json,"窗边","合成歌手",55)==hash &&
                KugouWords.Pick(json.Replace("3D环绕版","Live"),"窗边","合成歌手",55)==null &&
                KugouWords.Pick(json,"窗边","另一个歌手",55)==null &&
                KugouWords.Pick(json,"窗边","合成歌手",90)==null,"recording filter");
            using var cts=new CancellationTokenSource();
            cts.Cancel();
            try {
                new Sources().AddWords(track,mixed,false,cts.Token).GetAwaiter().GetResult();
                throw new Exception("cancelled search ran");
            } catch(OperationCanceledException) { }
            Console.WriteLine("PASS localized metadata, alternate word clocks, punctuation, extra syllables, partial and cancelled lookups");
        }
    }
}
