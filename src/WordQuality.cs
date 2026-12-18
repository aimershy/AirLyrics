using System;

namespace AirLyrics
{
    // A provider's "word" flag may only describe the file format. Examine the
    // actual timed text before promoting it over the player's existing lyrics.
    internal static class WordQuality
    {
        static int Letters(string text, int index, int length)
        {
            int count=0;
            for(int i=index; i<index+length; i++)
                if(char.IsLetterOrDigit(text,i)) count++;
            return count;
        }

        static int Inspect(Line line, out int covered, out bool grid, bool quick=false)
        {
            covered=0;
            grid=false;
            if(string.IsNullOrWhiteSpace(line?.Text) || line.Words==null || line.Words.Count<2) return 0;
            double prior=-1, unit=0;
            int next=0, count=0;
            foreach(var w in line.Words) {
                if(w==null || w.Index<next || w.Length<=0 || w.Index>line.Text.Length-w.Length ||
                    !(w.Start>=0 && w.Start>prior && w.End>w.Start && w.End<double.PositiveInfinity)) continue;
                int letters=Letters(line.Text,w.Index,w.Length);
                if(letters==0) continue;
                next=w.Index+w.Length;
                covered+=letters;
                count++;
                if(quick && count>=2) return count;
                if(count==1) {
                    unit=w.End-w.Start;
                    grid=true;
                } else if(grid) {
                    // Uniform exports sometimes spend an extra slot on a space.
                    // Millisecond rounding of adjacent endpoints adds up to 2 ms.
                    double delta=w.Start-prior;
                    grid=Math.Abs((w.End-w.Start)-unit)<=.0021 &&
                         (Math.Abs(delta-unit)<=.0021 || Math.Abs(delta-2*unit)<=.0031);
                }
                prior=w.Start;
            }
            return count;
        }

        internal static bool HasWords(Line line) => Inspect(line,out _,out _,true)>=2;

        internal static bool Credible(Lyrics song)
        {
            if(song?.Lines==null) return false;
            int rows=0, timed=0, total=0, covered=0, longRows=0, grids=0;
            foreach(var line in song.Lines) {
                if(string.IsNullOrWhiteSpace(line?.Text)) continue;
                int letters=Letters(line.Text,0,line.Text.Length);
                if(letters==0) continue;
                rows++;
                total+=letters;
                int words=Inspect(line,out int aligned,out bool grid);
                if(words<2) continue;
                timed++;
                covered+=aligned;
                if(words>=4) {longRows++; if(grid) grids++;}
            }
            // Require coverage by both row count and amount of text. Brief phrases
            // and a few deliberately even beats are not enough to infer synthesis.
            if(timed==0 || timed*2<rows || covered*2<total) return false;
            return !(grids>=3 && grids>=longRows*.85 && grids*2>=timed);
        }
    }
}
