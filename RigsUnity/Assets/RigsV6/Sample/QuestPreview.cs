#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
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
        public bool bothEyes;
        [SerializeField] internal DetailPriority priority;
        [Range(.1f,5)] public float movement=1;
        [Range(45,105)] public float fieldOfView=70;
        const int W=750,H=824;
        const string Last="RIGS.Simulator.File";
        RigsStream stream;
        RigsGpu gpu;
        CommandBuffer cmd;
        RenderTexture stereo,left,right;
        Vector3 position,center;
        float pitch,yaw,fps,elapsed,clock,reach=1;
        int ticks,goal,oldRate,oldVsync;
        bool paused,drag,hide,animated;
        string file="",error;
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
            // Reopen the last file of this project. Nothing else loads by itself.
            if(Application.isPlaying){
                var last=EditorUserSettings.GetConfigValue(Last);
                if(File.Exists(last))Open(last);
            }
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
        // Scans often have a few splats far away or a sky. Frame the part that holds most cells.
        void Measure(RigsClip clip){
            if(animated){center=Vector3.zero;reach=.75f;return;}
            center=clip.Center;reach=clip.info.radius;
            var b=clip.info.boxes;
            if(clip.spatial!=null&&b!=null&&b.Length>=160){
                int n=b.Length/10;
                float Mid(int axis)=>(float)Enumerable.Range(0,n).Select(i=>b[10*i+axis]).OrderBy(x=>x).ElementAt(n/2);
                var c=center=new Vector3(Mid(0),Mid(1),Mid(2));
                reach=Enumerable.Range(0,n).Select(i=>Vector3.Distance(c,new Vector3(b[10*i],b[10*i+1],b[10*i+2]))).OrderBy(x=>x).ElementAt(n*4/5);
            }
            reach=Mathf.Max(reach,.01f);center.y=-center.y;
        }
        internal void Outside(){
            pitch=animated?0:12;yaw=animated?0:20;fieldOfView=70;drag=false;
            position=center+Quaternion.Euler(pitch,yaw,0)*Vector3.back*(1.6f*reach);
        }
        internal void Inside(){position=center;pitch=yaw=0;fieldOfView=80;drag=false;}
        internal void NextPriority()=>priority=(DetailPriority)(((int)priority+1)%HausMenu.Priorities.Length);
        public void Open(string path){
            Release();file=path;error=null;paused=false;goal=0;clock=0;
            if(!File.Exists(path)){error="Cannot find "+path;return;}
            int kind=SceneLibrary.Preset(path);
            if(kind<0){error=Path.GetFileName(path)+" is not a .rigs file this player can open.";return;}
            animated=kind==3||kind==16;
            stream=new RigsStream("",Application.temporaryCachePath,!animated,0,path);
        }
        void Choose(){
            if(!this)return;
            var start=File.Exists(file)?Path.GetDirectoryName(file):Application.dataPath;
            var path=EditorUtility.OpenFilePanel("Open a .rigs file",start,"rigs");
            if(path=="")return;
            EditorUserSettings.SetConfigValue(Last,path);Open(path);
        }
        void Controls(float dt){
            var k=Keyboard.current;var m=Mouse.current;
            if(!Application.isFocused||k==null)return;
            if(k.oKey.wasPressedThisFrame)EditorApplication.delayCall+=Choose;
            if(k.rKey.wasPressedThisFrame)Outside();
            if(k.iKey.wasPressedThisFrame)Inside();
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
            position+=Quaternion.Euler(0,yaw,0)*v.normalized*(movement*dt*(k.leftShiftKey.isPressed?3:1)*Mathf.Clamp(reach,.2f,8));
        }
        void Update()=>Render(Math.Min(.05f,Time.unscaledDeltaTime));
        internal string Failure=>error;
        internal DetailPriority? ActivePriority=>gpu?.clip.spatial?.Priority;
        internal bool FlowActive=>gpu?.clip.spatial?.Flow==true;
        internal void Render(float dt){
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
                RigsPlayer.DefaultGpu(gpu);
                Measure(clip);Outside();
                Debug.Log($"RIGS simulator {Path.GetFileName(file)} stereo {W}x{H}, {gpu.BufferBytes} GPU bytes");
            }
            if(page!=null)page.Priority=priority;
            stream.Upload(gpu);
            if(animated&&stream.Show(goal)&&!paused){
                clock+=dt*clip.info.fps;
                if(clock>=1){clock-=Mathf.Floor(clock);goal=(goal+1)%clip.info.frames;stream.Show(goal);}
            }
            var rotation=Quaternion.Euler(pitch,yaw,0);
            // Animations have no real size, so show them about as large as a person at arm's length.
            var model=animated?RigsGpu.Model(clip,Matrix4x4.TRS(Vector3.zero,Quaternion.Euler(0,19,0),Vector3.one*(clip.Movie?.24f:1.8f/clip.info.radius))):Matrix4x4.Scale(new Vector3(1,-1,1));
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
            }else GUI.Label(new Rect(14,64,width-28,72),error??(stream==null?"Open a .rigs file to start. Convert your own splats with RIGS > Convert...":"Loading "+Path.GetFileName(file)));
            if(hide)return;
            if(GUI.Button(new Rect(8,8,150,26),"Open .rigs file...  O"))EditorApplication.delayCall+=Choose;
            GUI.Label(new Rect(168,11,width-176,21),Path.GetFileName(file));
            if(GUI.Button(new Rect(8,37,96,23),bothEyes?"Single eye":"Stereo pair"))bothEyes=!bothEyes;
            if(!Running)return;
            if(GUI.Button(new Rect(108,37,84,23),"Outside  R"))Outside();
            if(GUI.Button(new Rect(196,37,74,23),"Inside  I"))Inside();
            if(animated&&GUI.Button(new Rect(274,37,84,23),paused?"Resume":"Pause"))paused=!paused;
            var p=gpu?.clip.spatial;
            if(p!=null&&GUI.Button(new Rect(274,37,160,23),"Detail: "+HausMenu.Priorities[(int)priority]+"  F"))NextPriority();
            string detail=animated?$"Pose {Frame+1} / {stream?.clip?.info.frames}":p!=null?$"{p.Missing} pending   {p.OffscreenLoads} prefetched":"";
            GUI.Label(new Rect(10,height-45,width-18,21),$"Quest 2 preview    750 × 824 per eye    {Selected:N0} splats    {detail}    PC {fps:F0} fps");
            GUI.Label(new Rect(10,height-24,width-18,21),"Drag to look    WASD move    Q/E height    Shift fast    Wheel FOV    Tab stereo    H hide");
        }
    }
}
#endif
