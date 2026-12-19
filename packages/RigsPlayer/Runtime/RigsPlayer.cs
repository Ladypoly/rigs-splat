using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.XR;
#if RIGS_OPENXR && UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.XR.OpenXR.Features.Extensions.PerformanceSettings;
#endif

namespace RigsV6
{
    /// <summary>How many splats a clip may draw.</summary>
    public enum RigsQuality
    {
        /// <summary>The player decides from the clip, the device and the measured frame rate, up to <see cref="RigsScene.Quality"/>.</summary>
        Auto,
        /// <summary>Use <see cref="RigsPlayer.VisibleBudget"/>.</summary>
        Fixed
    }

    /// <summary>Opens, streams and plays one .rigs archive. Needs the RIGS renderer feature on the active URP renderer.</summary>
    // Outside play mode the Scene view shows the clip too. There the editor assembly calls EditStep, see ScenePreview.
    [AddComponentMenu("RIGS/RIGS Player")]
    [DisallowMultipleComponent,ExecuteAlways]
    public sealed class RigsPlayer : MonoBehaviour
    {
        internal const int MinBudget=25000,MaxBudget=400000;
        internal const float MinImportance=.1f,MaxImportance=10;

        [Tooltip("Embedded archive. Leave empty to use Source.")]
        [SerializeField] internal TextAsset clip;
        [Tooltip("File path, or an HTTPS address of a server with range requests.")]
        [SerializeField,FormerlySerializedAs("streamUrl"),Delayed] internal string source;
        [Tooltip("Show the clip in the Scene view and the Game view while the editor is not playing. Movies show their first frame.")]
        [SerializeField] internal bool showInEditMode=true;
        [Tooltip("Play animated clips as soon as they open.")]
        [SerializeField] bool playing=true;
        [SerializeField] bool loop=true;
        [SerializeField,Range(0,3)] float speed=1;
        [Tooltip("Auto follows the platform and frame rate. Fixed uses the visible budget.")]
        [SerializeField] RigsQuality quality;
        [Tooltip("Splats to draw with Fixed quality.")]
        [SerializeField,Range(MinBudget,MaxBudget)] int visibleBudget=50000;
        [Tooltip("Where spatial scans spend their detail.")]
        [SerializeField] DetailPriority detailPriority;
        [Tooltip("In a scene with several players, how much of the shared splat budget this one gets compared with others of the same size on screen.")]
        [SerializeField,Range(MinImportance,MaxImportance)] float importance=1;
        [Tooltip("On a headset, lower the URP render scale while a clip is open.")]
        [SerializeField] bool adaptiveResolution=true;
        [Tooltip("Add the collision mesh of the archive as a mesh collider, if it has one.")]
        [SerializeField] bool createCollider=true;
        [Tooltip("Use the finest records of surface clips and small scans on desktop. Mobile always uses the mobile level.")]
        [SerializeField] bool loadFineDetail=true;
        [Tooltip("Detail pages kept on the GPU for surface clips.")]
        [SerializeField,Range(1,160)] int detailSlots=160;

        /// <summary>Raised when a clip is open, also after a setting reopened it.</summary>
        public event Action Loaded;
        /// <summary>Raised when a clip cannot be opened or a stream breaks. The clip is closed.</summary>
        public event Action<Exception> Failed;

        /// <summary>True while a clip is open.</summary>
        public bool Ready=>gpu!=null;
        /// <summary>True while time advances. Still scans ignore it.</summary>
        public bool Playing=>playing;
        /// <summary>The frame on screen. Use <see cref="Seek"/> to change it.</summary>
        public int Frame=>network?.Current??0;
        public int FrameCount=>gpu?.clip.info.frames??0;
        public float FramesPerSecond=>gpu?.clip.info.fps??0;
        /// <summary>World-space box around the clip. Stray splats far outside a scan are left out.</summary>
        public Bounds Bounds{
            get{
                if(gpu==null)return new Bounds(transform.position,Vector3.zero);
                var m=RigsGpu.Model(gpu.clip,transform.localToWorldMatrix);
                float r=2*gpu.clip.info.radius;
                Vector3 size=default;
                for(int i=0;i<3;i++)size[i]=r*(Mathf.Abs(m[i,0])+Mathf.Abs(m[i,1])+Mathf.Abs(m[i,2]));
                return new Bounds(m.MultiplyPoint3x4(gpu.clip.Center),size);
            }
        }
        /// <summary>The collider made from the archive. Null without a collision mesh, and for a few frames after <see cref="Loaded"/>.</summary>
        public MeshCollider Collider=>solid?.Collider;
        /// <summary>Detail pages on the GPU.</summary>
        public int ResidentPages=>gpu?.clip.spatial?.Resident??network?.Resident??0;
        /// <summary>Bytes downloaded for this clip. Zero for local files and embedded clips.</summary>
        public long NetworkBytes=>network?.Source?.Local==false?network.Source.Bytes:0;

