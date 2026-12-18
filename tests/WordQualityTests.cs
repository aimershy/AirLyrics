using System;

namespace AirLyrics
{
    internal static class WordQualityTests
    {
        static void Check(bool ok, string message)
        {
            if(!ok) throw new Exception("Word quality: "+message);
        }

        static Line Phrase(int row, bool regular, bool pause=false)
        {
            var line=new Line { Start=row*10, Text="测试风铃迎来清晨" };
            double step=.3373+row*.0177, time=line.Start;
            for(int j=0;j<line.Text.Length;j++) {
                if(j==3) time+=pause ? .713 : step;
                double next=time+(regular ? step : .11+(j%4)*.074);
                line.Words.Add(new Word { Index=j, Length=1, Start=Math.Round(time,3), End=Math.Round(next,3) });
                time=next;
            }
            line.End=time;
            return line;
        }

        internal static void Run()
        {
            Check(!WordQuality.Credible(null) && !WordQuality.HasWords(null),"empty input");
            var tagged=Lyrics.ParseLrc("[00:01]<00:01>整行一个时间<00:04>\n[00:05]第二行");
            Check(!WordQuality.HasWords(tagged.Lines[0]) && !WordQuality.Credible(tagged),"one tag for whole line");
            var same=Lyrics.ParseLrc("[00:01]<00:01>单<00:01>调<00:02>");
            Check(!WordQuality.HasWords(same.Lines[0]),"identical start stamps");
            var invalid=new Line { Text="a !", Words={
                new Word {Index=0,Length=1,Start=1,End=2}, new Word {Index=1,Length=1,Start=2,End=3},
                new Word {Index=2,Length=1,Start=3,End=4}, new Word {Index=3,Length=int.MaxValue,Start=4,End=5} } };
            Check(!WordQuality.HasWords(invalid),"spaces, punctuation and invalid ranges");
            var shortSong=Lyrics.ParseLrc("[00:01]<00:01>Go <00:01.46>home<00:03>\n[00:04]");
            Check(WordQuality.HasWords(shortSong.Lines[0]) && WordQuality.Credible(shortSong),"two words and silent cue");

            var grid=new Lyrics();
            var sparse=new Lyrics();
            var music=new Lyrics();
            var pauses=new Lyrics();
            var fragments=new Lyrics();
            for(int i=0;i<12;i++) {
                grid.Lines.Add(Phrase(i,i!=11));
                sparse.Lines.Add(i<3 ? Phrase(i,false) : new Line {Text="整行未标时间"});
                music.Lines.Add(Phrase(i,i<5));
                pauses.Lines.Add(Phrase(i,true,true));
                var few=Phrase(i,false);
                few.Words.RemoveRange(2,6);
                fragments.Lines.Add(few);
            }
            Check(!WordQuality.Credible(grid),"machine-divided rows with rounding and occasional double slots");
            Check(!WordQuality.Credible(sparse),"few tagged rows");
            Check(!WordQuality.Credible(fragments),"token stamps cover too little text");
            Check(WordQuality.Credible(music),"natural mix of even and irregular phrases");
            Check(WordQuality.Credible(pauses),"equal notes separated by genuine rests");
            Console.WriteLine("PASS word coverage, invalid stamps, synthetic timing grids and musical rests");
        }
    }
}
