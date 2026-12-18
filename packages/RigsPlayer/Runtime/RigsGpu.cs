using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RigsV6
{
    internal sealed class RigsGpu : IDisposable
    {
        public struct View
        {
            public Matrix4x4 vp;
            public Vector4 camera,depth;
            public float focal;
            public View(Matrix4x4 model,Matrix4x4 view,Matrix4x4 projection,int width,int height)
            {
                var mv=view*model;
                vp=projection*mv;
                float scale=model.MultiplyVector(Vector3.right).magnitude;
                depth=-mv.GetRow(2);
                camera=mv.inverse.GetColumn(3);
                camera.w=scale;
                focal=.5f*Mathf.Max(Mathf.Abs(projection.m00)*width,Mathf.Abs(projection.m11)*height)*scale;
            }
        }
        public struct Request
        {
            public View left,right;
            public int width,height,frame,limit;
            // Multiview broadcasts one instance. SPI uses an instance per eye.
            public bool instanced;
#if UNITY_EDITOR
            // Permit independent lighting measurements with a fixed projection and order.
            internal Vector3? lightProbe;
#endif
        }
        public readonly RigsClip clip;
        public readonly int capacity;
        public readonly ComputeBuffer args,cut,sorted;
        readonly ComputeBuffer records,clusters,pose,box,bins,rows,keys,hist;
        readonly Texture2DArray probe;
        readonly Material material;
        readonly GraphicsBuffer indices;
        Material layerCounter;
        readonly ComputeShader shader;
        readonly MaterialPropertyBlock properties=new MaterialPropertyBlock();
        readonly int movieExpand,spatialCut,staticCut,staticExpand,clear,classify,budget,offsets,expand,histogram,prefix,scatter;
        readonly int crossings;
        readonly ComputeShader animatedShader;
        readonly int animatedExpand;
        readonly bool silk;
        Vector3 lightEye;
        float lightTime=-1;
        int previous=-1;
        public static Matrix4x4 Model(RigsClip clip,Matrix4x4 localToWorld)
        {
            if(clip.IsStatic){
                float scale=5.9f/clip.info.radius;
                return localToWorld*Matrix4x4.Scale(new Vector3(scale,-scale,scale))*Matrix4x4.Translate(-clip.Center);
            }
            var swap=Matrix4x4.identity;
            swap.m11=swap.m22=0;swap.m12=swap.m21=1;
            return localToWorld*swap*Matrix4x4.Translate(-clip.Center);
        }
        internal bool SinglePass;
        internal int EyeWidth;
        internal bool FoveationSupported;
        internal bool Motion=>clip.spatial?.Motion==true;
        internal void SetMotion(bool on){
            if(clip.spatial==null)return;
            refresh=true;
            clip.spatial.Motion=on;
            if(on)material.EnableKeyword("RIGS_MOTION");
            else material.DisableKeyword("RIGS_MOTION");
        }
        internal void Focus(bool enabled){
            if(clip.spatial==null)return;
            refresh=true;
            clip.spatial.Focused=enabled;
            if(enabled)material.EnableKeyword("RIGS_FOCUS");
            else material.DisableKeyword("RIGS_FOCUS");
        }
        bool compact,refresh=true;
        Vector3 lastEye,lastLook;
        int lastBudget;
        internal void Compact(){
            compact=true;material.EnableKeyword("RIGS_COMPACT");
        }
        internal int Passes;
        internal Vector3 Ndc;
        public long BufferBytes { get; private set; }
        uint[] movieWords;
        internal void PutMovie(byte[] data){
            Buffer.BlockCopy(data,0,movieWords,0,data.Length);
            records.SetData(movieWords);
        }
        internal void PutSpatial(int start,uint[] data,int offset,int count)=>records.SetData(data,offset*clip.spatial.Stride,start*clip.spatial.Stride,count*clip.spatial.Stride);
        internal void PutPage(int start,uint[] values)=>records.SetData(values,0,start*9,values.Length);
        internal void PutTable(uint[] values){refresh=true;clusters.SetData(values);}
        public RigsGpu(RigsClip data,ComputeShader compute,Shader surface,int maxVisible,int slots=0)
        {
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsInstancing||!SystemInfo.supportsIndirectArgumentsBuffer)
                throw new NotSupportedException("RIGS requires compute, instancing and indirect draws");
            clip=data;capacity=data.animated!=null?data.animated.Budget:Mathf.Clamp(maxVisible,25000,200000);
            if(data.animated!=null){
                animatedShader=RigsShaders.Shared.movie;
                animatedExpand=animatedShader.FindKernel("Expand");
            }
            shader=compute;
            silk=data.spatial?.Silk==true;
            crossings=silk?shader.FindKernel("SoftenCrossings"):-1;
            movieExpand=shader.FindKernel("MovieExpand");
            spatialCut=shader.FindKernel("SpatialCut");staticCut=shader.FindKernel("StaticCut");staticExpand=shader.FindKernel("StaticExpand");
            clear=shader.FindKernel("Clear");classify=shader.FindKernel("Classify");budget=shader.FindKernel("Budget");
            offsets=shader.FindKernel("Offsets");expand=shader.FindKernel("Expand");histogram=shader.FindKernel("Histogram");
            prefix=shader.FindKernel("Prefix");scatter=shader.FindKernel("Scatter");
            try{
                material=new Material(surface){hideFlags=HideFlags.HideAndDontSave};
                records=new ComputeBuffer(data.spatial?.Words??(data.records.Length+slots*RigsStream.PageSize*9),4);
                records.SetData(data.records,0,0,data.records.Length);
                clusters=new ComputeBuffer(data.Groups,16);clusters.SetData(data.clusters);
                pose=new ComputeBuffer(data.info.vertices,8);
                box=new ComputeBuffer(data.Groups*2,16);
                bins=new ComputeBuffer(260,4);
                cut=new ComputeBuffer(data.Groups,16);
                int padded=((capacity+127)/128)*128;
                rows=new ComputeBuffer(padded,64);
                keys=new ComputeBuffer(padded,8);sorted=new ComputeBuffer(padded,8);
                hist=new ComputeBuffer(32*((capacity+127)/128),4);
                // Preserve the regular indirect counters for readback. The second command
                // addresses an indexed stream of quads with a single instance per eye.
                if(data.animated!=null){data.animated.Create();material.EnableKeyword("RIGS_MIP");BufferBytes=data.animated.Bytes;}
                else if(data.Movie)movieWords=data.records;
                bool indexed=data.Movie||data.spatial?.Efficient==true;
                args=new ComputeBuffer(indexed?9:4,4,ComputeBufferType.IndirectArguments);
                args.SetData(new uint[indexed?9:4]);
                if(indexed){
                    uint[] order=new uint[6*capacity];
                    for(int i=0;i<capacity;i++){
                        int j=6*i;uint first=(uint)i*4;
                        order[j]=first;order[j+1]=first+1;order[j+2]=first+2;
                        order[j+3]=first+2;order[j+4]=first+1;order[j+5]=first+3;
                    }
                    indices=new GraphicsBuffer(GraphicsBuffer.Target.Index,order.Length,4);
                    indices.SetData(order);
                    material.EnableKeyword("RIGS_INDEXED");
                    if(data.spatial?.Soft==true)material.EnableKeyword("RIGS_SOFT");
                }
                var a=data.info.atlas;
                probe=new Texture2DArray(a[2],a[1],a[0],TextureFormat.RGBA32,false,true){
                    wrapModeU=TextureWrapMode.Repeat,wrapModeV=TextureWrapMode.Clamp,
                    filterMode=FilterMode.Bilinear,hideFlags=HideFlags.HideAndDontSave};
                var rgba=new Color32[a[1]*a[2]];
                for(int layer=0,pos=0;layer<a[0];layer++){
                    for(int j=0;j<rgba.Length;j++,pos+=3)rgba[j]=new Color32(data.atlas[pos],data.atlas[pos+1],data.atlas[pos+2],255);
                    probe.SetPixels32(rgba,layer);
                }
                probe.Apply(false,true);
                BufferBytes+=(indices==null?0:indices.count*4)+(long)a[0]*a[1]*a[2]*4;
                foreach(var b in new[]{records,clusters,pose,box,bins,cut,rows,keys,sorted,hist,args})
                    BufferBytes+=(long)b.count*b.stride;
                properties.SetInteger("_RowCapacity",capacity);
                properties.SetTexture("_Probe",probe);
                if(silk){
                    material.EnableKeyword("RIGS_SILK");
                    material.SetBuffer("_SoftColor",keys);
                }
                material.SetBuffer("_SplatData",rows);material.SetBuffer("_Order",sorted);
                data.records=null;data.clusters=null;data.atlas=null;
            }catch{Dispose();throw;}
        }
        public void Prepare(ComputeCommandBuffer cmd,Request r)
        {
            EyeWidth=r.width;
            if(clip.animated!=null&&clip.animated.Front==null)return;
            clip.spatial?.RefreshTurn(this,r);
            var light=.5f*(r.left.camera+r.right.camera);
#if UNITY_EDITOR
            if(r.lightProbe.HasValue){light=r.lightProbe.Value;refresh=true;}
#endif
            if(silk){
                float now=clip.spatial.Clock;
                Vector3 p=light;
                float dt=now-lightTime;
                if(lightTime<0||dt<0||dt>.1f||(lightEye-p).sqrMagnitude>.0625f)lightEye=p;
                else lightEye=Vector3.Lerp(lightEye,p,1-Mathf.Exp(-dt/.024f));
                if((lightEye-p).sqrMagnitude<1e-8f)lightEye=p;
                lightTime=now;light=lightEye;
            }
            if(compact&&clip.spatial!=null){
                // Reproject every frame. Reuse shared color and depth order for tiny head jitter.
                Vector3 eye=Motion?(r.left.camera+r.right.camera)*.5f:r.left.camera,look=((Vector3)r.left.depth).normalized;
                // Static radial order is invariant under pure rotation. Keep projection live in both eyes.
                bool fine=clip.spatial.Surface;
                if(!refresh&&(!silk||lightEye==eye)&&(fine||r.limit==lastBudget)&&(eye-lastEye).sqrMagnitude<(clip.spatial.Steady?.000016f:fine?.000729f:Motion?.000036f:.000225f)&&Vector3.Dot(look,lastLook)>(Motion?.999f:.99992f))return;
                refresh=false;lastEye=eye;lastLook=look;lastBudget=r.limit;
            }
            var h=clip.info;
            if(!clip.Movie&&r.frame!=previous){
                if(!clip.IsStatic)cmd.SetBufferData(pose,clip.poses[r.frame]);
                cmd.SetBufferData(box,clip.bounds[r.frame]);previous=r.frame;
            }
            int limit=clip.animated!=null?Math.Min(clip.animated.Visible,capacity):Mathf.Clamp(r.limit,25000,capacity);
            if(clip.spatial?.Adaptive==true)limit=capacity;
            else if(Motion)limit=Math.Min(capacity,Math.Max(limit,Math.Min(limit+4096,clip.spatial.Selected)));
            int blocks=(limit+127)/128;
            int groups=Motion?Math.Max(1,clip.spatial.Mapped):clip.Groups;
            int bits=clip.animated!=null?15:Motion?clip.spatial.DepthBits:13;
            cmd.SetComputeIntParam(shader,"_DepthBits",bits);
            cmd.SetComputeFloatParam(shader,"_Stagger",clip.spatial?.Stagger??0);
            cmd.SetComputeIntParam(shader,"_Groups",groups);
            cmd.SetComputeIntParam(shader,"_Limit",limit);
            cmd.SetComputeIntParam(shader,"_BlockCount",blocks);
            cmd.SetComputeIntParam(shader,"_Copies",r.instanced?2:1);
            cmd.SetComputeIntParam(shader,"_Dense",clip.dense?1:0);
            cmd.SetComputeMatrixParam(shader,"_VP0",r.left.vp);cmd.SetComputeMatrixParam(shader,"_VP1",r.right.vp);
            cmd.SetComputeVectorParam(shader,"_Depth0",r.left.depth);cmd.SetComputeVectorParam(shader,"_Depth1",r.right.depth);
            cmd.SetComputeVectorParam(shader,"_Padding",new Vector4(1f+4f/r.width,1f+4f/r.height));
            Vector3 direction=((Vector3)(r.left.depth+r.right.depth)).normalized*(4095f/h.radius);
            Vector4 sort=direction;sort.w=-Vector3.Dot(direction,clip.Center);
            cmd.SetComputeVectorParam(shader,"_Sort",sort);
            void Bind(int k,string key,ComputeBuffer b)=>cmd.SetComputeBufferParam(shader,k,key,b);
            void Run(int k,int n=1){
                if(k!=expand)Bind(k,"_Bins",bins);
                cmd.DispatchCompute(shader,k,n,1,1);
            }
            if(clip.animated!=null){
                cmd.SetComputeIntParam(animatedShader,"_Limit",limit);
                cmd.SetComputeIntParam(animatedShader,"_Copies",r.instanced?2:1);
                cmd.SetComputeIntParam(animatedShader,"_Time",clip.animated.Time);
                cmd.SetComputeVectorParam(animatedShader,"_Viewer",.5f*(r.left.camera+r.right.camera));
                cmd.SetComputeVectorParam(animatedShader,"_AxisX",new Vector4(h.axes[0],h.axes[1],h.axes[2]));
                cmd.SetComputeVectorParam(animatedShader,"_AxisY",new Vector4(h.axes[3],h.axes[4],h.axes[5]));
                cmd.SetComputeVectorParam(animatedShader,"_AxisZ",new Vector4(h.axes[6],h.axes[7],h.axes[8]));
                cmd.SetComputeBufferParam(animatedShader,animatedExpand,"_Movie",clip.animated.Front);
                cmd.SetComputeBufferParam(animatedShader,animatedExpand,"_Rows",rows);
                cmd.SetComputeBufferParam(animatedShader,animatedExpand,"_OutKeys",keys);
                cmd.SetComputeBufferParam(animatedShader,animatedExpand,"_Bins",bins);
                cmd.SetComputeBufferParam(animatedShader,animatedExpand,"_Args",args);
                cmd.DispatchCompute(animatedShader,animatedExpand,blocks,1,1);
            }else if(clip.Movie){
                cmd.SetComputeIntParam(shader,"_Count",h.count);
                cmd.SetComputeVectorParam(shader,"_Viewer",.5f*(r.left.camera+r.right.camera));
                Bind(movieExpand,"_Records",records);Bind(movieExpand,"_Rows",rows);
                Bind(movieExpand,"_OutKeys",keys);Bind(movieExpand,"_Args",args);Run(movieExpand,blocks);
            }else if(clip.IsStatic){
                cmd.SetComputeIntParam(shader,"_Motion",Motion?1:0);
                cmd.SetComputeIntParam(shader,"_NoGpuCull",clip.spatial?.NoGpuCull==true?1:0);
                cmd.SetComputeIntParam(shader,"_Count",h.count);
                cmd.SetComputeIntParam(shader,"_Rest",h.rest);
                cmd.SetComputeVectorParam(shader,"_Viewer",.5f*(r.left.camera+r.right.camera));
                cmd.SetComputeVectorParam(shader,"_LightEye",light);
                if(clip.spatial==null){
                    Bind(staticCut,"_Bounds",box);Bind(staticCut,"_Cut",cut);Bind(staticCut,"_Args",args);Run(staticCut);
                }else{
                    cmd.SetComputeIntParam(shader,"_Indexed",indices==null?0:1);
                    Bind(spatialCut,"_Clusters",clusters);Bind(spatialCut,"_Bounds",box);
                    Bind(spatialCut,"_Cut",cut);Bind(spatialCut,"_Args",args);Run(spatialCut);
                }
                Bind(staticExpand,"_Records",records);Bind(staticExpand,"_Cut",cut);
                Bind(staticExpand,"_Rows",rows);Bind(staticExpand,"_OutKeys",bits==20?sorted:keys);
                cmd.DispatchCompute(shader,staticExpand,groups,1,1);
            }else{
                int right=0;
                while(right<5 && h.keyframes[right]<r.frame)right++;
                int left=Math.Max(0,right-1);
                float blend=Mathf.InverseLerp(h.keyframes[left],h.keyframes[right],r.frame);
                cmd.SetComputeVectorParam(shader,"_Low",new Vector4(h.low[0],h.low[1],h.low[2]));
                cmd.SetComputeVectorParam(shader,"_Step",new Vector4(h.step[0],h.step[1],h.step[2]));
                cmd.SetComputeVectorParam(shader,"_Keys",new Vector4(left,right,blend,.79f*h.divisionScale));
                cmd.SetComputeVectorParam(shader,"_Density",new Vector4(r.left.focal,r.right.focal,h.hierarchy.minDensity));
                cmd.BeginSample("RIGS shared cut");
                Run(clear);
                Bind(classify,"_Clusters",clusters);Bind(classify,"_Bounds",box);Bind(classify,"_Cut",cut);
                Run(classify,(clip.Groups+63)/64);Run(budget);
                Bind(offsets,"_Cut",cut);Bind(offsets,"_Clusters",clusters);Bind(offsets,"_Args",args);Run(offsets);
                cmd.EndSample("RIGS shared cut");
                cmd.BeginSample("RIGS expand");
                Bind(expand,"_Cut",cut);Bind(expand,"_Clusters",clusters);Bind(expand,"_Records",records);
                Bind(expand,"_Pose",pose);Bind(expand,"_Rows",rows);Bind(expand,"_OutKeys",keys);Run(expand,clip.Groups);
                cmd.EndSample("RIGS expand");
            }
            cmd.BeginSample("RIGS shared radix sort");
            // With four passes, expansion writes into sorted first so the final
            // pass lands in the same buffer used by both eyes. No extra copy.
            var src=bits==20?sorted:keys;var dst=bits==20?keys:sorted;
            int digitWidth=bits==13?4:5;
            for(int pass=0;pass<(bits==20?4:3);pass++){
                int shift=pass*digitWidth;
                cmd.SetComputeIntParam(shader,"_Shift",shift);
                Bind(histogram,"_InKeys",src);Bind(histogram,"_Hist",hist);Run(histogram,blocks);
                Bind(prefix,"_Hist",hist);cmd.DispatchCompute(shader,prefix,1,1,1);
                Bind(scatter,"_Hist",hist);Bind(scatter,"_InKeys",src);Bind(scatter,"_OutKeys",dst);Run(scatter,blocks);
                (src,dst)=(dst,src);
            }
            cmd.EndSample("RIGS shared radix sort");
            if(silk){
                cmd.BeginSample("RIGS depth crossings");
                cmd.SetComputeFloatParam(shader,"_LightClock",clip.spatial.Clock+1);
                cmd.SetComputeFloatParam(shader,"_LightDuration",clip.spatial.Duration);
                Bind(crossings,"_InKeys",sorted);Bind(crossings,"_Rows",rows);Bind(crossings,"_OutKeys",keys);
                Run(crossings,blocks);
                cmd.EndSample("RIGS depth crossings");
            }
        }
        public void Draw(RasterCommandBuffer cmd,Request r,bool layers=false)
        {
            if(clip.animated!=null)properties.SetFloat("_MovieRadius",Application.isMobilePlatform?2.2f:3f);
            if(Motion){
                properties.SetFloat("_Core",clip.spatial.Core);
                properties.SetFloat("_Fitted",clip.info.fitted!=0?1.04f:0);
                properties.SetFloat("_Flow",clip.spatial.Flow?1:0);
                properties.SetFloat("_TransitionTime",clip.spatial.Clock+1);
                properties.SetFloat("_FadeDuration",clip.spatial.Duration-clip.spatial.Stagger);
                properties.SetFloat("_Surface",clip.spatial.Near?3:clip.spatial.Surface?(clip.info.rest==24?2:1):0);
            }
            properties.SetMatrix("_Clip0",r.left.vp);properties.SetMatrix("_Clip1",r.right.vp);
            properties.SetVector("_Camera0",r.left.camera);properties.SetVector("_Camera1",r.right.camera);
            properties.SetVector("_ScreenSizeRigs",new Vector4(r.width,r.height,2f/r.width,2f/r.height));
            // Args already contain both SPI eyes. Restore URP's multiplier after our one draw.
            if(r.instanced)cmd.SetInstanceMultiplier(1);
            var pass=material;
            if(layers){
                if(!layerCounter){
                    layerCounter=new Material(material){hideFlags=HideFlags.HideAndDontSave};
                    layerCounter.SetBuffer("_SplatData",rows);layerCounter.SetBuffer("_Order",sorted);
                    layerCounter.EnableKeyword("RIGS_LAYERS");
                }
                pass=layerCounter;
            }
            if(indices!=null)cmd.DrawProceduralIndirect(indices,Matrix4x4.identity,pass,0,MeshTopology.Triangles,args,16,properties);
            else cmd.DrawProceduralIndirect(Matrix4x4.identity,pass,0,MeshTopology.Triangles,args,0,properties);
            if(r.instanced)cmd.SetInstanceMultiplier(2);
        }
        public void Dispose()
        {
            records?.Release();clusters?.Release();pose?.Release();box?.Release();bins?.Release();cut?.Release();
            rows?.Release();keys?.Release();sorted?.Release();hist?.Release();args?.Release();
            indices?.Release();clip.animated?.Dispose();CoreUtils.Destroy(layerCounter);CoreUtils.Destroy(material);CoreUtils.Destroy(probe);
        }
    }
}
