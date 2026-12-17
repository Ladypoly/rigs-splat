using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.XR.OpenXR.Features.Extensions.PerformanceSettings;
#endif

namespace RigsV6
{
    [DisallowMultipleComponent]
    public sealed class RigsPlayer : MonoBehaviour
    {
        public TextAsset clip;
        [Tooltip("Leave blank for the embedded clip. Stream a .rigs file from an HTTPS range server or loopback.")]
        public string streamUrl;
        public bool haus;
        internal bool compact;
        string hausMode;
        HausResolution resolution;
        internal bool MenuOpen,Streaming,Failed;
        internal bool Tree=>choice==3;
        internal bool ObjectScan=>choice==5;
        internal bool Movie=>choice==16;
        internal bool Smooth=>choice==17||hausMode=="smoothChurch";
        internal bool Near=>Smooth||choice==15||hausMode=="nearChurch";
        internal bool Indexed=>Near||choice==13||choice==14||hausMode=="leanHaus"||hausMode=="leanChurch"||hausMode=="indexed";
        internal bool Church=>Near||choice==14||hausMode=="leanChurch"||choice==6||choice==11||choice==12||hausMode=="fineChurch"||hausMode=="baseChurch";
        internal bool Fine=>Indexed||choice==10||choice==11||hausMode=="fineHaus"||hausMode=="fineChurch"||hausMode=="surface";
        internal bool DetailTrial=>hausMode=="smoothChurch"||hausMode=="nearChurch"||hausMode=="leanHaus"||hausMode=="leanChurch"||hausMode=="baseHaus"||hausMode=="baseChurch"||hausMode=="fineHaus"||hausMode=="fineChurch";
        internal bool Residency=>hausMode=="resident"||choice>=9&&!Movie||DetailTrial||Fine;
        internal bool HighResolution=>choice==7||choice==8;
        internal int Test=>choice>=9?choice:Indexed?13:Fine?10:Residency?9:HighResolution||choice==2||Tree||ObjectScan||Church?choice:gpu?.clip.spatial?.Focused==false?1:gpu?.Motion==true?4:0;
        internal MotionTrial trial;
        int choice=-1;
        internal static readonly string[] Files={"Haus-Spatial.rigs","Haus-Spatial.rigs","Haus-Previous.rigs","Perch-v6.rigs","Haus-Spatial.rigs","Lioness.rigs","Church.rigs","Haus-Spatial.rigs","Haus-Spatial.rigs","Haus-Spatial.rigs","Haus-Spatial.rigs","Church-Fine.rigs","Church-Spatial.rigs","Haus-Spatial.rigs","Church-Fine.rigs","Church-Fine.rigs","mma.rigs","Church-Fine.rigs"};
        internal static readonly string[] Paths={"spatial.rigs","spatial.rigs","baseline.rigs","tree.rigs","spatial.rigs","lioness.rigs","church.rigs","spatial.rigs","spatial.rigs","spatial.rigs","spatial.rigs","church-fine.rigs","church-spatial.rigs","spatial.rigs","church-fine.rigs","church-fine.rigs","mma.rigs","church-fine.rigs"};
        internal int Simulation;
        internal void Choose(int test,bool stream,int simulation){
            enabled=false;
            Simulation=stream?simulation:0;
            choice=test;Streaming=stream;Failed=false;
            frame=0;clock=0;playing=Tree||Movie;visibleBudget=50000;
            enabled=true;
        }
        [NonSerialized] public bool benchmarking;
        [NonSerialized] public string localFile;
        [Range(1,160)] public int detailSlots=160;
        public bool mobileProfile;
        internal RigsStream network;
        public int DisplayedFrame=>network?.Current??frame;
        public long NetworkBytes=>network?.Source?.Local==true?0:network?.Source?.Bytes??0;
        public int ResidentPages=>gpu?.clip.spatial?.Resident??network?.Resident??0;
        public ComputeShader selection;
        public Shader splatShader;
        [Tooltip("Load dense records on desktop. Android always uses the mobile geometry profile.")]
        public bool loadFineDetail=true;
        [Range(25000,200000)] public int visibleBudget=50000;
        public bool playing=true;
        [Min(0)] public int frame;
        [Range(0,3)] public float speed=1;
        public bool Ready=>gpu!=null;
        public int FrameCount=>gpu?.clip.info.frames??0;
        internal RigsGpu gpu;
        internal static readonly List<RigsPlayer> Active=new List<RigsPlayer>();
        double clock;
        int generation;

#if UNITY_ANDROID && !UNITY_EDITOR
        float last;
        int ticks,changes,prev=-1;
        void LateUpdate(){
            // Do not queue readback while the first indirect buffers are being populated.
            if(!Ready||benchmarking||gpu.Passes<16)return;
            ticks++;
            if(prev!=DisplayedFrame){changes++;prev=DisplayedFrame;}
            float now=Time.realtimeSinceStartup;
            if(now-last<2)return;
            Debug.Log($"RIGS sample mode={(network==null?"eager":"stream")} xr={UnityEngine.XR.XRSettings.isDeviceActive} api={SystemInfo.graphicsDeviceType} begin={RigsFeature.Began} passes={gpu.Passes} single={gpu.SinglePass} multi={SystemInfo.supportsMultiview} eye={gpu.EyeWidth} budget={visibleBudget} ndc={gpu.Ndc} cam={Camera.allCamerasCount} rendered={Time.renderedFrameCount} fps={ticks/(now-last):F1} poses={changes/(now-last):F1} frame={DisplayedFrame} pages={ResidentPages} originals={gpu.clip.spatial?.Original} missing={gpu.clip.spatial?.Missing} bytes={NetworkBytes} hits={network?.Source.Hits} cpu={network?.PeakBytes} gpu={gpu.BufferBytes} alloc={UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()}");
            last=now;ticks=changes=0;
            if(SystemInfo.supportsAsyncGPUReadback)UnityEngine.Rendering.AsyncGPUReadback.Request(gpu.args,r=>{
                if(!r.hasError)Debug.Log("RIGS instances="+r.GetData<uint>()[1]+" vertices="+r.GetData<uint>()[0]);
            });
        }
        static bool EagerTest(){
            using var unity=new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity=unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var intent=activity.Call<AndroidJavaObject>("getIntent");
            return intent.Call<string>("getStringExtra","rigsProfile")=="eager";
        }
#endif
        async void OnEnable()
        {
            if(!selection||!splatShader)return;
            if(haus&&choice>=0){
                hausMode=Movie?"mma":choice>=9?"resident":choice==4||HighResolution?"motion":choice==0?"adaptive":choice==1?"walk":choice==2?"low":"tree";
                compact=!Tree;
                string path=Streaming?null:System.IO.Path.Combine(Application.persistentDataPath,Files[choice]);
                network=new RigsStream("http://127.0.0.1:8807/"+Paths[choice],Application.temporaryCachePath,choice<2||choice==4||HighResolution||Residency,detailSlots,path,Simulation);
                return;
            }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            var args=Environment.GetCommandLineArgs();
            int arg=Array.IndexOf(args,"-rigsUrl");
            if(arg>=0&&arg+1<args.Length)streamUrl=args[arg+1];
            mobileProfile|=Array.IndexOf(args,"-rigsMobile")>=0;
            arg=Array.IndexOf(args,"-rigsFile");
            if(arg>=0&&arg+1<args.Length){
                localFile=args[arg+1];streamUrl=null;
                if(!mobileProfile)visibleBudget=200000;
            }
#endif
            bool hausQuality=false;
            if(haus){
                var mode=HausCompare.Mode();
                // Prefer the local exterior launch when the full Church scan is installed.
                if(string.IsNullOrEmpty(mode)&&System.IO.File.Exists(System.IO.Path.Combine(Application.persistentDataPath,Files[15])))
                    mode="smooth";
                hausMode=string.IsNullOrEmpty(mode)?"motion":mode;
                if(mode=="mma"||mode=="near"||mode=="smooth"){
                    choice=mode=="mma"?16:mode=="smooth"?17:15;
                    compact=true;playing=Movie;visibleBudget=50000;
                    Streaming=HausCompare.Mode("hausSource")=="usb";
                    var file=Streaming?null:System.IO.Path.Combine(Application.persistentDataPath,Files[choice]);
                    network=new RigsStream("http://127.0.0.1:8807/"+Paths[choice],Application.temporaryCachePath,!Movie,detailSlots,file);
                    return;
                }
#if UNITY_ANDROID && !UNITY_EDITOR
                hausQuality=mode!="baseline"&&mode!="spatial50"&&mode!="low";
                compact=mode!="baseline"&&mode!="spatial"&&mode!="spatial50"&&mode!="quality";
                visibleBudget=hausQuality&&!compact?200000:50000;
                if(mode=="low" && UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp){
                    urp.renderScale=.42f;
                    Debug.Log("Haus stereo scale "+urp.renderScale);
                }
                if(mode=="spatial50")mode="spatial";
#endif
                if(mode=="baseline"||mode=="spatial"||mode=="fast"||mode=="focus"||mode=="still"||mode=="sweepA"||mode=="sweepB"||mode=="sweepHold"||mode=="sweepLock"||mode=="sweepCells"){
                    benchmarking=true;playing=false;
                    streamUrl="http://127.0.0.1:8806/"+(mode=="baseline"?"baseline":"spatial")+".rigs";
                    gameObject.AddComponent<HausCompare>().Init(this,mode);
                }
            }
            int id=++generation;
            try{
                bool dense=Residency||hausQuality||loadFineDetail&&!mobileProfile&&Application.platform!=RuntimePlatform.Android;
                if(DetailTrial)localFile=System.IO.Path.Combine(Application.persistentDataPath,Fine&&Church?"Church-Fine.rigs":hausMode=="baseChurch"?"Church-Spatial.rigs":"Haus-Spatial.rigs");
                if(Residency&&!string.IsNullOrEmpty(localFile)){
                    Streaming=false;
                    network=new RigsStream("",Application.temporaryCachePath,true,detailSlots,localFile);
                    return;
                }
                if(!string.IsNullOrWhiteSpace(streamUrl)){
#if UNITY_ANDROID && !UNITY_EDITOR
                    if(streamUrl=="http://127.0.0.1:8797/quest.rigs" && EagerTest()){
                        string tempFolder=Application.temporaryCachePath;
                        var full=await Task.Run(()=>{
                            using var src=new RangeSource(streamUrl,tempFolder,default);
                            src.Read(0,12);
                            return RigsClip.Decode(src.Read(0,src.Length),false);
                        });
                        if(!this||id!=generation)return;
                        gpu=new RigsGpu(full,selection,splatShader,50000);
                        Active.Add(this);
                        Debug.Log("RIGS eager ready");
                        return;
                    }
#endif
                    string onDevice=null;
                    if(haus&&streamUrl=="http://127.0.0.1:8806/spatial.rigs"){
                        var pathOnDevice=System.IO.Path.Combine(Application.persistentDataPath,"Haus-Spatial.rigs");
                        string source=HausCompare.Mode("hausSource");
                        if(source=="local"||source!="usb"&&System.IO.File.Exists(pathOnDevice))onDevice=pathOnDevice;
                    }
                    Streaming=onDevice==null;
                    if(haus&&Streaming&&!benchmarking&&Application.platform==RuntimePlatform.Android)
                        streamUrl=streamUrl.Replace("127.0.0.1:8806/","127.0.0.1:8807/");
                    network=new RigsStream(streamUrl,Application.temporaryCachePath,dense,detailSlots,onDevice);
                    return;
                }
                if(!clip&&localFile==null)throw new InvalidOperationException("Assign a RIGS clip or stream URL");
                var path=localFile;
                var bytes=path==null?clip.bytes:null;
                var decoded=await Task.Run(()=>RigsClip.Decode(bytes??System.IO.File.ReadAllBytes(path),dense));
                if(!this||id!=generation)return;
                gpu=new RigsGpu(decoded,selection,splatShader,dense?200000:50000);
                frame=Mathf.Clamp(frame,0,FrameCount-1);
                Active.Add(this);
            }catch(Exception e){if(this&&id==generation)Debug.LogException(e,this);}
        }
        void Update()
        {
            if(network!=null){
                if(network.failure!=null){
                    Debug.LogException(network.failure,this);Failed=true;enabled=false;return;
                }
                if(!network.ready)return;
                if(!Ready){
                    var d=network.clip;
                    if(Residency&&d.spatial!=null){d.spatial.EnableResidency();d.spatial.Surface=Fine;d.spatial.Efficient=Indexed;d.spatial.Near=Near;d.spatial.Soft=d.spatial.Smooth=Smooth;compact=true;}
                    gpu=new RigsGpu(d,selection,splatShader,d.spatial?.Capacity??(d.dense?200000:50000),network.Slots);
                    if(compact)gpu.Compact();
                    if(Movie&&UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset moviePipeline)moviePipeline.renderScale=.52f;
                    if((choice==2||ObjectScan||choice==6)&&UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp)
                        urp.renderScale=.42f;
                    if(choice==8&&d.spatial!=null)d.spatial.NearPriority=true;
                    if(hausMode=="focus"||hausMode=="still"||hausMode?.StartsWith("sweep")==true)gpu.Focus(true);
                    if(Residency||hausMode=="still"||hausMode=="motion"||hausMode=="sweepB"||hausMode=="routeB")gpu.SetMotion(true);
                    if(DetailTrial||hausMode=="routeA"||hausMode=="routeB")trial=new MotionTrial(hausMode);
                    if(haus&&compact&&!benchmarking&&hausMode!="low"&&d.spatial!=null)
                        resolution=new HausResolution(this,hausMode!="walk"&&hausMode!="pace",hausMode=="pace");
                    if(!benchmarking){
#if UNITY_ANDROID && !UNITY_EDITOR
                        if(Residency||Movie)StartCoroutine(StartStereo(gpu));
                        else
#endif
                        Active.Add(this);
                    }
                    if(DetailTrial)StartCoroutine(SurfaceViews.Capture(this,hausMode));
                    Debug.Log($"RIGS stream ready initial={network.InitialBytes} gpu={gpu.BufferBytes} slots={network.Slots} local={network.Source.Local} http={network.Source.Requests}");
                }
                resolution?.Update();
                if(Residency&&gpu.clip.spatial!=null)visibleBudget=Math.Max(50000,gpu.clip.spatial.TierBudget);
                network.Upload(gpu);
                if(SystemInfo.supportsAsyncGPUReadback)network.Feedback(gpu);
                frame=Mathf.Clamp(frame,0,FrameCount-1);
                if(!network.Show(frame))return;
            }
            if(!Ready)return;
            frame=Mathf.Clamp(frame,0,FrameCount-1);
            if(!playing)return;
            clock+=Time.deltaTime*gpu.clip.info.fps*speed;
            int advance=(int)clock;clock-=advance;
            frame=(frame+(network==null?advance:Math.Min(1,advance)))%FrameCount;
            if(network!=null&&advance>0)network.Show(frame);
        }
        #if UNITY_ANDROID && !UNITY_EDITOR
        System.Collections.IEnumerator StartStereo(RigsGpu expected){
            // Wait out swapchain creation and the initial URP render-scale change.
            int stable=0;
            while(stable<120){
                yield return null;
                if(gpu!=expected||!isActiveAndEnabled)yield break;
                if(UnityEngine.XR.XRSettings.isDeviceActive&&Time.unscaledDeltaTime<.04f)stable++;
                else stable=0;
                if(Time.timeSinceLevelLoad>12f&&UnityEngine.XR.XRSettings.isDeviceActive)break;
            }
            if(Fine){
                bool cpu=XrPerformanceSettingsFeature.SetPerformanceLevelHint(PerformanceDomain.Cpu,PerformanceLevelHint.SustainedHigh);
                bool graphics=XrPerformanceSettingsFeature.SetPerformanceLevelHint(PerformanceDomain.Gpu,PerformanceLevelHint.SustainedHigh);
                Debug.Log($"RIGS sustained performance cpu={cpu} gpu={graphics}");
            }
            Debug.Log("RIGS stereo ready");
            Active.Add(this);
        }
#endif
        void OnDisable()
        {
            trial=null;resolution?.Dispose();resolution=null;
            generation++;
            Active.Remove(this);
            network?.Dispose();network=null;
            gpu?.Dispose();gpu=null;
        }
    }
}
