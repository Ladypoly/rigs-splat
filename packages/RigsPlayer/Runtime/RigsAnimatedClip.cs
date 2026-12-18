using System;
using System.Threading;
using UnityEngine;

namespace RigsV6
{
    // Two GPU segments of a curve-coded movie. One plays while the next uploads in parts.
    internal sealed class RigsAnimatedClip : IDisposable
    {
        internal const int Row=26;
        readonly RigsClip.Header info;
        readonly long[] offsets;
        readonly int[] first;
        readonly object gate=new object();
        readonly ComputeBuffer[] buffers=new ComputeBuffer[2];
        readonly int[] held={-1,-1},done={0,0};
        byte[] staged,spare;
        int stagedId=-1,stagedWords,front=-1,target;
        internal readonly int Budget,MaxWords;
        // Draw fewer than the loaded rows. Any prefix is usable, so this can change every frame.
        internal int Visible=int.MaxValue;
        internal int Time{get;private set;}
        internal ComputeBuffer Front=>front<0?null:buffers[front];
        internal long Bytes=>2L*MaxWords*4;
        internal RigsAnimatedClip(RigsClip.Header h,long start,long length,int budget)
        {
            info=h;Budget=Math.Min(h.count,Math.Max(25000,budget));
            int n=h.sizes.Length;
            offsets=new long[n+1];first=new int[n+1];offsets[0]=start;
            for(int i=0;i<n;i++){
                if(h.sizes[i]<1||h.sizes[i]>h.span||h.counts[i]<1||h.counts[i]>h.count||h.layers[i]<32||h.layers[i]>16777216)
                    throw new System.IO.InvalidDataException("Invalid movie segment");
                first[i+1]=first[i]+h.sizes[i];
                offsets[i+1]=offsets[i]+4L*(h.layers[i]+(long)h.counts[i]*Row);
                MaxWords=Math.Max(MaxWords,Words(i));
            }
            if(first[n]!=h.frames||offsets[n]!=length)throw new System.IO.InvalidDataException("Invalid movie length");
            staged=new byte[MaxWords*4];spare=new byte[MaxWords*4];
        }
        int Words(int i)=>info.layers[i]+Math.Min(info.counts[i],Budget)*Row;
        int Segment(int frame){
            int i=Array.BinarySearch(first,frame);
            return i<0?~i-1:i;
        }
        int Next(int i)=>(i+1)%info.sizes.Length;
        // Worker. Returns false when both required segments are available or staged.
        internal bool ReadNext(RangeSource source)
        {
            int id=-1;
            lock(gate){
                if(stagedId>=0)return false;
                int now=Segment(target);
                foreach(int want in new[]{now,Next(now)})
                    if(Array.IndexOf(held,want)<0){id=want;break;}
            }
            if(id<0)return false;
            int words=Words(id);
            source.Read(offsets[id],words*4,spare,true);
            // The GPU indexes these tables directly, so validate their extents first.
            uint U(int i)=>BitConverter.ToUInt32(spare,i*4);
            if(U(10)!=info.layers[id]||U(11)!=info.counts[id]||U(12)!=info.sizes[id])
                throw new System.IO.InvalidDataException("Movie segment does not match its index");
            for(int i=0;i<10;i++)if(U(i)<32||U(i)>=U(10))throw new System.IO.InvalidDataException("Invalid movie table");
            lock(gate){(staged,spare)=(spare,staged);stagedId=id;stagedWords=words;}
            return true;
        }
        internal void Create(){
            for(int i=0;i<2;i++)buffers[i]=new ComputeBuffer(MaxWords,4);
        }
        // Main thread. Returns true when the worker can read another segment.
        internal bool Upload()
        {
            lock(gate){
                if(stagedId<0)return true;
                int now=Segment(target);
                if(stagedId!=now&&stagedId!=Next(now)){stagedId=-1;return true;}
                int slot=front<0?0:1-front;
                // Never replace a finished segment that is waiting for Show.
                if(held[slot]==now&&done[slot]<0&&stagedId!=now)return false;
                if(held[slot]!=stagedId){held[slot]=stagedId;done[slot]=0;}
                // A seek needs the whole segment now. Regular playback spreads the copy.
                int part=stagedId==now?stagedWords:Math.Max(131072,(stagedWords+15)/16);
                int n=Math.Min(part,stagedWords-done[slot]);
                buffers[slot].SetData(staged,done[slot]*4,done[slot]*4,n*4);
                done[slot]+=n;
                if(done[slot]<stagedWords)return false;
                done[slot]=-1;stagedId=-1;
                return true;
            }
        }
        internal bool Show(int frame)
        {
            lock(gate){
                target=frame;
                int id=Segment(frame);
                if(front<0||held[front]!=id){
                    int other=front<0?0:1-front;
                    if(held[other]!=id||done[other]>=0)return false;
                    front=other;
                }
                Time=frame-first[id];
                return true;
            }
        }
        public void Dispose(){foreach(var b in buffers)b?.Release();}
    }
}
