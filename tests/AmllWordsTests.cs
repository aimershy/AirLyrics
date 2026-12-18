using System;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace AirLyrics
{
    internal static class AmllWordsTests
    {
        const long Id=7192686136682066L;
        const string Title="风过长街", Artist="练习乐队";

        static void Check(bool ok,string name)
        {
            if(!ok)throw new Exception("AMLL words: "+name);
        }

        static string Json(object data)=>new JavaScriptSerializer().Serialize(new { status=200,data });
        static string Detail(string xml,long id=Id,string name=Title)=>Json(new {
            id, format="ttml", musicNames=new[]{ name },artistNames=new[]{ Artist },lyrics=xml
        });
        static string Xml(int count,bool split)
        {
            string body="";
            for(int i=1;i<=count;i++) {
                int t=i*5;
                body+=$"<p begin='{t}s' end='{t+3}s'><span begin='{t}s' end='{t+1}s'>晨</span>"+
                    (split ? $"<span begin='{t+1}s' end='{t+3}s'>光</span>" : "光")+
                    $"<span ttm:role='x-translation'><span begin='{t+2}s' end='{t+3}s'>翻译</span></span>"+
                    "<span ttm:role='x-roman'>readings</span><span ttm:role='x-bg'>背景</span></p>";
            }
            return "<tt xmlns='http://www.w3.org/ns/ttml' xmlns:ttm='http://www.w3.org/ns/ttml#metadata'>"+
                "<body dur='30s'><div>"+body+"</div></body></tt>";
        }

        public static void Run()
        {
            object Item(long id,string name,string artist,string album="")=>new {
                id,musicNames=new[]{name},artistNames=new[]{artist},albumNames=new[]{album}
            };
            string search=Json(new { items=new[] {
                Item(1,Title+" (Live)",Artist),Item(2,Title,"另一支乐队"),
                Item(3,Title,Artist,"现场演唱会"),Item(Id,"風過長街","練習樂隊")
            } });
            Check(AmllWords.Pick(search,Title,Artist)==Id,"exact normalized title, artist and 53-bit ID");
            Check(AmllWords.Pick(search,Title+" (Remix)",Artist)==0,"wrong cut");
            Check(AmllWords.Pick(search,Title,"练习")==0,"partial artist rejected");
            string good=Detail(Xml(3,true));
            var song=AmllWords.Read(good,Id,Title,Artist);
            Check(song!=null && song.Lines.Count==3 && song.Lines.All(l=>l.Text=="晨光" &&
                l.Words.Count==2 && l.Words[1].Index==1 && l.Words[1].Start==l.Start+1),
                "real starts, no inline translation, romanization or secondary vocal");
            Check(AmllWords.Read(good,Id+1,Title,Artist)==null,"ID changed");
            Check(AmllWords.Read(good,Id,"不相关的标题",Artist)==null,"title changed");
            Check(AmllWords.Read(Detail(Xml(3,false)),Id,Title,Artist)==null,"line-only plus timed translation");
            Check(AmllWords.Read(Detail(Xml(2,true)),Id,Title,Artist)==null,"too few word cues");
            Check(AmllWords.Read(Detail("<!DOCTYPE tt>"+Xml(3,true)),Id,Title,Artist)==null,"DTD prohibited");
            try {
                AmllWords.FindAsync(Title,Artist,new CancellationToken(true)).GetAwaiter().GetResult();
                throw new Exception("AMLL words: cancellation ignored");
            }
            catch(OperationCanceledException) {}
            Console.WriteLine("PASS AMLL native word matching, timing, XML safety and cancellation");
        }
    }
}