        /// <summary>Playback rate, 0 to 3.</summary>
        public float Speed{get=>speed;set=>speed=Mathf.Clamp(value,0,3);}
        public bool Loop{get=>loop;set=>loop=value;}
        public RigsQuality Quality{get=>quality;set=>quality=value;}
        /// <summary>Splats to draw with <see cref="RigsQuality.Fixed"/>, 25,000 to 400,000. Each clip type has its own limits.
        /// On mobile, a movie reopens when this rises above what it loaded.</summary>
        public int VisibleBudget{get=>visibleBudget;set=>visibleBudget=Mathf.Clamp(value,MinBudget,MaxBudget);}
        /// <summary>Where spatial scans spend their detail. Other clips ignore it.</summary>
        public DetailPriority DetailPriority{get=>detailPriority;set=>detailPriority=value;}
        /// <summary>With several players in a scene, the weight of this one when they divide the splats, 0.1 to 10. At 1, size
        /// on screen alone decides. Important clips also open first. See <see cref="RigsScene"/>.</summary>
        public float Importance{get=>importance;set=>importance=Mathf.Clamp(value,MinImportance,MaxImportance);}
        /// <summary>Lets the player lower the URP render scale on mobile while a clip is open. This affects the whole view.</summary>
        public bool AdaptiveResolution{get=>adaptiveResolution;set=>adaptiveResolution=value;}
        /// <summary>Adds the collision mesh of the archive as one <see cref="MeshCollider"/> on a child object. Archives without one ignore it.</summary>
        public bool CreateCollider{get=>createCollider;set=>createCollider=value;}
        /// <summary>Finest records of surface clips and small scans, desktop only. Changing it reopens those clips.</summary>
        public bool LoadFineDetail{get=>loadFineDetail;set=>loadFineDetail=value;}
        /// <summary>Detail pages kept on the GPU for surface clips, 1 to 160. Changing it reopens those clips.</summary>
        public int DetailSlots{get=>detailSlots;set=>detailSlots=Mathf.Clamp(value,1,160);}

        /// <summary>Opens an archive embedded in the project as a .bytes file.</summary>
        public void Load(TextAsset archive){
            if(!archive)throw new ArgumentNullException(nameof(archive));
            clip=archive;source=null;Restart();
        }
        /// <summary>Opens a file path, an HTTPS address, or an HTTP address on this device.</summary>
        public void Load(string pathOrUrl){
            if(string.IsNullOrWhiteSpace(pathOrUrl))throw new ArgumentException("Give a file path or an address",nameof(pathOrUrl));
            clip=null;source=pathOrUrl.Trim();Restart();
        }
        void Restart(){frame=0;if(live&&isActiveAndEnabled)Open(0);else shown=default;}
        /// <summary>Closes the clip and frees its memory.</summary>
        public void Unload(){clip=null;source=null;frame=0;Release();}
        /// <summary>Starts or resumes. A clip that stopped at its end starts over.</summary>
        public void Play(){
            if(!loop&&Ready&&frame>=FrameCount-1)frame=0;
            playing=true;
        }
        public void Pause()=>playing=false;
        /// <summary>Goes to a frame. A streamed clip keeps its last picture until that frame has arrived.</summary>
        public void Seek(int target){
            frame=Mathf.Max(0,target);clock=0;
            if(Ready)frame=Math.Min(frame,FrameCount-1);
        }

        internal RigsStream network;
        internal RigsGpu gpu;
        internal AutoQuality auto;
        RigsCollider solid;
        internal static readonly List<RigsPlayer> Active=new List<RigsPlayer>();
        int frame,openSlots;
        double clock;
        bool openFine;
        (RigsQuality,bool,int,bool) applied;

