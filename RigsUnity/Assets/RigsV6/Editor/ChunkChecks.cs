using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6.Editor
{
    // How long a chunk takes from being wanted to being on display, and what that costs on the main thread.
    // RIGS_SCAN is a path under outputs and RIGS_LOG names the result files.
    public static partial class Checks
    {
        static T Field<T>(SpatialCache p,string name)=>(T)typeof(SpatialCache).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(p);
        // A walk of 0.7 m/s forwards, sideways and back again, looking around.
        static Matrix4x4 Walking(float t){
            MotionTrial.ScenePose(true,5.4f,out var eye,out var rot);
            float Leg(float from,float length){float u=Mathf.Clamp01((t-from)/length);return u*u*(3-2*u);}
            float ahead=8*(Leg(0,3.5f)-Leg(8,3.5f)),side=6*(Leg(4,3)-Leg(12,3));
            var flat=Quaternion.Euler(0,rot.eulerAngles.y,0);
            eye+=flat*new Vector3(side,0,ahead);
            rot*=Quaternion.Euler(5*Mathf.Sin(t*1.3f),30*Mathf.Sin(t*.9f),0);
            return Matrix4x4.Scale(Vector3.one*.24f)*Matrix4x4.TRS(eye,rot,new Vector3(1,1,-1)).inverse*Matrix4x4.Scale(new Vector3(1,-1,1));
        }
        public static void ChunkFlow(){
            string scan=Environment.GetEnvironmentVariable("RIGS_SCAN")??"Sharp/Church-Refit.rigs";
            string name=Environment.GetEnvironmentVariable("RIGS_LOG")??"base";
            const string folder="../outputs/Chunks/log/";Directory.CreateDirectory(folder);
            using var log=new StreamWriter(folder+name+".csv");
            using var waits=new StreamWriter(folder+name+"-waits.csv");
            log.WriteLine("path,frame,target,selected,missing,loads,reloads,evictions,bytes,switches,interrupted,wanted,late,absent,ms,over5,over20");
            waits.WriteLine("path,frame,cell,load,show"); // frames until the chunk was in memory and until it was on display
            var tex=new Texture2D(750,824,TextureFormat.RGBA32,false);var prior=new byte[750*824];
            foreach(string path in new[]{"route","walk","turn0","turn1","turn2"}){
                using var rig=new Rig(scan,DetailPriority.Balanced);
                var p=rig.p;
                var current=Field<int[]>(p,"current");var desired=Field<int[]>(p,"desired");var slots=Field<int[][]>(p,"slots");
                var counts=rig.clip.info.counts;int cells=current.Length;
                var goal=new int[cells];var since=new int[cells];var arrived=new int[cells];Array.Fill(goal,-1);
                var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90f,750f/824,.01f,10000),true);
                void Read(){
                    var old=RenderTexture.active;Graphics.SetRenderTarget(rig.rt,0,CubemapFace.Unknown,0);
                    tex.ReadPixels(new Rect(0,0,750,824),0,0);tex.Apply();RenderTexture.active=old;
                }
                static byte Luma(Color32 c)=>(byte)((77*c.r+150*c.g+29*c.b)>>8);
                int length=path=="route"?1800:path=="walk"?1152:360;
                for(int frame=-420;frame<length;frame++){
                    float t=Mathf.Max(0,frame)/72f;
                    var model=path=="route"?QuestComparison.Camera(rig.clip,"Church",t):path=="walk"?Walking(t):Turning("Church",path[4]-'0',t);
                    RigsGpu.View Eye(float sign)=>new RigsGpu.View(model,Matrix4x4.Translate(Vector3.left*(sign*.032f)),projection,750,824);
                    var r=new RigsGpu.Request{left=Eye(-1),right=Eye(1),instanced=true,limit=50000,width=750,height=824};
                    bool paired=frame>0&&frame%3==0;
                    if(paired){
                        using var cmd=new CommandBuffer();
                        cmd.SetRenderTarget(rig.rt,0,CubemapFace.Unknown,-1);cmd.ClearRenderTarget(true,true,Color.clear);
                        cmd.EnableShaderKeyword("STEREO_INSTANCING_ON");
                        rig.gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),r);
                        cmd.DisableShaderKeyword("STEREO_INSTANCING_ON");cmd.SetInstanceMultiplier(1);
                        Graphics.ExecuteCommandBuffer(cmd);Read();
                        var raw=tex.GetRawTextureData<Color32>();
                        for(int k=0;k<prior.Length;k++)prior[k]=Luma(raw[k]);
                    }
                    double ms=rig.Step(r);
                    int small=-1,big=-1;
                    if(paired){
                        Read();small=big=0;
                        var raw=tex.GetRawTextureData<Color32>();
                        for(int y=41;y<783;y++)for(int x=38;x<712;x++){
                            int d=Mathf.Abs(Luma(raw[y*750+x])-prior[y*750+x]);
                            if(d>5)small++;if(d>20)big++;
                        }
                    }
                    long wanted=0,late=0,absent=0;
                    for(int i=0;i<cells;i++){
                        int id=desired[i];
                        if(id<0){goal[i]=-1;continue;}
                        wanted+=counts[id];
                        int gap=Math.Max(0,counts[id]-(current[i]<0?0:counts[current[i]]));
                        if(id<cells||gap==0){
                            if(goal[i]==id&&current[i]==id&&frame>0)waits.WriteLine($"{path},{frame},{i},{(arrived[i]<0?frame:arrived[i])-since[i]},{frame-since[i]}");
                            goal[i]=-1;continue;
                        }
                        late+=gap;if(slots[id]==null)absent+=gap;
                        if(goal[i]!=id){goal[i]=id;since[i]=frame;arrived[i]=-1;}
                        if(arrived[i]<0&&slots[id]!=null)arrived[i]=frame;
                    }
                    log.WriteLine(FormattableString.Invariant($"{path},{frame},{p.TierBudget},{p.Selected},{p.Missing},{p.Loads},{p.Reloads},{p.Evictions},{rig.src.Bytes},{p.Switches},{p.Interrupted},{wanted},{late},{absent},{ms:F4},{small},{big}"));
                }
                Debug.Log($"RIGS chunk flow {name} {path} peak={p.Peak} loads={p.Loads} evictions={p.Evictions}");
            }
            UnityEngine.Object.DestroyImmediate(tex);
            Debug.Log("RIGS chunk flow finished");
        }
        // The worker side: read, inflate, check and unpack every n-th chunk of each level.
        public static void ChunkDecode(){
            using var src=new RangeSource("","",default,"../outputs/"+(Environment.GetEnvironmentVariable("RIGS_SCAN")??"Sharp/Church-Refit.rigs"));
            var clip=RigsClip.Open(null,src,true);var p=clip.spatial;
            var counts=clip.info.counts;int cells=clip.info.cells;
            var wanted=Field<List<int>>(p,"requests");var uploads=Field<object>(p,"uploads") as System.Collections.IEnumerable;
            var queued=typeof(SpatialCache).GetField("queued",BindingFlags.NonPublic|BindingFlags.Instance);
            var clear=uploads.GetType().GetMethod("Clear");
            foreach(int level in new[]{1,2,3}){
                double best=double.MaxValue;int pages=0;long raw=0,hash=0;int collections=0;
                for(int round=0;round<5;round++){
                    Array.Clear(Field<bool[]>(p,"busy"),0,counts.Length);
                    var ids=new List<int>();raw=0;
                    for(int i=0;i<cells;i+=5)if(counts[i+level*cells]>0){ids.Add(i+level*cells);raw+=counts[i+level*cells]*p.Stride*4;}
                    pages=ids.Count;hash=17;
                    int before=GC.CollectionCount(0);var clock=new System.Diagnostics.Stopwatch();
                    foreach(int id in ids){
                        wanted.Clear();wanted.Add(id);
                        clock.Start();bool ok=p.DecodeNext(src);clock.Stop();
                        Require(ok,"chunk decode");
                        foreach(object o in uploads){
                            var rows=((ValueTuple<int,uint[]>)o).Item2;
                            for(int k=0;k<counts[id]*p.Stride;k++)hash=hash*31+rows[k];
                        }
                        clear.Invoke(uploads,null);queued?.SetValue(p,0);
                    }
                    best=Math.Min(best,clock.Elapsed.TotalMilliseconds);collections=GC.CollectionCount(0)-before;
                }
                Debug.Log(FormattableString.Invariant($"RIGS chunk decode level={level} pages={pages} raw={raw/1e6:F1}MB ms={best:F1} us/page={1000*best/pages:F1} MB/s={raw/1000.0/best:F0} gc={collections} hash={hash:X}"));
            }
        }
    }
}
