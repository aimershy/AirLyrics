using System;
using System.Collections.Generic;

namespace AirLyrics
{
    // Persist only the ordered recording fingerprints. Playback sessions and
    // commands are short-lived: a restored route has no authority to send one.
    internal sealed class BatchRoute
    {
        readonly long session;
        readonly bool frozen;
        readonly Dictionary<string,int> positions=new Dictionary<string,int>(StringComparer.Ordinal);
        readonly List<string> order=new List<string>();
        string latestTrack;
        internal BatchRoute(long session) {this.session=session;}

        BatchRoute(long session,BatchRoute saved)
        {
            this.session=session;
            frozen=true;
            order=saved.order;
            positions=saved.positions;
        }

        internal int Count=>order.Count;
        internal static string Fingerprint(Track t)=>Preferences.Hash(Sources.CacheKey(t));
        internal string[] Snapshot()=>order.ToArray();

        internal static BatchRoute Restore(string[] keys,BatchMiss[] items)
        {
            if(!BatchReportStore.ValidOrder(keys,items))return null;
            var saved=new BatchRoute(0);
            foreach(var key in keys) {
                saved.positions.Add(key,saved.order.Count);
                saved.order.Add(key);
            }
            return saved;
        }

        // Bind only on an explicit retry. Even if a new process reuses the
        // previous process's session number, it gets a new playback plan.
        internal BatchRoute Bind(Track sample,BatchMiss[] items)
        {
            if(session!=0 || !Available(sample,items) || !BatchReportStore.ValidOrder(order,items))return null;
            return new BatchRoute(sample.SessionId,this);
        }

        internal int Position(Track sample)
        {
            if(sample==null || sample.SessionId<=0 || (session!=0 && sample.SessionId!=session) ||
                !(sample.Duration>0 && sample.Duration<=86400) || string.IsNullOrWhiteSpace(sample.Title))return -1;
            return positions.TryGetValue(Fingerprint(sample),out int at) ? at : -1;
        }

        internal void Record(Track sample)
        {
            if(frozen || session<=0 || sample.SessionId!=session)return;
            string key=Fingerprint(sample);
            if(positions.ContainsKey(key))return;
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
            int here=Position(sample);
            if(here<0 || items==null || items.Length==0 || items.Length>Count)return false;
            var mode=QueueBatch.Entry(sample,true,true,false);
            if((mode!=BatchStartMode.Ready && mode!=BatchStartMode.Resume) ||
                !positions.TryGetValue(items[0].Fingerprint,out int first) ||
                !positions.TryGetValue(items[items.Length-1].Fingerprint,out int last))return false;
            return (first>=here || sample.CanPrevious) && (last<=here || sample.CanSkip);
        }

        // Walk to the nearer end of the target span first, then make at most
        // one turn. Crossing a song twice does not give it a second attempt.
        internal Queue<(BatchAction Action,string Key)> Plan(Track sample,BatchMiss[] items)
        {
            if(session<=0 || !Available(sample,items))return null;
            int last=-1;
            foreach(var item in items) {
                if(!positions.TryGetValue(item.Fingerprint,out int at) || at<=last)return null;
                last=at;
            }
            int first=positions[items[0].Fingerprint],cursor=Position(sample);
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