        // Hooks for the RigsUnity test app. The defaults are what the package ships.
        internal int Simulation; // delays network ranges
        internal bool FullCache=true;
        internal Action<SpatialCache> SpatialSetup=DeviceSpatial;
        internal Action<RigsGpu> GpuSetup=DefaultGpu;
        internal Func<RigsGpu,Matrix4x4,Matrix4x4,int,Matrix4x4,Matrix4x4> PoseOverride;
        bool held;
        // A held player decodes and fills its buffers, but the renderer feature skips it.
        internal bool Held{get=>held;set{held=value;if(held){Active.Remove(this);RigsScene.Trim();}}}

        // ---- Outside play mode ------------------------------------------------------------------------------------

        // Splats of a spatial scan in the Scene view. There is no frame rate to follow, so the number is fixed.
        const int EditBudget=200000;
        internal static readonly List<RigsPlayer> Edited=new List<RigsPlayer>();
        // The camera that decides which pages of a spatial scan load. Null lets every camera do so, as in play mode.
        internal static Camera Lead;
        // The editor hides objects per camera, for example those outside an open prefab.
        internal static Func<RigsPlayer,Camera,bool> Hides;
        internal Exception editFailure;
        bool live,previewing; // live: this object plays. An open prefab does not, even during play mode.
        (TextAsset,string) shown;
        float editStart;
        internal bool Follows(Camera camera)=>live||!Lead||!camera||camera==Lead;
        // Opens, replaces or closes the clip after a change in the inspector, then streams it.
        internal void EditStep(){
            bool want=showInEditMode&&(clip||!string.IsNullOrWhiteSpace(source));
            if(!want){EndPreview();return;}
            if(!previewing){previewing=true;shown=default;RigsScene.Enter(this);}
            if(shown!=(clip,source)){
                shown=(clip,source);editFailure=null;editStart=Time.realtimeSinceStartup;
                Open(0);
            }
            Step();
        }
        void EndPreview(){
            if(!previewing)return;
            previewing=false;shown=default;editFailure=null;
            Release();RigsScene.Leave(this);
        }

        static void DeviceSpatial(SpatialCache pages){pages.EnableResidency(RigsDevice.Most);pages.EnableFlow();}
        internal static void DefaultSpatial(SpatialCache pages){pages.EnableResidency();pages.EnableFlow();}
        internal static void DefaultGpu(RigsGpu gpu){
            // The compact footprint cuts off faint tails to save fill rate, which shows as straight edges on
            // large splats. Surface clips and still scans with fine detail, a desktop setting, keep the full one.
            var d=gpu.clip;
            if(d.Movie||d.spatial!=null||d.IsStatic&&!d.dense)gpu.Compact();
            gpu.SetMotion(true);gpu.Focus(true);
        }
        // Splat limit for the next draw. Spatial scans report their own current target.
        internal int Limit=>gpu==null?visibleBudget:gpu.clip.spatial?.Adaptive==true?Math.Max(50000,gpu.clip.spatial.TierBudget):
            quality==RigsQuality.Fixed?visibleBudget:gpu.capacity;
        bool Fine=>loadFineDetail&&!Application.isMobilePlatform;
        int MovieBudget=>quality==RigsQuality.Fixed?visibleBudget:Application.isMobilePlatform?AutoQuality.MaxSplats:int.MaxValue;

        void OnEnable(){
            live=Application.IsPlaying(this);
            if(!live){Edited.Add(this);return;}
            RigsScene.Enter(this);if(clip||!string.IsNullOrWhiteSpace(source))Open(frame);
        }
        void OnDisable(){
            if(!live){Edited.Remove(this);EndPreview();return;}
            if(Ready)frame=Frame;
            Release();RigsScene.Leave(this);
        }
        // A server that takes its time holds up other clips for a moment only.
        internal bool Opening=>network!=null&&gpu==null&&Time.realtimeSinceStartup-opened<3;
        float opened;
        internal bool Waiting{get;private set;}

