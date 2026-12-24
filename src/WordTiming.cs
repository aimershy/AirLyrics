using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace AirLyrics
{
    internal sealed partial class Sources
    {
        internal static bool NeedsWords(MatchResult current) =>
            current?.Song!=null && current.Source!="本地文件" && (!current.WordSync ||
            (current.Source==Apple && current.Partial));

        // Match across line breaks. Keep the player's script, punctuation, translation,
        // and existing word timing. Only borrow the other recording's timestamps.
        sealed class WordMap
        {
            readonly List<(string Key,double Start,double End)> spans=new List<(string,double,double)>();
            int cursor;
            public WordMap(Lyrics song,double shift,double scale)
            {
                foreach(var line in song.Lines)foreach(var word in line.Words) {
                    if(word.Index<0 || word.Length<=0 || word.Index>line.Text.Length-word.Length)continue;
                    string key=Online.Key(line.Text.Substring(word.Index,word.Length));
                    if(key!="")spans.Add((key,word.Start*scale+shift,word.End*scale+shift));
                }
                spans.Sort((a,b)=>a.Start.CompareTo(b.Start));
            }

            public bool Apply(Line line,double nextStart)
            {
                if(WordQuality.HasWords(line) || line.Text.Length==0)return false;
                while(cursor<spans.Count && spans[cursor].Start<line.Start-.85)cursor++;
                var offsets=new List<(int Start,int End)>();
                var target=new StringBuilder();
                var elements=StringInfo.GetTextElementEnumerator(line.Text);
                while(elements.MoveNext()) {
                    string value=elements.GetTextElement();
                    string key=Online.Key(value);
                    target.Append(key);
                    foreach(char c in key)offsets.Add((elements.ElementIndex,elements.ElementIndex+value.Length));
                }
                if(target.Length<2)return false;
                for(int first=cursor;first<spans.Count && spans[first].Start<=line.Start+.85;first++) {
                    var words=new List<Word>();
                    int length=0,errors=0;
                    for(int j=first;j<spans.Count;j++) {
                        var w=spans[j];
                        if(length+w.Key.Length>target.Length || w.Start<0 || w.Start>=nextStart ||
                           w.End<=w.Start || w.End>line.End+1.5 ||
                           (j>first && w.Start<=spans[j-1].Start))break;
                        // A provider may transcribe an extra syllable. Drop its stamp
                        // only when the remaining long phrase still matches exactly.
                        if(errors==0 && length>=2 && target.Length>=9 && length+2<target.Length &&
                            w.Key.Length==1 && w.Key[0]!=target[length] && j+1<spans.Count &&
                            spans[j+1].Key[0]==target[length] && IsHan(line.Text)) {
                            errors++;
                            continue;
                        }
                        int at=offsets[length].Start;
                        foreach(char c in w.Key)if(target[length++]!=c)errors++;
                        // Allow one different Chinese character in a long otherwise
                        // identical line, but never interpolate inserted or deleted text.
                        if(errors>0 && (errors>1 || target.Length<9 || !IsHan(line.Text)))break;
                        words.Add(new Word { Index=at,Length=offsets[length-1].End-at,Start=w.Start,End=w.End });
                        if(length!=target.Length)continue;
                        if(words.Count<2)break;
                        for(int k=1;k<words.Count;k++)words[k-1].End=Math.Min(words[k-1].End,words[k].Start);
                        line.Words=words;
                        line.Start=Math.Min(line.Start,words[0].Start);
                        line.End=Math.Max(line.End,words[words.Count-1].End);
                        cursor=j+1;
                        return true;
                    }
                }
                return false;
            }
        }

        static bool IsHan(string value)=>value.Any(c=>c>='\u3400' && c<='\u9fff');

        internal static MatchResult AttachWords(MatchResult current,MatchResult candidate,bool fitDrift=true)
        {
            if(!NeedsWords(current) || !WordQuality.Credible(candidate?.Song))return current;
            if(!TryAlignment(current,candidate,out _,out var external,out var shift,out var drift,fitDrift))
                return current;
            var map=new WordMap(candidate.Song,shift,1+drift);
            var copy=AlignedCopy(current,external,0,1).Song;
            int needed=0,matched=0;
            for(int i=0;i<copy.Lines.Count;i++) {
                var line=copy.Lines[i];
                if(WordQuality.HasWords(line) || string.IsNullOrWhiteSpace(line.Text))continue;
                needed+=line.Text.Length;
                double next=i+1<copy.Lines.Count ? copy.Lines[i+1].Start : double.PositiveInfinity;
                if(map.Apply(line,next)) {
                    if(i>0)line.Start=Math.Max(copy.Lines[i-1].Start,line.Start);
                    matched+=line.Text.Length;
                }
            }
            if(matched==0 || matched<needed*.60)return current;
            return new MatchResult(copy,candidate.Source,appleText:current.AppleText);
        }
    }
}
