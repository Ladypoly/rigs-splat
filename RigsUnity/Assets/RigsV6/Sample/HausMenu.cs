using UnityEngine;
using System.Collections.Generic;
using UnityEngine.XR;
using System.Collections;
using System.IO;

namespace RigsV6
{
    // World-space menu for Touch and bare hands, independent of the clip loader.
    internal sealed class HausMenu : MonoBehaviour
    {
        internal static readonly int[] Scenes={RigsPlayer.ChurchFlow,RigsPlayer.HausFlow,RigsPlayer.LionessFlow,3,16};
        internal static readonly string[] Names={"Church ruin","Haus","Lioness","Tree creature","MMA"};
        static int Index(int id)=>System.Array.IndexOf(Scenes,id);
        int sceneIndex;
        List<string> extra=new List<string>();
        string custom=>sceneIndex<Scenes.Length?null:extra[sceneIndex-Scenes.Length];
        int choice=>custom==null?Scenes[sceneIndex]:customChoice;
        int customChoice=-1;
        string message;
        string DisplayName(string path){
            var label=Path.GetFileNameWithoutExtension(path);
            return label.Length<=16?label:label.Substring(0,14)+"..";
        }
        void SelectScene(int index){
            sceneIndex=index;message=null;
            if(custom!=null){
                customChoice=SceneLibrary.Preset(custom);
                link=0;stream=false;
            }
        }
        static readonly string[] Links={"Local","PC direct","Wi-Fi   50 Mbps","4G   12 Mbps","Weak   4 Mbps"};
        static readonly string[] Delays={"","","20 ms  +/- 6 ms","60 ms  +/- 20 ms","120 ms  +/- 45 ms"};
        int link,fidelity;
        static readonly string[] Quality={"Adaptive  750","High  1008","Ultra  1296"};
        static readonly string[] MovieQuality={"Auto","100k splats","150k splats"};
        // Where the detailed splats go. The total stays the same.
        internal static readonly string[] Priorities={"Balanced","Range   far","FOV   wide"};
        static readonly string[] PriorityHints={"Balanced: close surfaces and view centre first.","Range: detail reaches further, close is softer.","FOV: detail fills the edges, centre is softer."};
        int priority;
        static readonly float[] Scales={.1f,.25f,.5f,.75f,1f,1.25f,1.5f,2f,3f,5f,10f};
        PerchViewer viewer;
        RigsPlayer p;
        Font font,label;
        Texture2D logo;
        GameObject root;
        Mesh mesh;
        Material mat;
        HausPointer pointer;
        int hover=-1;
        readonly List<Vector3> verts=new List<Vector3>(1024);
        readonly List<Vector4> uv=new List<Vector4>(1024),box=new List<Vector4>(1024);
        readonly List<Color32> colors=new List<Color32>(1024);
        readonly List<int> indices=new List<int>(1536);
        static readonly string[] Fields={"Scene","Source","Scale","Quality","Detail"};
        bool pressed,cancel,axisHeld,stream;
        int line;
        // Loading waits for a short pause, so stepping through a list opens only the last choice.
        const float Settle=.6f;
        float next,due;
        public bool Blocked{get;private set;}
        public float Scale{get;private set;}=1;
        internal void GrabScale(float value){Scale=value;}
        public void Init(PerchViewer owner){
            viewer=owner;p=owner.player;
            if(HausCompare.Mode()=="menucheck")StartCoroutine(Check());
        }
        void Build(){
            font=AltTheme.Text();label=AltTheme.Label();logo=AltTheme.Logo();
            root=new GameObject("RIGS settings",typeof(MeshFilter),typeof(MeshRenderer));
            root.SetActive(false);
            root.transform.localScale=Vector3.one*.00125f;
            mesh=new Mesh{name="RIGS panel"};mesh.MarkDynamic();
            root.GetComponent<MeshFilter>().sharedMesh=mesh;
            mat=new Material(Resources.Load<Shader>("HausPanel"));
            if(logo)mat.SetTexture("_LogoTex",logo);
            var renderer=root.GetComponent<MeshRenderer>();
            renderer.sharedMaterial=mat;renderer.sortingOrder=250;
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            pointer=new HausPointer(viewer,root.transform,mat);
        }
        // Corners in order: bottom left, top left, top right, bottom right.
        void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color32 ink){
            int n=verts.Count;
            verts.Add(a);verts.Add(b);verts.Add(c);verts.Add(d);
            for(int i=0;i<4;i++)colors.Add(ink);
            indices.Add(n);indices.Add(n+1);indices.Add(n+2);indices.Add(n);indices.Add(n+2);indices.Add(n+3);
        }
        void Quad(float x,float y,float right,float top,Color32 ink)=>
            Quad(new Vector2(x,y),new Vector2(x,top),new Vector2(right,top),new Vector2(right,y),ink);
        void Picture(float x,float y,float right,float top){
            Quad(x,y,right,top,AltTheme.Porcelain);
            uv.Add(new Vector4(0,0,2));uv.Add(new Vector4(0,1,2));uv.Add(new Vector4(1,1,2));uv.Add(new Vector4(1,0,2));
            for(int i=0;i<4;i++)box.Add(Vector4.zero);
        }
        // Rounded shape around a line from a to b. The shader draws the corners and an optional outline.
        void Shape(Vector2 a,Vector2 b,float half,float radius,Color32 ink,float outline=0){
            Vector2 mid=(a+b)*.5f,along=b-a;
            float length=along.magnitude*.5f;
            along=length>0?along/(2*length):Vector2.right;
            var up=new Vector2(-along.y,along.x);
            float w=length+1.5f,h=half+1.5f; // room for a smooth edge
            Quad(mid-along*w-up*h,mid-along*w+up*h,mid+along*w+up*h,mid+along*w-up*h,ink);
            for(int i=0;i<4;i++){
                uv.Add(new Vector4(radius,outline,3));
                box.Add(new Vector4(i<2?-w:w,i==0||i==3?-h:h,length,half));
            }
        }
        void Card(float x,float y,float right,float top,float radius,Color32 ink,float outline=0)=>
            Shape(new Vector2(x,(y+top)*.5f),new Vector2(right,(y+top)*.5f),(top-y)*.5f,radius,ink,outline);
        void Chevron(float x,float y,int direction,Color32 ink){
            const float size=10,half=2.6f;
            var tip=new Vector2(x+direction*size*.5f,y);
            // The line shape ends flush, so extend it by its radius for a round tip.
            foreach(int side in new[]{-1,1}){
                var end=new Vector2(x-direction*size*.5f,y+side*size);
                var cap=(end-tip).normalized*half;
                Shape(tip-cap,end+cap,half,half,ink);
            }
        }
        // Returns the x position after the last letter. Labels are capitals with a little spacing.
        float Write(string text,float x,float y,float size,Color32 color,float align=0,bool caps=false){
            float scale=size/48f,gap=caps?size*.02f:0;
            var face=caps?label:font;
            if(caps)text=text.ToUpperInvariant();
            if(align>0){
                float width=-gap;
                foreach(char c in text)if(face.GetCharacterInfo(c,out var g,48))width+=g.advance*scale+gap;
                x-=width*align;
            }
            y-=size*.35f;
            foreach(char c in text){
                if(!face.GetCharacterInfo(c,out var glyph,48))continue;
                if(c!=' '){
                    Quad(x+scale*glyph.minX,y+scale*glyph.minY,x+scale*glyph.maxX,y+scale*glyph.maxY,color);
                    float page=caps?1:0;
                    uv.Add(new Vector4(glyph.uvBottomLeft.x,glyph.uvBottomLeft.y,page));uv.Add(new Vector4(glyph.uvTopLeft.x,glyph.uvTopLeft.y,page));
                    uv.Add(new Vector4(glyph.uvTopRight.x,glyph.uvTopRight.y,page));uv.Add(new Vector4(glyph.uvBottomRight.x,glyph.uvBottomRight.y,page));
                    for(int i=0;i<4;i++)box.Add(Vector4.zero);
                }
                x+=scale*glyph.advance+gap;
            }
            return x;
        }
        void Toggle(bool open){
            if(!open&&due>0)Apply();
            due=0;
            p.MenuOpen=open;
            if(!open){if(root)root.SetActive(false);return;}
            if(!root)Build();
            pointer.Reset();hover=-1;
            extra=SceneLibrary.Discover(SceneLibrary.Folder);
            fidelity=p.Fidelity;priority=(int)p.Priority;stream=p.Streaming;link=stream?p.Simulation+1:0;line=0;axisHeld=true;
            int local=extra.IndexOf(p.UserScene);
            SelectScene(local>=0?Scenes.Length+local:Mathf.Max(0,Index(p.Test)));
            Debug.Log($"RIGS library {extra.Count} additional files");
            root.transform.SetPositionAndRotation(transform.position+transform.forward*1.03f-transform.up*((HausPointer.Top+HausPointer.Bottom)*.5f*root.transform.localScale.y),transform.rotation);
            root.SetActive(true);Paint();
            Debug.Log("Haus menu open");
        }
        void Paint(){
            const string letters="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 <>.,:!?+-/()_'";
            label.RequestCharactersInTexture(letters,48);
            font.RequestCharactersInTexture(letters+(custom==null?"":DisplayName(custom))+(p.UserScene==null?"":DisplayName(p.UserScene)),48);
            mat.mainTexture=font.material.mainTexture;
            mat.SetTexture("_LabelTex",label.material.mainTexture);
            verts.Clear();indices.Clear();uv.Clear();box.Clear();colors.Clear();
            // Charcoal panel with a raised head, squared off where it meets the rows.
            Card(-HausPointer.Side,HausPointer.Bottom,HausPointer.Side,HausPointer.Top,28,AltTheme.Panel);
            Card(-416,216,416,329,28,AltTheme.Head);Card(-416,216,416,260,0,AltTheme.Head);
            Write("Point, then pinch or trigger",-372,299,23,AltTheme.Grey,0,true);
            float end=Write("RIGS splats",-374,254,42,AltTheme.Porcelain);
            Write(".",end,254,42,AltTheme.Teal);
            if(logo){
                float wide=252,tall=wide*logo.height/logo.width;
                Picture(372-wide,272-tall*.5f,372,272+tall*.5f);
            }
            const float half=HausPointer.RowHalf;
            for(int i=0;i<Fields.Length;i++){
                float h=HausPointer.RowY(i);
                bool selected=i==line;
                Card(-382,h-half,382,h+half,16,selected?AltTheme.TealFill:AltTheme.Head);
                Write(Fields[i],-358,h,26,selected?AltTheme.Porcelain:AltTheme.Grey,0,true);
                string value=i==0?(custom==null?Names[sceneIndex]:DisplayName(custom)):i==1?Links[link]:i==3?(choice==16?MovieQuality[fidelity]:choice==3?"Auto":choice==5?"Static":Quality[fidelity]):i==4?(choice>=18?Priorities[priority]:"Spatial scans only"):Scale.ToString("0.##")+"x";
                for(int side=0;side<2;side++){
                    bool over=hover==i*2+side;
                    float x=side==0?-130:338;
                    Card(x-36,h-25,x+36,h+25,25,over?AltTheme.TealBright:selected?AltTheme.Panel:AltTheme.Chip);
                    Chevron(x,h,side==0?-1:1,over?AltTheme.Deep:AltTheme.Porcelain);
                }
                Write(value,104,h,32,AltTheme.Porcelain,.5f);
            }
            string description=p.Failed?"That didn't load. Change the scene or source to try again.":link>1?"PC simulation   /   "+Delays[link]:
                (p.Streaming?"Streaming":"On headset")+"    /    "+(p.UserScene!=null?DisplayName(p.UserScene):Index(p.Test)<0?"Benchmark":Names[Index(p.Test)])+"    /    "+(p.auto!=null?(int)p.auto.Splats:p.gpu?.clip.mint?.Budget??p.visibleBudget)/1000+"k";
            if(fidelity>0&&choice>=18&&!p.Failed)description="62.5k target   /   May fall below 40 fps";
            if(fidelity>0&&choice==16&&!p.Failed)description="More splats and pixels   /   Lower frame rate";
            if(line==4&&choice>=18&&!p.Failed)description=PriorityHints[priority];
            if(due>0||!p.Ready&&!p.Failed)description="Loading splats...";
            if(choice<0)description="We can't open this file. Try copying it over again.";
            else if(!stream&&!File.Exists(custom??SceneLibrary.FileFor(choice)))description="This scene isn't on the headset. Try PC direct.";
            else if(message!=null)description=message;
            Write(description,0,-184,26,AltTheme.Grey,.5f);
            Write("Menu or B to close",0,-225,23,AltTheme.Grey,.5f,true);
            mesh.Clear();mesh.SetVertices(verts);mesh.SetColors(colors);mesh.SetUVs(0,uv);mesh.SetUVs(1,box);
            mesh.SetTriangles(indices,0,true);
        }
        void Adjust(int direction){
            message=null;
            if(line==0){
                int total=Scenes.Length+extra.Count;
                SelectScene((sceneIndex+direction+total)%total);
            }
            if(line==1&&custom!=null)message="Folder scenes use local playback.";
            else if(line==1){link=(link+direction+Links.Length)%Links.Length;stream=link>0;}
            if(line==3&&(choice>=18||choice==16))fidelity=(fidelity+direction+Quality.Length)%Quality.Length;
            if(line==4&&choice>=18)priority=(priority+direction+Priorities.Length)%Priorities.Length;
            if(line==2){
                for(int n=0;n<Scales.Length;n++){
                    float candidate=Scales[direction>0?n:Scales.Length-1-n];
                    if((candidate-Scale)*direction>.0001f){Resize(candidate);break;}
                }
            }
            p.Priority=(DetailPriority)priority;
            if(line==0||line==1||line==3)due=Changed?Time.unscaledTime+Settle:0;
            Paint();
        }
        void Resize(float value){
            float old=Scale;Scale=value;viewer.ScaleBy(Scale/old);
        }
        int profile=>Mathf.Max(0,link-1);
        bool Changed=>custom!=p.UserScene||fidelity!=p.Fidelity||profile!=p.Simulation||choice!=p.Test||stream!=p.Streaming||p.Failed;
        // Load the shown scene, source and quality when they differ from the open ones. The menu stays open.
        void Apply(){
            due=0;
            if(choice<0||!stream&&!File.Exists(custom??SceneLibrary.FileFor(choice))){
                Paint();return;
            }
            if(Changed){
                // Keep the viewpoint when only source or quality changes.
                bool moved=custom!=p.UserScene||choice!=p.Test;
                var panel=root.transform;
                var offset=transform.InverseTransformPoint(panel.position);
                var turn=Quaternion.Inverse(transform.rotation)*panel.rotation;
                if(moved)viewer.Recenter();
                p.Fidelity=fidelity;
                p.Choose(choice,stream,profile,custom);
                if(moved){
                    // A new scene starts from its own origin. Carry the open menu along with the head.
                    viewer.HeadPose();
                    panel.SetPositionAndRotation(transform.TransformPoint(offset),transform.rotation*turn);
                }
            }
            Debug.Log($"Haus menu apply test={choice} stream={stream} sim={profile} scale={Scale} detail={p.Priority}");
            Paint();
        }
        void Update(){
            if(!p||!Application.isFocused)return;
            var l=InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            var r=InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            l.TryGetFeatureValue(CommonUsages.menuButton,out bool menu);
            r.TryGetFeatureValue(CommonUsages.primaryButton,out bool a);
            r.TryGetFeatureValue(CommonUsages.secondaryButton,out bool b);
            l.TryGetFeatureValue(CommonUsages.primary2DAxis,out var stick);
            r.TryGetFeatureValue(CommonUsages.primary2DAxis,out var other);
#if ENABLE_INPUT_SYSTEM
            var left=UnityEngine.InputSystem.XR.XRController.leftHand;
            var right=UnityEngine.InputSystem.XR.XRController.rightHand;
            menu|=left?.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("menu")?.isPressed??false;
            a|=right?.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("primaryButton")?.isPressed??false;
            b|=right?.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("secondaryButton")?.isPressed??false;
            if(stick.sqrMagnitude<.01f)stick=left?.TryGetChildControl<UnityEngine.InputSystem.Controls.Vector2Control>("thumbstick")?.ReadValue()??Vector2.zero;
            if(other.sqrMagnitude<.01f)other=right?.TryGetChildControl<UnityEngine.InputSystem.Controls.Vector2Control>("thumbstick")?.ReadValue()??Vector2.zero;
#endif
            menu|=HybridHands.Read(0).menu;
            if(other.sqrMagnitude>stick.sqrMagnitude)stick=other;
            if(p.MenuOpen){
                int hit=pointer.Point(out bool click);
                if(hit!=hover){hover=hit;Paint();}
                if((menu&&!pressed)||(b&&!cancel))Toggle(false);
                else if(click&&hit>=0){line=hit/2;Adjust((hit&1)==0?-1:1);}
                else if(stick.sqrMagnitude<.09f)axisHeld=false;
                else if(stick.sqrMagnitude>.4f&&!axisHeld){
                    axisHeld=true;
                    if(Mathf.Abs(stick.y)>Mathf.Abs(stick.x)){line=(line+(stick.y>0?Fields.Length-1:1))%Fields.Length;Paint();}
                    else Adjust(stick.x>0?1:-1);
                }
            }else if(menu&&!pressed||p.Failed&&!Blocked&&Time.unscaledTime>=next){
                Toggle(true);next=Time.unscaledTime+5;
            }
            if(due>0&&Time.unscaledTime>=due)Apply();
            if(p.MenuOpen&&Time.unscaledTime>next){Paint();next=Time.unscaledTime+.6f;}
            Blocked=p.MenuOpen||Blocked&&(a||b||menu||stick.sqrMagnitude>.09f);
            pressed=menu;cancel=b;
        }
        void OnDestroy(){pointer?.Dispose();if(root)Destroy(root);if(mesh)Destroy(mesh);if(mat)Destroy(mat);}
        IEnumerator Check(){
            while(!p.Ready||p.gpu.Passes<170)yield return null;
            foreach(int id in Scenes){
                foreach(int src in id==RigsPlayer.ChurchFlow?new[]{0,1,2,3,4}:new[]{0,1}){
                    Toggle(true);sceneIndex=Index(id);link=src;stream=src>0;line=2;
                    Adjust(Scale==1?1:-1);
                    yield return new WaitForSecondsRealtime(.35f);
                    double began=Time.realtimeSinceStartupAsDouble;
                    Apply();Toggle(false);
                    float until=Time.unscaledTime+40;
                    while(!p.Failed&&(!p.Ready||p.gpu.Passes<30)&&Time.unscaledTime<until)yield return null;
                    if(!p.Ready||p.gpu.Passes<30){Debug.LogError("Haus CHECK failed "+id);yield break;}
                    var req=UnityEngine.Rendering.AsyncGPUReadback.Request(p.gpu.args);
                    while(!req.done)yield return null;
                    if(req.hasError){Debug.LogError("Haus CHECK read failed");yield break;}
                    uint count=req.GetData<uint>()[1];
                    if(count==0||count>200000){Debug.LogError("Haus CHECK invalid count "+count);yield break;}
                    var srcData=p.network.Source;
                    Debug.Log($"Haus CHECK test={p.Test} usb={p.Streaming} count={count} sim={p.Simulation} delay={srcData.WaitMs} ms={(Time.realtimeSinceStartupAsDouble-began)*1000:F0} bytes={p.NetworkBytes} frame={p.DisplayedFrame} scale={Scale}");
                }
            }
            Toggle(true);sceneIndex=0;link=0;stream=false;Resize(1);Apply();Toggle(false);
            Debug.Log("Haus CHECK done");
        }
    }
}
