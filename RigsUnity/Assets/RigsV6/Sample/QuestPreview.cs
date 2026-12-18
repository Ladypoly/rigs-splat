#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace RigsV6
{
    // Game view only. Both eyes use the renderer's real shared cut and instanced draw.
    public sealed class QuestPreview : MonoBehaviour
    {
        public ComputeShader selection;
        public Shader splats;
        public enum Test { Church, Haus, Lioness, Tree, MMA }
        public Test scene=Test.Church;
        public bool bothEyes;
        [SerializeField] internal DetailPriority priority;
        [Range(.1f,5)] public float movement=2.4f;
        [Range(45,105)] public float fieldOfView=70;
        const int W=750,H=824;
        internal static readonly string[] Files={"DetailPC/Church-Refit.rigs","Spatial/Haus-Spatial.rigs","Motion/scans/Lioness-Spatial.rigs","V6/Perch-v6.rigs","MMA/mma.rigs"};
        RigsStream stream;
        RigsGpu gpu;
        CommandBuffer cmd;
        RenderTexture stereo,left,right;
        Vector3 position;
        float pitch,yaw,fps,elapsed,clock;
        int ticks,goal,oldRate,oldVsync;
        bool paused,drag,hide,demo;
        Test loaded;
        string error;
        bool church=>scene==Test.Church;
        bool animated=>movie||scene==Test.Tree;
        bool subject=>animated||scene==Test.Lioness;
        bool movie=>scene==Test.MMA;
        public bool Running=>gpu!=null;
        public int Selected=>gpu?.clip.spatial?.Selected??(Running?Math.Min(gpu.capacity,gpu.clip.info.count):0);
        public int Frame=>stream?.Current??0;
        internal void OnEnable(){
            oldRate=Application.targetFrameRate;oldVsync=QualitySettings.vSyncCount;
            QualitySettings.vSyncCount=0;Application.targetFrameRate=72;
            cmd=new CommandBuffer{name="RIGS Quest 2 preview"};
            stereo=new RenderTexture(W,H,24,RenderTextureFormat.ARGB32){dimension=TextureDimension.Tex2DArray,volumeDepth=2};
            left=new RenderTexture(W,H,0,RenderTextureFormat.ARGB32);
            right=new RenderTexture(W,H,0,RenderTextureFormat.ARGB32);
            stereo.Create();left.Create();right.Create();
            Load(scene);
        }
        void Release(){
            stream?.Dispose();stream=null;
            gpu?.Dispose();gpu=null;
        }
        internal void OnDisable(){
            cmd?.Release();cmd=null;
            Release();
            foreach(var rt in new[]{stereo,left,right})if(rt){rt.Release();DestroyImmediate(rt);}
            Application.targetFrameRate=oldRate;QualitySettings.vSyncCount=oldVsync;
        }
        void Home(){
            Quaternion rot;
            if(church)PerchViewer.ChurchView(out position,out rot);
            else if(subject){position=Vector3.zero;rot=Quaternion.identity;}
            else PerchViewer.HouseView(0,out position,out rot);
            pitch=Mathf.DeltaAngle(0,rot.eulerAngles.x);yaw=rot.eulerAngles.y;
            fieldOfView=church?PerchViewer.ChurchFov:subject?74:80;
            drag=false;
        }
        internal void NextPriority()=>priority=(DetailPriority)(((int)priority+1)%HausMenu.Priorities.Length);
        void Corner(){
            position=new Vector3(-5.25f,1.05f,-5.45f);
            pitch=50;yaw=32;fieldOfView=90;drag=false;
        }
        public void Load(Test next){
            if((uint)next>=Files.Length)next=Test.Church;
            bool reset=stream==null||loaded!=next;
            Release();scene=loaded=next;
            paused=false;goal=0;clock=0;error=null;
            if(reset)Home();
            var path=Path.GetFullPath(Path.Combine(Application.dataPath,"../../outputs",Files[(int)scene]));
            if(movie)path=SceneLibrary.Preferred(path);
            else{
                // Refitted copies keep the original file name in their own folder.
                var sharp=Path.GetFullPath(Path.Combine(Application.dataPath,"../../outputs/Sharp",Path.GetFileName(path)));
                if(File.Exists(sharp))path=sharp;
            }
            demo=false;
            if(church&&!File.Exists(path)){
                path=Path.GetFullPath(Path.Combine(Application.dataPath,"../../outputs/Demo/Courtyard.rigs"));
                demo=true;
                if(!File.Exists(path)){error="Run python tools/gs_import/demo_scene.py in the repository to create a sample courtyard.";return;}
            }
            if(!File.Exists(path)){error="Missing "+path;return;}
            stream=new RigsStream("",Application.temporaryCachePath,!animated,0,path);
        }
        void Controls(float dt){
            var k=Keyboard.current;var m=Mouse.current;
            if(!Application.isFocused||k==null)return;
            if(k.rKey.wasPressedThisFrame)Home();
            if(church&&!demo&&k.gKey.wasPressedThisFrame)Corner();
            if(k.hKey.wasPressedThisFrame)hide=!hide;
            if(k.fKey.wasPressedThisFrame)NextPriority();
            if(k.tabKey.wasPressedThisFrame)bothEyes=!bothEyes;
            if(k.spaceKey.wasPressedThisFrame)paused=!paused;
            if(m!=null){
                float y=m.position.ReadValue().y;
                if(m.leftButton.wasPressedThisFrame||m.rightButton.wasPressedThisFrame)drag=hide||y>48&&y<Screen.height-60;
                if(!m.leftButton.isPressed&&!m.rightButton.isPressed)drag=false;
                if(drag){
                    var delta=m.delta.ReadValue();
                    yaw+=delta.x*.16f;pitch=Mathf.Clamp(pitch-delta.y*.16f,-86,86);
                }
                fieldOfView=Mathf.Clamp(fieldOfView-m.scroll.ReadValue().y*.025f,45,105);
            }
            float Axis(Key a,Key b)=>(k[a].isPressed?1:0)-(k[b].isPressed?1:0);
            var v=new Vector3(Axis(Key.D,Key.A),Axis(Key.E,Key.Q),Axis(Key.W,Key.S));
            position+=Quaternion.Euler(0,yaw,0)*v.normalized*(movement*dt*(k.leftShiftKey.isPressed?3:1)*(subject?.35f:1));
        }
        void Update()=>Render(Math.Min(.05f,Time.unscaledDeltaTime));
        internal string Failure=>error;
        internal DetailPriority? ActivePriority=>gpu?.clip.spatial?.Priority;
        internal bool FlowActive=>gpu?.clip.spatial?.Flow==true;
        internal void Render(float dt){
            if(scene!=loaded)Load(scene);
            if(Application.isPlaying)Controls(dt);
            elapsed+=Time.unscaledDeltaTime;ticks++;
            if(elapsed>=.5f){fps=ticks/elapsed;ticks=0;elapsed=0;}
            if(stream==null)return;
            if(stream.failure!=null){error=stream.failure.Message;Release();return;}
            if(!stream.ready)return;
            var clip=stream.clip;
            var page=clip.spatial;
            if(gpu==null){
                if(page!=null){
                    page.EnableResidency();
                    page.EnableFlow();
                }
                gpu=new RigsGpu(clip,selection,splats,page?.Capacity??50000);
                if(scene!=Test.Tree)gpu.Compact();
                gpu.SetMotion(true);gpu.Focus(true);
                Debug.Log($"RIGS simulator {scene} stereo {W}x{H} local, {gpu.BufferBytes} GPU bytes");
            }
            if(page!=null)page.Priority=priority;
            stream.Upload(gpu);
            if(animated&&stream.Show(goal)&&!paused){
                clock+=dt*clip.info.fps;
                if(clock>=1){clock-=Mathf.Floor(clock);goal=(goal+1)%clip.info.frames;stream.Show(goal);}
            }
            var rotation=Quaternion.Euler(pitch,yaw,0);
            float scale=PerchViewer.SubjectScale(movie,scene==Test.Lioness);
            var model=subject?RigsGpu.Model(clip,Matrix4x4.TRS(Vector3.forward*(movie?1.32f:1.05f),PerchViewer.SubjectRotation(movie,0),Vector3.one*scale)):Matrix4x4.Scale(new Vector3(1,-1,1));
            var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(fieldOfView,(float)W/H,.01f,10000),true);
            RigsGpu.View Eye(float sign){
                var pose=Matrix4x4.TRS(position+rotation*Vector3.right*(.032f*sign),rotation,new Vector3(1,1,-1));
                return new RigsGpu.View(model,pose.inverse,projection,W,H);
            }
            var request=new RigsGpu.Request{left=Eye(-1),right=Eye(1),instanced=true,limit=Math.Max(50000,page?.TierBudget??0),width=W,height=H,frame=Frame};
            page?.Observe(request);
            cmd.Clear();gpu.Prepare(CommandBufferHelpers.GetComputeCommandBuffer(cmd),request);
            cmd.SetRenderTarget(stereo,0,CubemapFace.Unknown,-1);
            cmd.ClearRenderTarget(true,true,Color.black);
            cmd.EnableShaderKeyword("STEREO_INSTANCING_ON");
            gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),request);
            cmd.DisableShaderKeyword("STEREO_INSTANCING_ON");cmd.SetInstanceMultiplier(1);
            cmd.CopyTexture(stereo,0,0,left,0,0);
            cmd.CopyTexture(stereo,1,0,right,0,0);
            Graphics.ExecuteCommandBuffer(cmd);
        }
        public RenderTexture EyeImage(bool second)=>second?right:left;
        void OnGUI(){
            float width=Screen.width,height=Screen.height;
            int eyes=bothEyes?2:1;
            float size=Mathf.Min(width/eyes,(height-(hide?0:100))*W/H);
            if(Running&&size>0){
                for(int i=0;i<eyes;i++)GUI.DrawTexture(new Rect((width-size*eyes)*.5f+i*size,(height-size*H/W)*.5f,size,size*H/W),i==0?left:right);
            }else GUI.Label(new Rect(14,64,width-28,72),error??"Loading local scan…");
            if(hide)return;
            int chosen=GUI.Toolbar(new Rect(8,8,width-16,26),(int)scene,HausMenu.Names);
            if(chosen!=(int)scene)Load((Test)chosen);
            if(GUI.Button(new Rect(8,37,96,23),bothEyes?"Single eye":"Stereo pair"))bothEyes=!bothEyes;
            if(GUI.Button(new Rect(108,37,74,23),"Reset  R"))Home();
            if(church&&!demo&&GUI.Button(new Rect(186,37,115,23),"Grass corner  G"))Corner();
            if(animated&&GUI.Button(new Rect(186,37,84,23),paused?"Resume":"Pause"))paused=!paused;
            var p=gpu?.clip.spatial;
            if(p!=null&&GUI.Button(new Rect(306,37,160,23),"Detail: "+HausMenu.Priorities[(int)priority]+"  F"))NextPriority();
            string detail=demo?"Sample courtyard":animated?$"Pose {Frame+1} / {stream?.clip?.info.frames}":$"Flow   {p?.Missing??0} pending   {p?.OffscreenLoads??0} prefetched";
            GUI.Label(new Rect(10,height-45,width-18,21),$"Quest 2 preview    750 × 824 per eye    {Selected:N0} splats    {detail}    PC {fps:F0} fps");
            GUI.Label(new Rect(10,height-24,width-18,21),"Drag to look    WASD move    Q/E height    Shift fast    Wheel FOV    Tab stereo    H hide");
        }
    }
}
#endif
