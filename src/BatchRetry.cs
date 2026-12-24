using System;
using System.Collections.Generic;

namespace AirLyrics
{
    // Media controls expose adjacent tracks, not a seek-by-song operation.
    // Keep this short-lived route in memory only. An old report remains useful
    // for disk matching but never authorizes a blind trip through another queue.
    internal sealed class BatchRoute
    {
        readonly long session;
        readonly Dictionary<string,int> positions=new Dictionary<string,int>(StringComparer.Ordinal);
        readonly List<string> order=new List<string>();
        string latestTrack;
        internal BatchRoute(long session) {this.session=session;}

        internal void Record(Track sample)
        {
            string key=Sources.CacheKey(sample);
            if(sample.SessionId!=session || positions.ContainsKey(key))return;
            // The duration can settle just after the first stable poll. This
            // is a correction of one slot, not an extra track in the queue.
            if(latestTrack==sample.Key) {
                positions.Remove(order[order.Count-1]);
                order.RemoveAt(order.Count-1);
            }
            if(order.Count>=4096)return;
            latestTrack=sample.Key;
            positions.Add(key,order.Count);
            order.Add(key);
        }

        internal bool Available(Track sample,BatchMiss[] items)
        {
            if(sample==null || session<=0 || sample.SessionId!=session || items.Length==0 ||
                !positions.TryGetValue(Sources.CacheKey(sample),out int here) ||
                !positions.TryGetValue(items[0].Key,out int first) ||
                !positions.TryGetValue(items[items.Length-1].Key,out int last))return false;
            return (first>=here || sample.CanPrevious) && (last<=here || sample.CanSkip);
        }

        // Walk to the nearer end of the target span first, then make at most
        // one turn. Crossing a song twice does not give it a second attempt.
        internal Queue<(BatchAction Action,string Key)> Plan(Track sample,BatchMiss[] items)
        {
            if(!Available(sample,items))return null;
            int last=-1;
            foreach(var item in items) {
                if(!positions.TryGetValue(item.Key,out int at) || at<=last)return null;
                last=at;
            }
            int first=positions[items[0].Key],cursor=positions[Sources.CacheKey(sample)];
            bool left=Math.Abs(cursor-first)<=Math.Abs(cursor-last);
            var steps=new Queue<(BatchAction,string)>();
            void Visit(int end) {
                while(cursor!=end) {
                    int delta=Math.Sign(end-cursor);
                    cursor+=delta;
                    steps.Enqueue((delta<0 ? BatchAction.Previous : BatchAction.Next,order[cursor]));
                }
            }
            Visit(left?first:last);
            Visit(left?last:first);
            return steps;
        }
    }
}