        void Open(int start){
            Release();
            frame=start;clock=0;
            Waiting=true;
            if(RigsScene.MayOpen(this))Connect();
        }
        void Connect(){
            Waiting=false;opened=Time.realtimeSinceStartup;openFine=Fine;openSlots=detailSlots;
            try{
                string url=null,path=null;byte[] bytes=null;
                if(clip)bytes=clip.bytes;
                else if(source.StartsWith("file:",StringComparison.OrdinalIgnoreCase))path=new Uri(source).LocalPath;
                else if(source.Contains("://"))url=source;
                else path=Path.GetFullPath(source);
                network=new RigsStream(url,Application.temporaryCachePath,openFine,openSlots,path,Simulation,bytes,MovieBudget,FullCache);
            }catch(Exception e){Fail(e);}
        }
        // Settings that change what was loaded.
        bool Stale(){
            var d=gpu.clip;
            if(d.animated!=null)return d.animated.Budget<Math.Min(d.info.count,MovieBudget);
            if(d.Movie||d.spatial!=null)return false;
            if(d.IsStatic)return Fine!=openFine&&d.info.counts.Length>1;
            return Fine!=openFine||openFine&&detailSlots!=openSlots;
        }
        void Begin(){
            var d=network.clip;
            if(d.spatial!=null)SpatialSetup(d.spatial);
            var shaders=RigsShaders.Shared;
            gpu=new RigsGpu(d,shaders.select,shaders.splat,d.spatial?.Most??(d.dense?200000:50000),network.Slots);
            GpuSetup(gpu);
            frame=Mathf.Clamp(frame,0,FrameCount-1);
            Control();
            if(!held){
#if UNITY_ANDROID && !UNITY_EDITOR
                StartCoroutine(ShowWhenSteady(gpu));
#else
                Active.Add(this);
#endif
            }
#if RIGS_DEBUG
            Debug.Log($"RIGS stream ready initial={network.InitialBytes} gpu={gpu.BufferBytes} slots={network.Slots} local={network.Source.Local} http={network.Source.Requests}");
#endif
        }
        // A still scan beside others. It must not make the whole view coarser than a world on its own does.
        bool Prop=>RigsScene.Shared&&gpu.clip.IsStatic&&gpu.clip.spatial==null;
        int ScanBudget=>quality==RigsQuality.Fixed?visibleBudget:live?0:EditBudget;
        // Pick the controllers for this clip and the current settings.
        void Control(){
            StopControl();
            applied=(quality,adaptiveResolution,visibleBudget,Prop);
            if(held)return;
            var d=gpu.clip;
            if(!live){
                // No controllers: the frame rate means nothing here, and the render scale belongs to the project.
                if(d.animated!=null)d.animated.Visible=quality==RigsQuality.Fixed?visibleBudget:int.MaxValue;
                return;
            }
            bool mobile=Application.isMobilePlatform,scale=mobile&&adaptiveResolution,still=d.IsStatic&&!d.Movie;
            if(d.spatial?.Adaptive==true){
                d.spatial.FixedBudget=ScanBudget;
                var steps=AutoQuality.Scan(RigsDevice.Current,d.spatial.Most,scale,d.spatial.FixedBudget,out int start);
                if(steps.Length>1)auto=new AutoQuality(this,steps,start,scale);
            }
            else if(still){if(scale&&d.spatial==null)PipelineScale.Claim(this,Prop?.52f:.42f);}
            else{
                var steps=AutoQuality.Build(d.Movie,d.animated!=null&&quality==RigsQuality.Auto,scale,visibleBudget,out int start);
                if(mobile&&steps.Length>1)auto=new AutoQuality(this,steps,start,scale);
                else if(d.animated!=null)d.animated.Visible=quality==RigsQuality.Fixed?visibleBudget:int.MaxValue;
            }
        }
        void Solid(){
            if(createCollider&&solid==null&&gpu.clip.solidVertices!=null)solid=new RigsCollider(transform,gpu.clip);
            else if(!createCollider&&solid!=null){solid.Dispose();solid=null;}
            solid?.Update();
        }
        void StopControl(){auto?.Dispose();auto=null;PipelineScale.Release(this);}
        void Fail(Exception e){
            Release();
            // An error, not an exception: a missing file or a broken stream is a problem with the content, and an app
            // may treat logged exceptions as its own faults.
            if(live)Debug.LogError("RIGS cannot play this clip: "+e,this);
            else{editFailure=e;Debug.LogWarning("RIGS cannot show this clip: "+e.Message,this);}
            Failed?.Invoke(e);
        }
        void Update(){if(live)Step();}
        void Step(){
            if(Waiting&&RigsScene.MayOpen(this))Connect();
            if(network==null)return;
            if(network.failure!=null){Fail(network.failure);return;}
            if(!network.ready)return;
            if(gpu==null){
                try{Begin();}catch(Exception e){Fail(e);return;}
                RigsScene.Opened=Time.realtimeSinceStartupAsDouble;
                Loaded?.Invoke();
                // A handler may have closed or replaced the clip.
                if(gpu==null)return;
            }
            if(Stale()){Open(frame);return;}
            if(RigsScene.Shared){gpu.MakeLevels();gpu.TakeLevels();}
            if(applied!=(quality,adaptiveResolution,visibleBudget,Prop))Control();
            if(live)Solid();
            var pages=gpu.clip.spatial;
            if(pages!=null){
                if(pages.Flow)pages.Priority=detailPriority;
                pages.FixedBudget=ScanBudget;
                if(!live)pages.ReplayTime=Time.realtimeSinceStartup-editStart;
            }
            auto?.Update();
            network.Upload(gpu);
            if(SystemInfo.supportsAsyncGPUReadback)network.Feedback(gpu);
            if(!network.Show(frame)||!live||!playing||FrameCount<2)return;
            clock+=Time.deltaTime*FramesPerSecond*speed;
            int advance=(int)clock;clock-=advance;
            if(advance==0)return;
            // Only segmented movies can skip. The others decode every frame.
            int next=frame+(gpu.clip.animated!=null?advance:1);
            if(next>=FrameCount&&!loop){next=FrameCount-1;playing=false;clock=0;}
            frame=next%FrameCount;
            network.Show(frame);
        }
#if UNITY_ANDROID && !UNITY_EDITOR
        System.Collections.IEnumerator ShowWhenSteady(RigsGpu expected){
            var displays=new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            // Wait out swapchain creation and the initial URP render-scale change.
            int stable=0;
            while(displays.Count>0&&stable<120){
                yield return null;
                if(gpu!=expected||!isActiveAndEnabled)yield break;
                SubsystemManager.GetSubsystems(displays);
                bool running=displays.Exists(x=>x.running);
                if(running&&Time.unscaledDeltaTime<.04f)stable++;
                else stable=0;
                if(Time.timeSinceLevelLoad>12f&&running)break;
            }
#if RIGS_OPENXR
            if(displays.Count>0){
                bool cpu=XrPerformanceSettingsFeature.SetPerformanceLevelHint(PerformanceDomain.Cpu,PerformanceLevelHint.SustainedHigh);
                bool graphics=XrPerformanceSettingsFeature.SetPerformanceLevelHint(PerformanceDomain.Gpu,PerformanceLevelHint.SustainedHigh);
#if RIGS_DEBUG
                Debug.Log($"RIGS sustained performance cpu={cpu} gpu={graphics}");
#endif
            }
#endif
#if RIGS_DEBUG
            Debug.Log("RIGS stereo ready");
#endif
            if(!held)Active.Add(this);
        }
#if RIGS_DEBUG
        float last;
        int ticks,changes,prev=-1;
        void LateUpdate(){
            // Do not queue readback while the first indirect buffers are being populated.
            if(!Ready||held||gpu.Passes<16)return;
            ticks++;
            if(prev!=Frame){changes++;prev=Frame;}
            float now=Time.realtimeSinceStartup;
            if(now-last<2)return;
            Debug.Log($"RIGS sample mode=stream xr={gpu.SinglePass} api={SystemInfo.graphicsDeviceType} begin={RigsFeature.Began} passes={gpu.Passes} single={gpu.SinglePass} multi={SystemInfo.supportsMultiview} eye={gpu.EyeWidth} budget={Limit} ndc={gpu.Ndc} cam={Camera.allCamerasCount} rendered={Time.renderedFrameCount} fps={ticks/(now-last):F1} poses={changes/(now-last):F1} frame={Frame} pages={ResidentPages} originals={gpu.clip.spatial?.Original} missing={gpu.clip.spatial?.Missing} bytes={NetworkBytes} hits={network?.Source.Hits} cpu={network?.PeakBytes} gpu={gpu.BufferBytes} alloc={UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()}");
            last=now;ticks=changes=0;
            if(SystemInfo.supportsAsyncGPUReadback)UnityEngine.Rendering.AsyncGPUReadback.Request(gpu.args,r=>{
                if(!r.hasError)Debug.Log("RIGS instances="+r.GetData<uint>()[1]+" vertices="+r.GetData<uint>()[0]);
            });
        }
#endif
#endif
        void Release(){
            Waiting=false;
            if(gpu!=null)StopControl();
            solid?.Dispose();solid=null;
            Active.Remove(this);
            network?.Dispose();network=null;
            gpu?.Dispose();gpu=null;
            RigsScene.Trim();
        }
    }
}
