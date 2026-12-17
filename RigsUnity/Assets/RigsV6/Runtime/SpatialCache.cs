using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace RigsV6
{
    // One world-space cell has one active representation. Level zero is pinned.
    // The main thread owns GPU mappings. The stream worker only fetches and inflates pages.
    internal sealed class SpatialCache
    {
        readonly RigsClip.Header h;
        readonly int capacity,cells,baseCount,blockCount;
        readonly int[] start,coarse,desired,lastUse;
        readonly float[] priority;
        readonly bool[] busy;
        readonly int[][] slots;
        readonly uint[] map;
        readonly object gate=new object();
        readonly Queue<(int id,uint[] rows)> uploads=new Queue<(int,uint[])>();
        readonly List<int> candidates=new List<int>(),requests=new List<int>();
        readonly Stack<int> free=new Stack<int>();
        readonly Vector3[] centers,extents,focus;
        int tick,step,lastLimit;
        Vector3 lastForward,lastEye;
        bool focused;
        internal bool Motion,NearPriority;
        internal bool Surface,Efficient,Near,Soft,Smooth;
        internal int Interrupted,Deferred;
        // A small reserve lets a replacement enter before releasing its parent.
        const int Reserve=1024;
        internal int OffscreenLoads,PrefetchHits,DetailEntries,ReadyEntries;
        readonly bool[] warm,preloaded;
        readonly List<int> fringe=new List<int>();
        Vector3 priorForward;
        // Distances are in the scan's coordinates. Use the robust cell span so
        // sky outliers in a conservative culling box cannot unlock a leaf.
        static float Distance(float range,float span)=>Mathf.Max(0,range-Mathf.Min(.5f*span,1.25f));
        internal bool Adaptive{get;private set;}
        internal int Stride=>9+(h.rest+1)/2;
        int storageBlocks;
        readonly int[] uses;
        internal int Reloads,Accesses;
        internal int TierBudget=>allowed;
        internal int Capacity=>Adaptive?62500:capacity;
        internal void EnableResidency(){
            if(Adaptive)return;
            if(Loads!=0||capacity<62500)throw new InvalidOperationException("Enable residency on a fresh dense clip");
            Adaptive=true;
            // Spend the saved draw and radix scratch space on extra cached detail.
            // Each remaining 64-record block costs 256*Stride bytes.
            int extra=(capacity-62500)*80/(256*Stride);
            for(int j=storageBlocks+extra-1;j>=storageBlocks;j--)free.Push(j);
            storageBlocks+=extra;
        }
        internal float Clock=>ReplayTime>=0?ReplayTime:Time.unscaledTime;
        internal float ReplayTime=-1;
        internal int Switches,Blends,Peak,Mapped,Entered,Exited;
        internal bool FreezeFrustum,NoGpuCull;
        int[] current,prior,planned;
        readonly int[] fadeReserved,resolved;
        readonly List<int> transitions=new List<int>();
        float[] since;
        int allowed;
        bool fading;
        internal bool Focused{
            get=>focused;
            set{if(value!=focused){focused=value;lastLimit=-1;}}
        }
        bool dirty,observed;
        RigsGpu.Request pending;
        public int Loads,Evictions,Resident,Original,Selected,Missing;
        public long QueuePeak;
        public int Words=>(baseCount+storageBlocks*64)*Stride;
        static void Check(bool ok){if(!ok)throw new InvalidDataException("Invalid RGS6 spatial directory");}
        public static RigsClip Open(RigsClip.Header h,RangeSource source,int offset,int length,bool quality){
            if(source==null)throw new NotSupportedException("Open spatial files through the range server");
            Check(h.cells>=64&&h.cells<=8192&&(h.rest==45||h.rest==24)&&h.sourceCount>=750000&&h.sourceCount<=h.cells*8192&&h.space=="PLY"&&h.codec=="zlib-planes"
                &&h.frames==1&&h.fps==1&&h.radius>0&&float.IsFinite(h.radius)
                &&h.center?.Length==3&&Array.TrueForAll(h.center,float.IsFinite)
                &&h.sizes?.Length==1+3*h.cells&&h.counts?.Length==4*h.cells&&h.boxes?.Length==10*h.cells
                &&Array.TrueForAll(h.boxes,float.IsFinite));
            var cache=new SpatialCache(h,offset,length,quality);
            var boxes=new Vector4[2*cache.map.Length/4];
            for(int i=0;i<h.cells;i++){
                boxes[2*i]=cache.centers[i]-cache.extents[i];
                boxes[2*i+1]=cache.centers[i]+cache.extents[i];
            }
            h.count=cache.map.Length/4*64;h.vertices=1;h.atlas=new[]{1,1,1};
            return new RigsClip{info=h,spatial=cache,dense=quality,
                records=cache.Decode(source.Read(offset,h.sizes[0]),cache.baseCount),clusters=cache.map,
                bounds=new[]{boxes},atlas=new byte[3]};
        }
        SpatialCache(RigsClip.Header header,int offset,int length,bool quality){
            h=header;cells=h.cells;capacity=quality?200000:50000;
            start=new int[h.sizes.Length];
            for(int j=0;j<start.Length;j++){
                int size=h.sizes[j];Check(size>=6&&size<8000000&&offset<=length-size);
                start[j]=offset;offset+=size;
            }
            Check(offset==length);
            coarse=new int[cells];desired=new int[cells];
            centers=new Vector3[cells];extents=new Vector3[cells];focus=new Vector3[cells];
            int[] totals=new int[4];
            for(int i=0;i<cells;i++){
                coarse[i]=totals[0];
                for(int l=0;l<4;l++){
                    int n=h.counts[i+cells*l];Check(n>=0&&n<=8192);
                    totals[l]+=n;
                }
                Vector3 Read(int k)=>new Vector3(h.boxes[i*10+k],h.boxes[i*10+k+1],h.boxes[i*10+k+2]);
                var lo=Read(0);var hi=Read(3);
                centers[i]=(lo+hi)*.5f;extents[i]=(hi-lo)*.5f;focus[i]=Read(6);
                Check(extents[i].x>=0&&extents[i].y>=0&&extents[i].z>=0);
                desired[i]=i;
            }
            Check(totals[0]==50000&&totals[1]==200000&&totals[2]>=200000&&totals[2]<=h.sourceCount&&totals[3]==h.sourceCount);
            baseCount=totals[0];
            // At most one partially filled block per cell is needed even at worst-case fragmentation.
            blockCount=(capacity+63)/64+cells;
            storageBlocks=Math.Min(blockCount,(40400000/(4*Stride)-baseCount)/64);
            uses=new int[4*cells];
            for(int j=storageBlocks-1;j>=0;j--)free.Push(j);
            map=new uint[blockCount*4];slots=new int[4*cells][];
            warm=new bool[slots.Length];preloaded=new bool[slots.Length];busy=new bool[slots.Length];lastUse=new int[slots.Length];priority=new float[slots.Length];
            fadeReserved=new int[cells];resolved=new int[cells];current=new int[cells];prior=new int[cells];since=new float[cells];planned=new int[cells];
            Array.Fill(prior,-1);Array.Fill(current,-1);
            Map();
        }
        uint[] Decode(byte[] block,int n){
            byte[] raw=RigsClip.Inflate(block,0,block.Length,n*Stride*4);
            var result=new uint[n*Stride];
            for(int k=0,at=0;k<Stride*4;k++)for(int i=0;i<n;i++)
                result[i*Stride+(k>>2)]|=(uint)raw[at++]<<((k&3)*8);
            return result;
        }
        static bool Visible(Matrix4x4 vp,Vector3 c,Vector3 e,float pad){
            var v=new Vector4(c.x,c.y,c.z,1);
            bool Hit(Vector4 p)=>Vector4.Dot(p,v)+Mathf.Abs(p.x)*e.x+Mathf.Abs(p.y)*e.y+Mathf.Abs(p.z)*e.z>=0;
            var z=vp.GetRow(3)*pad;var x=vp.GetRow(0);var y=vp.GetRow(1);
            return Hit(z)&&Hit(z+x)&&Hit(z-x)&&Hit(z+y)&&Hit(z-y);
        }
        int target=50000,goodFrames,restFrames,stressFrames;
        internal void ReportGpuPressure(){
            if(Adaptive)stressFrames=Math.Max(36,stressFrames);
        }
        Vector3 prevEye,prevGaze;
        float lastTime=-1;
        public void Observe(RigsGpu.Request r){
            if(Adaptive){
                var eye=(Vector3)((r.left.camera+r.right.camera)*.5f);
                var gaze=((Vector3)r.left.depth).normalized;
                float dt=Clock-lastTime;
                // Use angular velocity in radians/s and translation in tracking metres/s.
                float turn=(gaze-prevGaze).magnitude/Mathf.Max(.001f,dt);
                float travel=(eye-prevEye).magnitude*r.left.camera.w/Mathf.Max(.001f,dt);
                bool late=dt>.0208f&&dt<.2f;
                bool fast=turn>1.3f||travel>1.4f;
                bool quiet=turn<.09f&&travel<.08f;
                // A stationary tier upgrade can request many small pages at once.
                // Keep draining them instead of abandoning the upgrade on the next frame.
                bool backlog=Missing>15&&!quiet;
                if(late||fast||backlog)stressFrames=Math.Max(stressFrames,late||backlog||turn>4?18:8);
                if(stressFrames>0)stressFrames--;
                restFrames=quiet?restFrames+1:0;
                int wanted=stressFrames>0?50000:restFrames>32?62500:turn>.85f||travel>1.12f?54250:57500;
                if(target>wanted){target=wanted;goodFrames=0;}
                else if(target<wanted&&Missing<=3){
                    if(++goodFrames>=12){target=Math.Min(wanted,target+2500);goodFrames=0;}
                }else goodFrames=0;
                r.limit=target;lastTime=Clock;prevEye=eye;prevGaze=gaze;
            }
            pending=r;observed=true;
        }
        public void Plan(RigsGpu.Request r){
            tick++;candidates.Clear();fringe.Clear();
            int budget=Mathf.Clamp(r.limit,25000,Capacity);
            if(Adaptive)budget=Mathf.Clamp(budget,50000,62500);
            allowed=budget;
            if(Smooth)budget=Math.Min(budget,Capacity-Reserve);
            var eye=(Vector3)((r.left.camera+r.right.camera)*.5f);
            var forward=((Vector3)(r.left.depth+r.right.depth)).normalized;
            int used=0;
            lock(gate){
                Array.Copy(desired,planned,cells);
                var turn=Vector3.ClampMagnitude(forward-priorForward,.25f);
                priorForward=forward;
                if(Near)Array.Clear(warm,0,warm.Length);
                for(int i=0;i<cells;i++){
                    float pad=Smooth?(planned[i]<0?1.025f:1.065f):Motion?(planned[i]<0?1.01f:1.024f):1.01f;
                    if(FreezeFrustum?planned[i]<0:!Visible(r.left.vp,centers[i],extents[i],pad)&&!Visible(r.right.vp,centers[i],extents[i],pad)){
                        if(planned[i]>=0)Exited++;
                        desired[i]=-1;
                        // Outside BOTH eyes only. Rank the leading edge higher during a turn.
                        if(Near && h.counts[i+cells]>h.counts[i] &&
                           (Visible(r.left.vp,centers[i],extents[i],1.45f)||Visible(r.right.vp,centers[i],extents[i],1.45f))){
                            Vector3 v=focus[i]-eye;
                            float d=v.magnitude+.01f;
                            float proximity=Distance(d,h.boxes[10*i+9]);
                            float score=(1+3*Vector3.Dot(turn,v)/d)/(1+d);
                            for(int level=1;level<=(proximity<6?2:1);level++){
                                int page=i+cells*level;
                                if(slots[page]!=null||h.counts[page]<=h.counts[i])continue;
                                priority[page]=score/level;
                                fringe.Add(page);
                            }
                        }
                        continue;
                    }
                    if(planned[i]<0)Entered++;
                    used+=h.counts[i];desired[i]=i;
                    Vector3 delta=focus[i]-eye;
                    float dist=delta.magnitude+.01f;
                    var clip=r.left.vp*new Vector4(focus[i].x,focus[i].y,focus[i].z,1);
                    float span=Mathf.Max(h.boxes[10*i+9],.01f);
                    float edge=Mathf.Max(Mathf.Abs(clip.x),Mathf.Abs(clip.y))/Mathf.Max(.01f,clip.w);
                    if(Smooth)edge=.88f*Mathf.Sqrt(clip.x*clip.x+clip.y*clip.y)/Mathf.Max(.01f,clip.w);
                    float weight=Mathf.Sqrt(span)/(dist+.25f*span)/(1+Mathf.Pow(edge,4));
                    if(focused){
                        // Score angular distance to the shared head axis, independent of resolution.
                        float z=Vector3.Dot(delta,forward);
                        float tangent=Mathf.Sqrt(Mathf.Max(0,delta.sqrMagnitude-z*z))/Mathf.Max(.01f,z);
                        float u=Mathf.Max(0,tangent-Mathf.Min(.075f,.18f*span/dist))/.205f;
                        weight*=1f+(Surface?1.1f:2.7f)/(1+u*u*u*u);
                    }
                    // Extra priority close to the eye, bounded so distant surfaces keep a share.
                    if(NearPriority)weight*=1f+2.25f/(1f+dist*dist*.45f);
                    if(Vector3.Dot(delta,forward)<0)weight*=.05f;
                    for(int id=i+cells;id<h.counts.Length;id+=cells){
                        if(h.counts[id]<=h.counts[i])continue;
                        if(Near&&id>=cells*2){
                            float bound=id>=cells*3?2.8f:7.5f;
                            // Require enough projected error for a whole detail page.
                            // This prevents one dense rectangular leaf on a distant wall.
                            if(Smooth){
                                float spacing=span/Mathf.Sqrt(h.counts[id-cells]);
                                float pixels=spacing*r.left.focal/Mathf.Max(.01f,dist*r.left.camera.w);
                                if(pixels<(planned[i]==id?7f:9f))continue;
                                bound=id>=cells*3?2.2f:5.25f;
                            }
                            if(Distance(dist,span)>bound*(planned[i]==id?1f:.90f))continue;
                        }
                        float bias=Motion?(planned[i]==id?1.24f:slots[id]!=null?1.035f:1f):
                            slots[id]!=null?(focused?1.12f:1.035f):1f;
                        if(Adaptive){
                            bool live=planned[i]==id;
                            bias=live?(Smooth?2.25f:1.75f):slots[id]!=null?1.15f:1f;
                            // Prefer leaf detail at the fixation point, avoid distant oversized pages.
                            float z=Vector3.Dot(delta,forward);
                            float off=Mathf.Max(0,delta.sqrMagnitude-z*z)/Mathf.Max(.001f,z*z);
                            if(Surface&&h.rest==24){
                                // Reserve more intermediate coverage across the field instead of a few expensive leaves.
                                if(id>=3*cells)bias*=.53f+.95f/(1f+off*44f);
                                else if(id>=2*cells)bias*=.91f+.56f/(1f+off*22f);
                            }
                            else if(id>=3*cells)bias*=.79f+1.02f/(1f+off*32f);
                            else if(id>=2*cells)bias*=.96f+.67f/(1f+off*32f);
                        }
                        priority[id]=weight/Mathf.Sqrt(h.counts[id])*bias;
                        candidates.Add(id);
                    }
                }
                candidates.Sort((a,b)=>priority[a]==priority[b]?a-b:priority[b].CompareTo(priority[a]));
                foreach(int id in candidates){
                    int cell=id%cells,prev=desired[cell];
                    if(id<=prev)continue;
                    int extra=h.counts[id]-h.counts[prev];
                    if(used+extra<=budget){desired[cell]=id;used+=extra;}
                }
                requests.Clear();
                foreach(int id in candidates)if(desired[id%cells]==id){
                    lastUse[id]=tick;
                    Accesses++;
                    if(planned[id%cells]<0){
                        DetailEntries++;
                        if(slots[id]!=null)ReadyEntries++;
                    }
                    if(preloaded[id]){PrefetchHits++;preloaded[id]=false;}
                    if(slots[id]==null)requests.Add(id);
                }
                Missing=requests.Count;
                if(Near&&fringe.Count!=0&&free.Count>256){
                    fringe.Sort((a,b)=>priority[b].CompareTo(priority[a]));
                    for(int j=0;j<Math.Min(32,fringe.Count);j++){
                        int page=fringe[j];
                        warm[page]=true;
                        requests.Add(page);
                    }
                }
                if(!Motion)dirty=true;
                else for(int i=0;i<cells;i++)if(planned[i]!=desired[i]){dirty=true;break;}
            }
        }
        public bool DecodeNext(RangeSource source){
            int id=-1;
            lock(gate){
                if(uploads.Count>=5)return false;
                foreach(int page in requests)if(!busy[page]&&slots[page]==null){
                    id=page;busy[id]=true;break;
                }
            }
            if(id<0)return false;
            int block=1+id-cells;
            var rows=Decode(source.Read(start[block],h.sizes[block]),h.counts[id]);
            lock(gate){
                uploads.Enqueue((id,rows));
                long n=0;foreach(var page in uploads)n+=page.rows.Length*4;
                QueuePeak=Math.Max(n,QueuePeak);
            }
            return true;
        }
        void Upload(RigsGpu gpu,int id,uint[] rows){
            int blocks=(h.counts[id]+63)/64;
            while(free.Count<blocks){
                int old=-1;
                float worst=float.NegativeInfinity;
                for(int i=cells;i<slots.Length;i++){
                    int cell=i%cells;
                    if(slots[i]==null||desired[cell]==i||Smooth&&(current[cell]==i||prior[cell]==i))continue;
                    float score=tick-lastUse[i];
                    if(Adaptive){
                        // Protect displayed and fading pages, then favour frequently reused small pages.
                        if(current[cell]==i||prior[cell]==i)score-=100000;
                        score=(score+1)*Mathf.Sqrt(slots[i].Length)/(1+.55f*Math.Min(uses[i],6));
                    }
                    if(score>worst){old=i;worst=score;}
                }
                if(old<0)throw new InvalidOperationException("Spatial cache overflow");
                for(int k=slots[old].Length-1;k>=0;k--)free.Push(slots[old][k]);
                preloaded[old]=false;slots[old]=null;Evictions++;Resident--;
            }
            var pages=slots[id]=new int[blocks];
            for(int k=0;k<blocks;k++)pages[k]=free.Pop();
            for(int k=0;k<blocks;){
                int j=k+1;while(j<blocks&&pages[j]==pages[j-1]+1)j++;
                gpu.PutSpatial(baseCount+pages[k]*64,rows,k*64,Math.Min(h.counts[id],j*64)-k*64);
                k=j;
            }
            if(uses[id]++>0)Reloads++;
            Resident++;Loads++;
            if(desired[id%cells]==id){Missing--;dirty=true;}
            else{OffscreenLoads++;preloaded[id]=true;lastUse[id]=tick;}
        }
        void WriteBlocks(int id,int i,float stamp,ref int k){
            int n=h.counts[id];
            for(int j=0;j<n;j+=64){
                uint address=(uint)(id==i?coarse[i]+j:baseCount+64*slots[id][j/64]);
                // The pinned environment shell is already sized for full coverage.
                if(Near)address|=(uint)(i==cells-1?3:id/cells)<<28;
                map[k++]=address;
                map[k++]=(uint)Math.Min(64,n-j);map[k++]=(uint)i;
                map[k++]=unchecked((uint)BitConverter.SingleToInt32Bits(stamp));
            }
        }
        internal float Duration=>Smooth?.285f:Surface?.165f:Adaptive?.138f:.096f;
        int Resolve(int i){
            int id=desired[i],old=current[i];
            if(id<0||slots[id]!=null)return id;
            if(Motion&&old>=cells&&slots[old]!=null&&h.counts[old]<=h.counts[id])return old;
            // A resident intermediate level avoids falling back all the way to the pinned proxy.
            if(Adaptive)for(int j=id-cells;j>=cells;j-=cells)
                if(slots[j]!=null&&h.counts[j]<=h.counts[id])return j;
            return i;
        }
        // Keep a complete representation on screen until both the replacement
        // and its entire fade fit. Retain the two sides even if a new plan lands.
        void SmoothMap(){
            float now=Clock+1;
            int total=0,blocks=0;
            transitions.Clear();
            int Blocks(int id)=>(h.counts[id]+63)/64;
            for(int i=0;i<cells;i++){
                int next=resolved[i]=Resolve(i);
                if(next<0){prior[i]=current[i]=-1;continue;}
                int active=current[i],old=prior[i];
                if(active<0||active>=cells&&slots[active]==null){
                    // On first entry a resident page can be shown at full weight.
                    // Otherwise retain continuous coverage from the pinned parent.
                    current[i]=active=planned[i]<0&&allowed<60000?next:i;prior[i]=old=-1;
                }
                if(old>=0&&(now-since[i]>=Duration||old>=cells&&slots[old]==null))
                    prior[i]=old=-1;
                total+=h.counts[active];blocks+=Blocks(active);
                if(old>=0){total+=h.counts[old];blocks+=Blocks(old);}
                if(next!=active)transitions.Add(i);
            }
            // After a teleport the newly visible pinned proxies may use the
            // fade reserve. Free only what is required before admitting upgrades.
            if(total>Capacity||blocks>blockCount){
                for(int i=0;i<cells&&(total>Capacity||blocks>blockCount);i++){
                    int old=prior[i];
                    if(old<0)continue;
                    total-=h.counts[old];blocks-=Blocks(old);prior[i]=-1;Interrupted++;
                }
            }
            transitions.Sort((a,b)=>{
                int da=h.counts[current[a]]-h.counts[resolved[a]];
                int db=h.counts[current[b]]-h.counts[resolved[b]];
                if(da>0||db>0)return db==da?a-b:db-da;
                int cmp=priority[resolved[b]].CompareTo(priority[resolved[a]]);
                return cmp!=0?cmp:a-b;
            });
            bool waiting=false;
            foreach(int i in transitions){
                int active=current[i],next=resolved[i];
                if(total>Capacity||blocks>blockCount){
                    if(h.counts[next]>=h.counts[active])continue;
                    total+=h.counts[next]-h.counts[active];blocks+=Blocks(next)-Blocks(active);
                    current[i]=next;Switches++;continue;
                }
                int guard=allowed<60000&&h.counts[next]>h.counts[active]?750:0;
                if(prior[i]>=0||total+h.counts[next]>Capacity-guard||blocks+Blocks(next)>blockCount){
                    waiting=true;Deferred++;continue;
                }
                total+=h.counts[next];blocks+=Blocks(next);
                prior[i]=active;current[i]=next;since[i]=now;
                Switches++;Blends++;
            }
            // A requested cut always fits the cap. A teleport can require
            // discarding an old cut immediately, never exceeding the hard cap.
            if(total>Capacity||blocks>blockCount){Map();return;}
            int k=0;
            Selected=Original=0;fading=false;
            Array.Clear(map,0,map.Length);
            for(int i=0;i<cells;i++){
                int active=current[i],old=prior[i];
                if(active<0)continue;
                if(old>=0){
                    WriteBlocks(old,i,-since[i],ref k);
                    Selected+=h.counts[old];fading=true;
                }
                WriteBlocks(active,i,old>=0?since[i]:0,ref k);
                Selected+=h.counts[active];
                if(active>=3*cells)Original+=h.counts[active];
            }
            Mapped=k/4;
            Peak=Math.Max(Peak,Selected);
            if(Selected!=total||Selected>Capacity||Mapped!=blocks)throw new InvalidOperationException("Smooth cut accounting");
            // If a large outgoing page blocks its own replacement, wait for
            // current fades first. With no fades left, the regular cut can
            // use the actual spare budget to resolve the last changes.
            if(waiting&&!fading)Map();
            dirty=false;
        }
        void Map(){
            Array.Clear(map,0,map.Length);
            int k=0,overlap=Adaptive?Capacity:Math.Min(4096,capacity-allowed);
            int spareBlocks=blockCount-cells-(allowed+63)/64;
            float now=Motion?Clock+1:0;
            Selected=Original=0;fading=false;
            if(Adaptive){
                // Spend actual spare capacity, including the space of upgrades still in flight.
                // Keep output ordered by cell so radix ties do not shimmer when priorities change.
                transitions.Clear();
                for(int i=0;i<cells;i++){
                    int id=resolved[i]=Resolve(i);
                    fadeReserved[i]=0;
                    if(id<0)continue;
                    overlap-=h.counts[id];
                    int from=id==current[i]?prior[i]:current[i];
                    if(from<0||from==id||(from!=i&&slots[from]==null))continue;
                    if(id==current[i]&&now-since[i]>=Duration)continue;
                    fadeReserved[i]=h.counts[from];
                    transitions.Add(i);
                }
                // A large outgoing leaf can cover most of a wall. Reserve its fade first.
                transitions.Sort((a,b)=>{
                    int ka=fadeReserved[a]+(resolved[a]==current[a]?500:0);
                    int kb=fadeReserved[b]+(resolved[b]==current[b]?500:0);
                    return ka==kb?a-b:kb.CompareTo(ka);
                });
                foreach(int i in transitions){
                    if(fadeReserved[i]<=overlap)overlap-=fadeReserved[i];
                    else fadeReserved[i]=0;
                }
            }
            for(int i=0;i<cells;i++){
                int id=Adaptive?resolved[i]:Resolve(i),old=current[i];
                if(id<0){prior[i]=current[i]=-1;continue;}
                if(Adaptive)overlap=fadeReserved[i];
                if(old>=0&&prior[i]>=0&&now-since[i]<Duration&&(id!=old||fadeReserved[i]==0))Interrupted++;
                if(id!=old){
                    if(old>=0)Switches++;
                    prior[i]=Motion?old:-1;
                    since[i]=now;
                    current[i]=id;
                }
                int n=h.counts[id],from=prior[i];
                if(from>=0&&(!Motion||now-since[i]>=Duration||h.counts[from]>overlap
                    ||(from!=i&&slots[from]==null)||(h.counts[from]+63)/64>spareBlocks))
                    prior[i]=from=-1;
                if(id>=3*cells)Original+=n;
                Selected+=n;
                if(from>=0){
                    if(id!=old)Blends++;
                    WriteBlocks(from,i,-since[i],ref k);
                    spareBlocks-=(h.counts[from]+63)/64;
                    Selected+=h.counts[from];overlap-=h.counts[from];fading=true;
                }
                WriteBlocks(id,i,from>=0?since[i]:0,ref k);
            }
            Mapped=k/4;
            Peak=Math.Max(Peak,Selected);
            if(Selected>Capacity)throw new InvalidOperationException("Visible capacity exceeded");
            dirty=false;
        }
        internal void RefreshTurn(RigsGpu gpu,RigsGpu.Request request){
            if(!Smooth||!observed||Vector3.Dot(lastForward,((Vector3)request.left.depth).normalized)>.94f)return;
            // Pose jumped after the stream worker's update. Build the resident cut
            // now so both eyes see at least the pinned level on this very draw.
            lastForward=((Vector3)request.left.depth).normalized;lastEye=request.left.camera;
            lastLimit=pending.limit;step=0;
            Plan(pending);
            lock(gate){SmoothMap();gpu.PutTable(map);}
        }
        public bool Publish(RigsGpu gpu){
            if(observed){
                // Replan immediately after a budget change or snap turn.
                var look=((Vector3)pending.left.depth).normalized;
                Vector3 eye=pending.left.camera;
                float alignment=Vector3.Dot(lastForward,look);
                bool moved=!focused||alignment<.99985f||(lastEye-eye).sqrMagnitude>.0004f;
                if((++step>=(Surface?12:Adaptive?10:6)&&moved)||pending.limit!=lastLimit||alignment<.99f){
                    step=0;lastEye=eye;lastForward=look;lastLimit=pending.limit;Plan(pending);
                }
            }
            lock(gate){
                bool consumed=false;
                for(int n=0;n<(focused?3:6)&&uploads.Count>0;n++){
                    var (id,rows)=uploads.Dequeue();busy[id]=false;
                    consumed=true;
                    if(desired[id%cells]==id||Near&&warm[id]&&desired[id%cells]<0&&free.Count>256+(h.counts[id]+63)/64)
                        Upload(gpu,id,rows);
                }
                if(!dirty&&fading){
                    for(int i=0;i<cells;i++)if(prior[i]>=0&&Clock+1-since[i]>=Duration){dirty=true;break;}
                }
                if(!dirty)return Near&&(consumed||requests.Count>0);
                if(Smooth)SmoothMap();else Map();
                gpu.PutTable(map);return true;
            }
        }
    }
}
