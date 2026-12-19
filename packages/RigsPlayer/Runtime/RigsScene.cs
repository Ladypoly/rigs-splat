using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RigsV6
{
    /// <summary>Settings for scenes with several <see cref="RigsPlayer"/> components. They share one splat budget and are
    /// sorted and drawn together, so clips that overlap blend correctly.</summary>
    // Each camera has a View. It gives every player a share of the budget, records the cuts of all players into one list,
    // sorts that list once and draws it once. A scene with one open player doesn't use any of this.
    public static class RigsScene
    {
        const int Mobile=62500,Desktop=400000;
        static int budget;
        /// <summary>Splats that all players draw together, or 0 to follow the device: 62,500 on mobile and 400,000
        /// on desktop, or the current limit of a spatial scan in the scene. The minimum is 5,000. Parts of a clip that cannot be left out may go over it.</summary>
        public static int Budget{get=>budget;set=>budget=value<=0?0:Mathf.Clamp(value,5000,2000000);}

        static float level=1;
        /// <summary>A slider from performance (0) to quality (1) for all players with <see cref="RigsQuality.Auto"/>. The frame
        /// rate of the display always comes first: this only limits how far splats and resolution go up when there is
        /// time left in the frame. Lower it to save battery, or to leave room for the rest of the app.</summary>
        public static float Quality{get=>level;set=>level=float.IsNaN(value)?1:Mathf.Clamp01(value);}

        internal const int MaxPlayers=64;
        // ---- Opening ---------------------------------------------------------------------------------------------

        // Enabled players. With two or more, still scans also get smaller versions when they open.
        static readonly List<RigsPlayer> present=new List<RigsPlayer>();
        internal static volatile bool Shared;
        static Vector3 eye;
        static bool looked;
        // Opening a clip takes processor time. Automatic quality of the other players does not judge those frames.
        internal static double Opened=-100;
        internal static bool Busy(double now){
            if(now-Opened<1.5)return true;
            foreach(var q in present)if(q.Opening)return true;
            return false;
        }
        internal static void Enter(RigsPlayer p){if(!present.Contains(p))present.Add(p);Shared=present.Count>1;}
        internal static void Leave(RigsPlayer p){present.Remove(p);Shared=present.Count>1;Trim();}
        // Two clips open at a time, so many small ones don't compete for the disk and the processor. The important ones go first.
        internal static bool MayOpen(RigsPlayer p){
            int busy=0;float mine=Urgency(p);
            foreach(var q in present){
                if(q==p)continue;
                if(q.Opening)busy++;
                else if(q.Waiting){float other=Urgency(q);if(other>mine)return false;}
            }
            return busy<2;
        }
        // Size on screen before anything is known about the clip. Scans and movies have a radius of 5.9 units at scale 1.
        static float Urgency(RigsPlayer p){
            var from=eye;
            if(!looked){var main=Camera.main;if(!main)return p.Importance;from=main.transform.position;}
            float size=5.9f*p.transform.lossyScale.magnitude*.577f;
            return p.Importance*size/Mathf.Max(size*.5f+.01f,(p.transform.position-from).magnitude);
        }

        // ---- Buffers ---------------------------------------------------------------------------------------------

        // One list for the splats of all players.
        internal sealed class Buffers
        {
            internal readonly ComputeShader select,movie;
            readonly Material material;
            internal ComputeBuffer rows,keys,sorted,cut;
            internal readonly ComputeBuffer total,args,bins;
            ComputeBuffer hist;
            GraphicsBuffer quads;
            internal int Capacity{get;private set;}
            internal int Bits,CutStart,CutCount;
            readonly int finish;
            internal View last; // the view whose list the buffers hold
            static readonly uint[] zero=new uint[1];
            internal Buffers(){
                var shaders=RigsShaders.Shared;
                // Copies, so the keyword never reaches players that draw on their own.
                select=UnityEngine.Object.Instantiate(shaders.select);movie=UnityEngine.Object.Instantiate(shaders.movie);
                select.hideFlags=movie.hideFlags=HideFlags.HideAndDontSave;
                select.EnableKeyword("RIGS_SCENE");movie.EnableKeyword("RIGS_SCENE");
                finish=select.FindKernel("Finish");
                material=new Material(shaders.scene){hideFlags=HideFlags.HideAndDontSave};
                total=new ComputeBuffer(1,4);bins=new ComputeBuffer(260,4);
                args=new ComputeBuffer(5,4,ComputeBufferType.IndirectArguments);args.SetData(new uint[5]);
            }
            internal void Fit(int splats,int groups){
                if(cut==null||cut.count<groups){cut?.Release();cut=new ComputeBuffer(Mathf.Max(1024,groups*3/2),16);}
                if(Capacity>=splats)return;
                Free();
                Capacity=(splats+splats/8+16383)/16384*16384;last=null;
                rows=new ComputeBuffer(Capacity,64);keys=new ComputeBuffer(Capacity,8);sorted=new ComputeBuffer(Capacity,8);
                hist=new ComputeBuffer(32*(Capacity/128),4);quads=RigsGpu.Quads(Capacity);
                material.SetBuffer("_SplatData",rows);material.SetBuffer("_Order",sorted);
            }
            void Free(){rows?.Release();keys?.Release();sorted?.Release();hist?.Release();quads?.Release();}
            internal void Begin(ComputeCommandBuffer cmd){cmd.SetBufferData(total,zero);}
            internal void End(ComputeCommandBuffer cmd,int first,int limit,bool instanced){
                cmd.SetComputeIntParam(select,"_First",first);cmd.SetComputeIntParam(select,"_Limit",limit);
                cmd.SetComputeIntParam(select,"_BlockCount",(limit+127)/128);cmd.SetComputeIntParam(select,"_DepthBits",Bits);
                cmd.SetComputeIntParam(select,"_Copies",instanced?2:1);
                cmd.SetComputeBufferParam(select,finish,"_Total",total);cmd.SetComputeBufferParam(select,finish,"_Bins",bins);
                cmd.SetComputeBufferParam(select,finish,"_Args",args);cmd.DispatchCompute(select,finish,1,1,1);
                RigsGpu.Sort(cmd,select,limit,Bits,bins,keys,sorted,hist);
            }
            internal void Draw(RasterCommandBuffer cmd,MaterialPropertyBlock properties,bool instanced){
                // Args already contain both SPI eyes. Restore URP's multiplier after our one draw.
                if(instanced)cmd.SetInstanceMultiplier(1);
                // Not on the material: the editor resets plain numbers there whenever the scene is saved.
                properties.SetInteger("_RowCapacity",Capacity);
                cmd.DrawProceduralIndirect(quads,Matrix4x4.identity,material,0,MeshTopology.Triangles,args,0,properties);
                if(instanced)cmd.SetInstanceMultiplier(2);
            }
            internal void Dispose(){
                Free();cut?.Release();total.Release();args.Release();bins.Release();
                CoreUtils.Destroy(select);CoreUtils.Destroy(movie);CoreUtils.Destroy(material);
            }
        }
        static Buffers buffers;
        static readonly Dictionary<Camera,View> views=new Dictionary<Camera,View>();
        static readonly List<Camera> gone=new List<Camera>();
        internal static Buffers Current=>buffers;
        // Frees everything once no more than one player is open.
        internal static void Trim(){
            if(RigsPlayer.Active.Count>1)return;
            buffers?.Dispose();buffers=null;
            foreach(var view in views.Values)view.Dispose();
            views.Clear();
            foreach(var p in RigsPlayer.Active)if(p.gpu?.clip.spatial!=null)p.gpu.clip.spatial.Ceded=0;
        }
        // The view of this camera, or null while the players draw on their own.
        internal static View For(Camera camera){
            if(RigsPlayer.Active.Count<2)return null;
            if(buffers==null){
                // Switch over once every still scan has its smaller versions.
                foreach(var p in RigsPlayer.Active)if(p.Ready&&!p.gpu.Layered)return null;
                buffers=new Buffers();
            }
            if(!views.TryGetValue(camera,out var view)){
                foreach(var c in views.Keys)if(!c)gone.Add(c);
                foreach(var c in gone){views[c].Dispose();views.Remove(c);}
                gone.Clear();
                views[camera]=view=new View{camera=camera};
            }
            return view;
        }

        // ---- One camera ------------------------------------------------------------------------------------------

        internal sealed class Item
        {
            internal RigsPlayer player;internal RigsGpu gpu;internal RigsGpu.Request request;
            internal int slot,first,limit,cutStart,cutCount;
            internal float weight,need,floor,want; // splats, apart from the weight
            internal float share=-1,opacity,scale;
            internal bool shown,counted; // counted: the GPU decides how many splats the cut has
            internal int seen;
            internal int sphere=-1; // place in the culling group since the last frame
            // State of the list that was built last.
            internal Matrix4x4 model,drawn;internal int frame;internal float cutShare;internal object part;
        }
        internal sealed class View
        {
            internal readonly List<Item> shown=new List<Item>();
            internal Camera camera;
            readonly Dictionary<RigsGpu,Item> items=new Dictionary<RigsGpu,Item>();
            readonly List<RigsGpu> old=new List<RigsGpu>();
            readonly MaterialPropertyBlock properties=new MaterialPropertyBlock();
            readonly Matrix4x4[] clip0=new Matrix4x4[MaxPlayers],clip1=new Matrix4x4[MaxPlayers];
            readonly Vector4[] camera0=new Vector4[MaxPlayers],camera1=new Vector4[MaxPlayers],player=new Vector4[MaxPlayers],spatial=new Vector4[MaxPlayers];
            uint[] cut=new uint[4096];
            int rows,limit,first,tick,lastCount;
            int width,height;
            bool instanced,reuse;
            readonly Item[] order=new Item[MaxPlayers];
            internal bool Reused=>reuse;
            internal int Limit=>limit;
            Vector3 lastEye,lastLook;

            internal void Begin(){tick++;shown.Clear();}

            // Unity tests a sphere around every object against the baked occlusion culling of the scene. It does so when the
            // camera culls, shortly before Plan, with the spheres of the frame before.
            CullingGroup culling;
            BoundingSphere[] spheres;
            internal void Watch(Camera camera){
                if(culling!=null)return;
                spheres=new BoundingSphere[4*MaxPlayers];
                culling=new CullingGroup{targetCamera=camera};
                culling.SetBoundingSpheres(spheres);culling.SetBoundingSphereCount(0);
            }
            internal void Dispose(){culling?.Dispose();culling=null;}
            // True when level geometry covers the object. An object outside the view also counts as not visible there, so only
            // one that is inside now can be covered. A moved object is shown until its new sphere was tested.
            bool Covered(Item item,Vector3 mid,Vector3 half){
                if(culling==null||item.sphere<0)return false;
                var sphere=spheres[item.sphere];var r=item.request;
                if((item.model.MultiplyPoint3x4(mid)-sphere.position).magnitude>.05f*sphere.radius||culling.IsVisible(item.sphere))return false;
                return new SplatFrustum(r.left.vp,.95f).Sees(mid,half)||new SplatFrustum(r.right.vp,.95f).Sees(mid,half);
            }
            int watched;
            void Place(Item item,Vector3 mid,Vector3 half){
                if(culling==null)return;
                if(watched==spheres.Length){item.sphere=-1;return;}
                spheres[watched]=new BoundingSphere(item.model.MultiplyPoint3x4(mid),half.magnitude*item.scale);
                item.sphere=watched++;
            }
            internal void Add(RigsPlayer p,in RigsGpu.Request r,Matrix4x4 model){
                var gpu=p.gpu;
                if(gpu.clip.animated!=null&&gpu.clip.animated.Front==null)return;
                if(!gpu.Layered)return;
                if(!items.TryGetValue(gpu,out var item))items[gpu]=item=new Item{player=p,gpu=gpu};
                item.request=r;item.model=model;item.scale=r.left.camera.w;item.seen=tick;
                shown.Add(item);
            }
            // Splats per covered pixel beyond which more are hard to see. Front and back of an object both count.
            internal static float Density=.5f;
            // Chooses shares and cuts. Returns false when nothing is in view.
            internal bool Plan(){
                foreach(var key in items)if(key.Value.seen!=tick)old.Add(key.Key);
                foreach(var key in old)items.Remove(key);
                old.Clear();
                if(shown.Count==0)return false;
                var r=shown[0].request;
                width=r.width;height=r.height;instanced=r.instanced;
                var viewer=shown[0].model.MultiplyPoint3x4(.5f*(r.left.camera+r.right.camera));
                var look=shown[0].model.inverse.transpose.MultiplyVector(r.left.depth).normalized;
                eye=viewer;looked=true;
                int total=budget>0?budget:Application.isMobilePlatform?Mobile:Desktop;
                if(budget==0){
                    // A world measures the frame rate, so everything stays within its current step.
                    int world=0;
                    foreach(var item in shown)if(item.player.auto!=null&&item.gpu.clip.spatial!=null)world=Math.Max(world,item.gpu.clip.spatial.Ceiling);
                    total=world>0?world:(int)(total*Mathf.Lerp(.4f,1,level));
                }
                foreach(var item in shown)item.shown=true;
                if(culling!=null){
                    foreach(var item in shown)if(item.gpu.clip.spatial==null){Box(item,out var mid,out var half);item.shown=!Covered(item,mid,half);}
                    watched=0;
                    foreach(var item in shown)if(item.gpu.clip.spatial==null){Box(item,out var mid,out var half);Place(item,mid,half);}
                    culling.SetBoundingSphereCount(watched);
                }
                foreach(var item in shown){
                    if(item.shown)Measure(item);
                    // The controller of a movie measures the frame rate of the whole scene.
                    if(budget==0&&item.player.auto!=null&&item.gpu.clip.animated!=null)total=Math.Max(total,(int)item.player.auto.Splats);
                }
                shown.RemoveAll(i=>!i.shown);
                if(shown.Count==0)return false;
                if(shown.Count>MaxPlayers){
                    shown.Sort((a,b)=>b.weight.CompareTo(a.weight));
                    shown.RemoveRange(MaxPlayers,shown.Count-MaxPlayers);
                }
                Divide(total);
                // Tiny head movement keeps the list and its order. Both eyes still get live matrices.
                bool moved=(viewer-lastEye).sqrMagnitude>=.000016f||Vector3.Dot(look,lastLook)<=.999f;
                reuse=!Changed()&&!moved&&buffers.last==this;
                if(!reuse){lastEye=viewer;lastLook=look;Cut();}
                return true;
            }
            static void Box(Item item,out Vector3 mid,out Vector3 half){
                var gpu=item.gpu;
                mid=gpu.clip.Center;half=Vector3.one*gpu.clip.info.radius*1.5f;
                if(gpu.levels!=null){mid=gpu.levels.mid[gpu.levels.Top][0];half=gpu.levels.half[gpu.levels.Top][0];}
            }
            // Size on screen, and from that the splats that make sense.
            void Measure(Item item){
                var gpu=item.gpu;var clip=gpu.clip;var r=item.request;
                Box(item,out var mid,out var half);
                float screen=(float)r.width*r.height;
                item.counted=false;item.opacity=1;item.floor=0;
                if(clip.spatial!=null){
                    // A world fills the view. Its first level cannot be left out.
                    // The weight keeps its walls sharp next to a dozen objects. What it has no use for goes to the others.
                    item.shown=item.counted=true;item.weight=2.5f*item.player.Importance;
                    item.need=Math.Max(50000,clip.spatial.TierBudget);
                    if(!clip.spatial.Full)item.need=Math.Min(item.need,clip.spatial.Used+9000);
                    item.floor=Math.Min(item.need,Math.Max(25000,clip.spatial.Pinned+1500));
                    return;
                }
                // A little wider than the view, so the budget moves before an object comes in.
                item.shown=new SplatFrustum(r.left.vp,1.15f).Sees(mid,half)||new SplatFrustum(r.right.vp,1.15f).Sees(mid,half);
                if(!item.shown)return;
                var at=(Vector3)(.5f*(r.left.camera+r.right.camera));
                float radius=clip.info.radius,distance=(clip.Center-at).magnitude;
                float pixels=2*radius*r.left.focal/item.scale/Mathf.Max(distance,.25f*radius);
                item.opacity=Mathf.SmoothStep(0,1,(pixels-1.5f)/2.5f);
                if(item.opacity<=0){item.shown=false;return;}
                float area=Mathf.Min(screen,.785f*pixels*pixels);
                item.weight=item.player.Importance*Mathf.Sqrt(area/screen);
                int most=Math.Min(clip.info.count,clip.animated!=null?Math.Min(gpu.capacity,clip.animated.Visible):item.player.Limit);
                if(clip.IsStatic){item.floor=Math.Min(64,most);item.need=Mathf.Clamp(area*Density,item.floor,most);}
                else{
                    // Surface clips keep one splat in eight at least.
                    item.counted=true;item.floor=clip.info.layers[0];item.need=Mathf.Clamp(area*Density,item.floor,Math.Max(item.floor,item.player.Limit));
                }
            }
            // Everyone gets the same multiple of their weight, between the floor and the need.
            void Divide(int total){
                float Sum(float level){float s=0;foreach(var i in shown)s+=Mathf.Clamp(level*i.weight,i.floor,i.need);return s;}
                float lo=0,hi=1;
                while(hi<1e12f&&Sum(hi)<total){
                    bool all=true;foreach(var i in shown)all&=hi*i.weight>=i.need;
                    if(all)break;
                    hi*=2;
                }
                if(Sum(hi)<=total)lo=hi;
                else for(int k=0;k<24;k++){float m=.5f*(lo+hi);if(Sum(m)<=total)lo=m;else hi=m;}
                foreach(var i in shown){
                    i.want=Mathf.Clamp(lo*i.weight,i.floor,i.need);
                    // Shares glide, and small changes are left alone so a resting scene can keep its list.
                    if(i.share<0)i.share=i.want;
                    else if(Mathf.Abs(i.want-i.share)>.06f*i.share||i.want==i.need&&i.want!=i.share)
                        i.share=Mathf.MoveTowards(i.share,i.want,Mathf.Max(64,i.share*(i.want<i.share?.08f:.04f)));
                }
                // A world that suddenly shows more takes its part at once, so the others cannot glide.
                float sum=0;
                foreach(var i in shown)sum+=i.gpu.clip.spatial!=null?Math.Max(i.share,i.gpu.clip.spatial.Selected):i.share;
                if(sum>1.05f*total)foreach(var i in shown)if(i.gpu.clip.spatial==null)i.share=Mathf.Min(i.share,i.want);
            }
            // Hands the spatial scans their share, then looks for anything that makes the last list wrong.
            bool Changed(){
                bool changed=shown.Count!=lastCount;lastCount=shown.Count;
                for(int k=0;k<shown.Count;k++){
                    var i=shown[k];var pages=i.gpu.clip.spatial;
                    if(pages!=null&&i.player.Follows(camera)){
                        // Steps of 2,500, because every change makes the scan choose its detail again.
                        float give=Math.Max(50000,pages.TierBudget)-i.share;
                        int now=pages.Ceded;
                        if(give>now||give<now-3000)now=give<=500?0:Mathf.CeilToInt(give/2500)*2500;
                        pages.Ceded=now;
                        pages.Observe(i.request);
                        pages.RefreshTurn(i.gpu,i.request);
                    }
                    i.gpu.EnterScene();
                    object part=i.gpu.clip.animated?.Front;
                    changed|=i.gpu.TakeRefresh()|order[k]!=i|i.drawn!=i.model|i.frame!=i.request.frame|i.part!=part|(pages==null&&i.cutShare!=i.share);
                    order[k]=i;i.drawn=i.model;i.frame=i.request.frame;i.part=part;i.cutShare=i.share;
                }
                return changed;
            }
            void Cut(){
                // Players whose cut the GPU counts come first in the list.
                int slot=0,at=0;limit=first=0;buffers.Bits=15;
                foreach(var i in shown)if(i.counted){
                    i.slot=slot++;
                    if(i.gpu.clip.spatial!=null){i.limit=Math.Max(1,i.gpu.clip.spatial.Selected);buffers.Bits=20;}
                    else i.limit=Mathf.CeilToInt(i.share);
                    limit+=i.limit;
                }
                foreach(var i in shown)if(!i.counted){
                    i.slot=slot++;i.first=first;
                    if(i.gpu.levels==null)i.limit=Mathf.CeilToInt(i.share);
                    else{
                        var r=i.request;int share=Mathf.CeilToInt(i.share);
                        int most=at+4*(share/64+4);
                        if(cut.Length<most)Array.Resize(ref cut,2*most);
                        int start=at;
                        // Wide enough to cover the head turn that keeps a list in use.
                        i.limit=i.gpu.levels.Cut(share,new SplatFrustum(r.left.vp,1.05f),new SplatFrustum(r.right.vp,1.05f),cut,ref at);
                        i.cutStart=start/4;i.cutCount=(at-start)/4;
                    }
                    first+=i.limit;
                }
                rows=at;limit+=first;
                buffers.Fit(Math.Max(1,limit),rows/4+1);
            }
            internal void Prepare(ComputeCommandBuffer cmd){
                if(reuse)return;
                var s=buffers;
                s.last=this;
                cmd.BeginSample("RIGS scene cut");
                s.Begin(cmd);
                if(rows>0)cmd.SetBufferData(s.cut,cut,0,0,rows);
                foreach(var i in shown)if(i.counted)Append(cmd,i);
                foreach(var i in shown)if(!i.counted)Append(cmd,i);
                cmd.EndSample("RIGS scene cut");
                s.End(cmd,first,Math.Max(1,limit),instanced);
            }
            static void Append(ComputeCommandBuffer cmd,Item i){
                if(i.limit==0)return;
                var s=buffers;var shader=i.gpu.clip.animated!=null?s.movie:i.gpu.SceneShader(s);
                s.CutStart=i.cutStart;s.CutCount=i.cutCount;
                cmd.SetComputeIntParam(shader,"_Slot",i.slot);cmd.SetComputeIntParam(shader,"_First",i.first);
                cmd.SetComputeFloatParam(shader,"_WorldScale",i.scale);cmd.SetComputeIntParam(shader,"_DepthBits",s.Bits);
                i.gpu.Append(cmd,s,i.request,i.limit);
            }
            internal void Draw(RasterCommandBuffer cmd,bool flip){
                foreach(var i in shown){
                    int k=i.slot;var r=i.request;var pages=i.gpu.clip.spatial;
                    if(flip){r.left.vp.SetRow(1,-r.left.vp.GetRow(1));r.right.vp.SetRow(1,-r.right.vp.GetRow(1));}
                    clip0[k]=r.left.vp;clip1[k]=r.right.vp;camera0[k]=r.left.camera;camera1[k]=r.right.camera;
                    player[k]=new Vector4(i.gpu.Kind,i.opacity,Application.isMobilePlatform?2.2f:3f);
                    if(pages!=null)spatial[k]=i.gpu.SpatialLook;
                }
                properties.SetMatrixArray("_Clip0",clip0);properties.SetMatrixArray("_Clip1",clip1);
                properties.SetVectorArray("_Camera0",camera0);properties.SetVectorArray("_Camera1",camera1);
                properties.SetVectorArray("_Player",player);properties.SetVectorArray("_Spatial",spatial);
                properties.SetVector("_ScreenSizeRigs",new Vector4(width,height,2f/width,2f/height));
                buffers.Draw(cmd,properties,instanced);
            }
        }
    }
}
