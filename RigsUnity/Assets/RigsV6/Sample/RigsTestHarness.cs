using System;
using System.IO;
using UnityEngine;

namespace RigsV6
{
    // Scene presets, launch options and benchmark modes of this test app. It drives the packaged player.
    // The regular scenes use the public API only. The benchmarks also replace its setup hooks.
    [DefaultExecutionOrder(-100),DisallowMultipleComponent,RequireComponent(typeof(RigsPlayer))]
    public sealed class RigsTestHarness : MonoBehaviour
    {
        [Tooltip("Replaces the player's source when set.")]
        public string streamUrl;
        public bool haus;
        public bool mobileProfile;
        RigsPlayer viewer;
        internal RigsPlayer Viewer=>viewer?viewer:viewer=GetComponent<RigsPlayer>();

        bool compact;
        string hausMode;
        HausResolution resolution;
        internal bool MenuOpen,Streaming,Failed;
        internal bool Tree=>choice==3;
        internal const int ChurchFlow=18,HausFlow=19,LionessFlow=20;
        internal bool ObjectScan=>choice==5||choice==LionessFlow;
        internal bool Flow=>choice==ChurchFlow||choice==HausFlow||choice==LionessFlow;
        internal bool Movie=>choice==16;
        internal bool Smooth=>choice==17||choice==ChurchFlow||hausMode=="smoothChurch";
        internal bool Near=>Smooth||choice==15||hausMode=="nearChurch";
        internal bool Indexed=>Flow||Near||choice==13||choice==14||hausMode=="leanHaus"||hausMode=="leanChurch"||hausMode=="indexed";
        internal bool Church=>Near||choice==14||hausMode=="leanChurch"||choice==6||choice==11||choice==12||hausMode=="fineChurch"||hausMode=="baseChurch";
        internal bool Fine=>Indexed||choice==10||choice==11||hausMode=="fineHaus"||hausMode=="fineChurch"||hausMode=="surface";
        internal bool DetailTrial=>hausMode=="smoothChurch"||hausMode=="nearChurch"||hausMode=="leanHaus"||hausMode=="leanChurch"||hausMode=="baseHaus"||hausMode=="baseChurch"||hausMode=="fineHaus"||hausMode=="fineChurch";
        internal bool Residency=>hausMode=="resident"||choice>=9&&!Movie||DetailTrial||Fine;
        internal bool HighResolution=>choice==7||choice==8;
        bool StaticScan=>choice==2||choice==5||choice==6;
        internal int Test=>choice>=9?choice:Indexed?13:Fine?10:Residency?9:HighResolution||choice==2||Tree||ObjectScan||Church?choice:gpu?.clip.spatial?.Focused==false?1:gpu?.Motion==true?4:0;
        internal MotionTrial trial;
        internal int Fidelity;
        internal string UserScene;
        string comparison;
        int choice=-1;
        internal int Simulation;
        internal static readonly string[] Files={"Haus-Spatial.rigs","Haus-Spatial.rigs","Haus-Previous.rigs","Perch-v6.rigs","Haus-Spatial.rigs","Lioness.rigs","Church.rigs","Haus-Spatial.rigs","Haus-Spatial.rigs","Haus-Spatial.rigs","Haus-Spatial.rigs","Church-Fine.rigs","Church-Spatial.rigs","Haus-Spatial.rigs","Church-Fine.rigs","Church-Fine.rigs","mma.rigs","Church-Fine.rigs","Church-Refit.rigs","Haus-Spatial.rigs","Lioness-Spatial.rigs"};
        internal static readonly string[] Paths={"spatial.rigs","spatial.rigs","baseline.rigs","tree.rigs","spatial.rigs","lioness.rigs","church.rigs","spatial.rigs","spatial.rigs","spatial.rigs","spatial.rigs","church-fine.rigs","church-spatial.rigs","spatial.rigs","church-fine.rigs","church-fine.rigs","mma.rigs","church-fine.rigs","church-refit.rigs","spatial.rigs","lioness-spatial.rigs"};

        // The player as the sample code sees it.
        internal RigsGpu gpu{get=>Viewer.gpu;set=>Viewer.gpu=value;}
        internal RigsStream network=>Viewer.network;
        internal AutoQuality auto=>Viewer.auto;
        internal bool Ready=>Viewer.Ready;
        internal int FrameCount=>Viewer.FrameCount;
        internal int DisplayedFrame=>Viewer.Frame;
        internal long NetworkBytes=>Viewer.NetworkBytes;
        internal int ResidentPages=>Viewer.ResidentPages;
        internal int frame{get=>Viewer.Frame;set=>Viewer.Seek(value);}
        internal bool playing{get=>Viewer.Playing;set{if(value)Viewer.Play();else Viewer.Pause();}}
        // Adaptive scans report their own target and ignore this.
        internal int visibleBudget{
            get=>Viewer.Limit;
            set{
                if(gpu?.clip.spatial?.Adaptive==true)return;
                Viewer.Quality=RigsQuality.Fixed;Viewer.VisibleBudget=value;
            }
        }
        internal bool benchmarking{get=>Viewer.Held;set=>Viewer.Held=value;}
        internal DetailPriority Priority{
            get=>Viewer.DetailPriority;
            set{
                Viewer.DetailPriority=value;
                // The editor checks have no Update.
                if(gpu?.clip.spatial?.Flow==true)gpu.clip.spatial.Priority=value;
            }
        }
        internal void Choose(int test,bool stream,int simulation,string userScene=null){
            enabled=false;
            UserScene=userScene;comparison=null;
            Simulation=stream?simulation:0;
            choice=test;Streaming=stream;Failed=false;
            playing=Tree||Movie;
            enabled=true;
        }

        void OnEnable(){
            Viewer.Loaded+=Begin;Viewer.Failed+=Fail;
            if(haus&&choice<0&&Application.platform==RuntimePlatform.Android){
                string test=HausCompare.Mode();
                if(QuestComparison.Match(test,out int preset,out int quality)){
                    comparison=test;choice=preset;Fidelity=quality;
                    Priority=QuestComparison.Detail(test);
                    Streaming=false;playing=false;
                }else if(string.IsNullOrEmpty(test)){
                    // Prefer Church, then the first installed scene.
                    choice=ChurchFlow;
                    foreach(int sceneId in HausMenu.Scenes){
                        if(!File.Exists(SceneLibrary.FileFor(sceneId)))continue;
                        choice=sceneId;
                        break;
                    }
                    Streaming=HausCompare.Mode("hausSource")=="usb";
                    if(!Streaming&&!File.Exists(SceneLibrary.FileFor(choice))){
                        foreach(var path in SceneLibrary.Discover(SceneLibrary.Folder)){
                            int idFromFile=SceneLibrary.Preset(path);
                            if(idFromFile<0)continue;
                            UserScene=path;choice=idFromFile;break;
                        }
                    }
                    playing=Tree||Movie;
                }
            }
            if(haus&&choice>=0){
                hausMode=Movie?"mma":choice>=9?"resident":choice==4||HighResolution?"motion":choice==0?"adaptive":choice==1?"walk":choice==2?"low":"tree";
                compact=!Tree;
                OpenClip(Streaming?null:UserScene??SceneLibrary.FileFor(choice),"http://127.0.0.1:8807/"+Paths[choice],choice<2||choice==4||HighResolution||Residency);
                return;
            }
            string file=null;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            var args=Environment.GetCommandLineArgs();
            int arg=Array.IndexOf(args,"-rigsUrl");
            if(arg>=0&&arg+1<args.Length)streamUrl=args[arg+1];
            mobileProfile|=Array.IndexOf(args,"-rigsMobile")>=0;
            arg=Array.IndexOf(args,"-rigsFile");
            if(arg>=0&&arg+1<args.Length){
                file=args[arg+1];
                if(!mobileProfile)Viewer.Quality=RigsQuality.Auto;
            }
#endif
            if(!haus){
                // A plain player scene. The package decides everything.
                Viewer.LoadFineDetail=!mobileProfile;
                Viewer.AdaptiveResolution=false;
                string source=file??streamUrl;
                if(!string.IsNullOrWhiteSpace(source))Viewer.Load(source);
                return;
            }
            OpenBenchmark(file);
        }
        void OpenBenchmark(string file){
            bool hausQuality=false;
            int budget=file!=null&&!mobileProfile?200000:50000;
            var mode=HausCompare.Mode();
            hausMode=string.IsNullOrEmpty(mode)?"motion":mode;
            if(mode=="mma"||mode=="near"||mode=="smooth"||mode=="flow"){
                choice=mode=="flow"?18:mode=="mma"?16:mode=="smooth"?17:15;
                compact=true;playing=Movie;
                Streaming=HausCompare.Mode("hausSource")=="usb";
                if(Movie&&int.TryParse(HausCompare.Mode("hausQuality"),out int level))Fidelity=Mathf.Clamp(level,0,2);
                OpenClip(Streaming?null:Movie?SceneLibrary.FileFor(choice):Path.Combine(Application.persistentDataPath,Files[choice]),
                    "http://127.0.0.1:8807/"+Paths[choice],!Movie);
                return;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            hausQuality=mode!="baseline"&&mode!="spatial50"&&mode!="low";
            compact=mode!="baseline"&&mode!="spatial"&&mode!="spatial50"&&mode!="quality";
            budget=hausQuality&&!compact?200000:50000;
            if(mode=="spatial50")mode="spatial";
#else
            if(file==null)budget=200000;
#endif
            if(mode=="baseline"||mode=="spatial"||mode=="fast"||mode=="focus"||mode=="still"||mode=="sweepA"||mode=="sweepB"||mode=="sweepHold"||mode=="sweepLock"||mode=="sweepCells"){
                benchmarking=true;playing=false;
                streamUrl="http://127.0.0.1:8806/"+(mode=="baseline"?"baseline":"spatial")+".rigs";
                gameObject.AddComponent<HausCompare>().Init(this,mode);
            }
            bool dense=Residency||hausQuality||!mobileProfile&&Application.platform!=RuntimePlatform.Android;
            if(DetailTrial)file=Path.Combine(Application.persistentDataPath,Fine&&Church?"Church-Fine.rigs":hausMode=="baseChurch"?"Church-Spatial.rigs":"Haus-Spatial.rigs");
            if(file==null&&streamUrl=="http://127.0.0.1:8806/spatial.rigs"){
                var onDevice=Path.Combine(Application.persistentDataPath,"Haus-Spatial.rigs");
                string source=HausCompare.Mode("hausSource");
                if(source=="local"||source!="usb"&&File.Exists(onDevice))file=onDevice;
            }
            Streaming=file==null;
            if(Streaming&&!benchmarking&&Application.platform==RuntimePlatform.Android)
                streamUrl=streamUrl.Replace("127.0.0.1:8806/","127.0.0.1:8807/");
            OpenClip(file,streamUrl,dense,budget);
        }
        void OpenClip(string file,string url,bool dense,int budget=50000){
            if(DetailTrial||hausMode=="routeA"||hausMode=="routeB")trial=new MotionTrial(hausMode);
            if(comparison!=null)trial=new MotionTrial(comparison);
            if(trial!=null){Viewer.PoseOverride=trial.Pose;SceneTrial.Attach(this,trial);}else{Viewer.PoseOverride=null;SceneTrial.Attach(this,null);}
            Viewer.SpatialSetup=SetupPages;Viewer.GpuSetup=SetupGpu;
            Viewer.FullCache=Viewer.LoadFineDetail=dense;
            Viewer.Simulation=Simulation;
            // Fixed levels are for comparisons on the headset. A PC draws the complete movie.
            bool leveled=Fidelity>0&&(Flow||Movie&&Application.isMobilePlatform);
            Viewer.Quality=leveled||!Flow&&!Movie&&!Residency?RigsQuality.Fixed:RigsQuality.Auto;
            Viewer.VisibleBudget=!leveled?budget:Flow?62500:Fidelity==2?150000:100000;
            Viewer.AdaptiveResolution=Tree||StaticScan||!leveled&&(Flow||Movie);
            Viewer.Load(file??url);
        }
        void SetupPages(SpatialCache pages){
            if(Residency){
                // Comparisons keep the limit of the older reports.
                pages.EnableResidency(Flow&&comparison==null&&Fidelity==0?RigsDevice.Most:SpatialCache.Small);
                pages.Surface=Fine;pages.Efficient=Indexed;pages.Near=Near;pages.Soft=pages.Smooth=Smooth;
                compact=true;
            }
            if(Flow){
                if(comparison?.StartsWith("abSilk")==true)pages.EnableSilk();
                else pages.EnableFlow();
            }
            if(choice==8)pages.NearPriority=true;
        }
        void SetupGpu(RigsGpu g){
            if(compact)g.Compact();
            if(Flow||hausMode=="focus"||hausMode=="still"||hausMode?.StartsWith("sweep")==true)g.Focus(true);
            if(Residency||hausMode=="still"||hausMode=="motion"||hausMode=="sweepB"||hausMode=="routeB")g.SetMotion(true);
        }
        void Begin(){
            Failed=false;
            if(!haus)return;
            var clip=gpu.clip;
            bool packageScale=Viewer.AdaptiveResolution;
            if(UserScene!=null)Debug.Log("RIGS user scene ready "+Path.GetFileName(UserScene));
            if(!packageScale&&Movie&&Application.isMobilePlatform)PipelineScale.Claim(this,clip.animated==null?.52f:Fidelity==2?.9f:.7f);
            if(choice<0&&hausMode=="low"&&Application.isMobilePlatform)PipelineScale.Claim(this,.42f);
            resolution?.Dispose();resolution=null;
            if(compact&&!benchmarking&&hausMode!="low"&&clip.spatial!=null&&!packageScale)
                resolution=new HausResolution(this,hausMode!="walk"&&hausMode!="pace",hausMode=="pace");
            if(DetailTrial)StartCoroutine(SurfaceViews.Capture(this,hausMode));
            if(comparison!=null)StartCoroutine(QuestComparison.Capture(this,comparison,SceneLibrary.FileFor(choice)));
        }
        void Fail(Exception e)=>Failed=true;
        void Update(){if(Ready)resolution?.Update();}
        void OnDisable(){
            resolution?.Dispose();resolution=null;
            PipelineScale.Release(this);
            trial=null;
            if(!viewer)return;
            viewer.Loaded-=Begin;viewer.Failed-=Fail;
            if(haus)viewer.Unload();
        }
    }
}
