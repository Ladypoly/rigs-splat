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
        static readonly string[] Tests={"Haus Adaptive","Haus Walk","Haus Previous","Tree creature","Haus Motion","Lioness","Church ruin","Haus HD","Haus HD near","Haus 750","Haus Fine","Church Fine","Church 750","Haus Indexed","Church Indexed","Church Near","MMA (MINT)","Church Smooth"};
        static readonly string[] Links={"Local","PC direct","Wi-Fi   50 Mbps","4G   12 Mbps","Weak   4 Mbps"};
        static readonly string[] Delays={"","","20 ms  +/- 6 ms","60 ms  +/- 20 ms","120 ms  +/- 45 ms"};
        int link;
        static readonly float[] Scales={.1f,.25f,.5f,.75f,1f,1.25f,1.5f,2f,3f,5f,10f};
        static readonly Color Ink=new Color32(9,27,34,255),Mint=new Color32(115,235,194,255),
            White=new Color32(238,250,251,255),Muted=new Color32(166,201,211,255);
        PerchViewer viewer;
        RigsPlayer p;
        Font font;
        GameObject root;
        Mesh mesh;
        Material mat;
        HausPointer pointer;
        int hover=-1;
        readonly List<Vector3> verts=new List<Vector3>(1024);
        readonly List<Vector2> uv=new List<Vector2>(1024);
        readonly List<Color32> colors=new List<Color32>(1024);
        readonly List<int> indices=new List<int>(1536);
        static readonly string[] Fields={"Test","Source","Scale"};
        bool pressed,confirm,cancel,axisHeld,stream;
        int choice,line;
        float committed=1;
        float next;
        public bool Blocked{get;private set;}
        public float Scale{get;private set;}=1;
        internal void GrabScale(float value){Scale=committed=value;}
        public void Init(PerchViewer owner){
            viewer=owner;p=owner.player;
            if(HausCompare.Mode()=="menucheck")StartCoroutine(Check());
        }
        void Build(){
            font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            root=new GameObject("RIGS settings",typeof(MeshFilter),typeof(MeshRenderer));
            root.SetActive(false);
            root.transform.localScale=Vector3.one*.00125f;
            mesh=new Mesh{name="RIGS panel"};mesh.MarkDynamic();
            root.GetComponent<MeshFilter>().sharedMesh=mesh;
            mat=new Material(Resources.Load<Shader>("HausPanel"));
            var renderer=root.GetComponent<MeshRenderer>();
            renderer.sharedMaterial=mat;renderer.sortingOrder=250;
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            pointer=new HausPointer(viewer,root.transform,mat);
        }
        void Quad(float x,float y,float right,float top,Color32 ink,CharacterInfo glyph=default){
            int n=verts.Count;
            verts.Add(new Vector3(x,y));verts.Add(new Vector3(x,top));
            verts.Add(new Vector3(right,top));verts.Add(new Vector3(right,y));
            if(glyph.advance==0)for(int i=0;i<4;i++)uv.Add(Vector2.left);
            else{uv.Add(glyph.uvBottomLeft);uv.Add(glyph.uvTopLeft);uv.Add(glyph.uvTopRight);uv.Add(glyph.uvBottomRight);}
            for(int i=0;i<4;i++)colors.Add(ink);
            indices.Add(n);indices.Add(n+1);indices.Add(n+2);indices.Add(n);indices.Add(n+2);indices.Add(n+3);
        }
        void Write(string text,float x,float y,float size,Color32 color,bool alignRight=false){
            float scale=size/48f;
            if(alignRight)foreach(char c in text)if(font.GetCharacterInfo(c,out var g,48))x-=g.advance*scale;
            y-=size*.34f;
            foreach(char c in text){
                if(!font.GetCharacterInfo(c,out var glyph,48))continue;
                if(c!=' ')Quad(x+scale*glyph.minX,y+scale*glyph.minY,x+scale*glyph.maxX,y+scale*glyph.maxY,color,glyph);
                x+=scale*glyph.advance;
            }
        }
        void Toggle(bool open){
            p.MenuOpen=open;
            if(!open){if(root)root.SetActive(false);return;}
            if(!root)Build();
            pointer.Reset();hover=-1;
            choice=p.Test;stream=p.Streaming;link=stream?p.Simulation+1:0;line=0;axisHeld=true;
            root.transform.SetPositionAndRotation(transform.position+transform.forward*1.03f,transform.rotation);
            root.SetActive(true);Paint();
            Debug.Log("Haus menu open");
        }
        void Paint(){
            font.RequestCharactersInTexture("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 <>.,:!?+-/()",48);
            mat.mainTexture=font.material.mainTexture;
            verts.Clear();indices.Clear();uv.Clear();colors.Clear();
            Quad(-416,-284,416,284,Ink);Quad(-416,276,416,284,Mint);
            Write("RIGS   /   Splat viewer",-366,220,43,White);
            Write("Pinch / trigger",366,220,29,Mint,true);
            for(int i=0;i<3;i++){
                float h=126-i*90;
                Quad(-382,h-40,382,h+40,i==line?Mint:new Color32(23,51,61,255));
                var color=i==line?Ink:White;
                Write(Fields[i],-354,h,32,color);
                string value=i==0?Tests[choice]:i==1?Links[link]:Scale.ToString("0.##")+"x";
                Quad(-174,h-40,-86,h+40,hover==i*2?HausPointer.Amber:new Color32(38,78,87,255));
                Quad(294,h-40,382,h+40,hover==i*2+1?HausPointer.Amber:new Color32(38,78,87,255));
                Write("<",-142,h,43,hover==i*2?Ink:White);
                Write(">",326,h,43,hover==i*2+1?Ink:White);
                Write(value,-55,h,32,color);
            }
            string description=p.Failed?"Load failed. Check source and apply to retry.":link>1?"PC simulation   /   "+Delays[link]:!p.Ready?"Loading splats...":
                (p.Streaming?"Streaming":"On headset")+"    /    "+Tests[p.Test]+"    /    "+p.visibleBudget/1000+"k";
            if(!stream&&!File.Exists(Path.Combine(Application.persistentDataPath,RigsPlayer.Files[choice])))description="Missing local file. Select PC direct.";
            Write(description,-364,-139,27,Muted);
            Quad(-382,-258,-10,-178,hover==6?HausPointer.Amber:new Color32(38,78,87,255));
            Quad(10,-258,382,-178,hover==7?HausPointer.Amber:Mint);
            Write("Cancel   (B)",-281,-218,33,hover==6?Ink:White);
            Write("Apply   (A)",118,-218,33,Ink);
            mesh.Clear();mesh.SetVertices(verts);mesh.SetColors(colors);mesh.SetUVs(0,uv);
            mesh.SetTriangles(indices,0,true);
        }
        void Adjust(int direction){
            if(line==0)choice=(choice+direction+Tests.Length)%Tests.Length;
            if(line==1){link=(link+direction+Links.Length)%Links.Length;stream=link>0;}
            if(line==2){
                for(int n=0;n<Scales.Length;n++){
                    float candidate=Scales[direction>0?n:Scales.Length-1-n];
                    if((candidate-Scale)*direction>.0001f){Resize(candidate);break;}
                }
            }
            Paint();
        }
        void Resize(float value){
            float old=Scale;Scale=value;viewer.ScaleBy(Scale/old);
        }
        void Apply(){
            if(!stream&&!File.Exists(Path.Combine(Application.persistentDataPath,RigsPlayer.Files[choice]))){
                Paint();return;
            }
            committed=Scale;
            int profile=Mathf.Max(0,link-1);
            bool reload=profile!=p.Simulation||choice!=p.Test||stream!=p.Streaming||p.Failed||!p.Ready;
            if(reload){
                viewer.Recenter();
                p.Choose(choice,stream,profile);
            }
            Debug.Log($"Haus menu apply test={choice} stream={stream} sim={profile} scale={Scale}");
            Toggle(false);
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
                if((menu&&!pressed)||(b&&!cancel)||(click&&hit==6)){Resize(committed);Toggle(false);}
                else if((a&&!confirm)||(click&&hit==7))Apply();
                else if(click&&hit>=0&&hit<6){line=hit/2;Adjust((hit&1)==0?-1:1);}
                else if(stick.sqrMagnitude<.09f)axisHeld=false;
                else if(stick.sqrMagnitude>.4f&&!axisHeld){
                    axisHeld=true;
                    if(Mathf.Abs(stick.y)>Mathf.Abs(stick.x)){line=(line+(stick.y>0?2:1))%3;Paint();}
                    else Adjust(stick.x>0?1:-1);
                }
            }else if(menu&&!pressed||p.Failed&&!Blocked&&Time.unscaledTime>=next){
                Toggle(true);next=Time.unscaledTime+5;
            }
            if(p.MenuOpen&&Time.unscaledTime>next){Paint();next=Time.unscaledTime+.6f;}
            Blocked=p.MenuOpen||Blocked&&(a||b||menu||stick.sqrMagnitude>.09f);
            pressed=menu;confirm=a;cancel=b;
        }
        void OnDestroy(){pointer?.Dispose();if(root)Destroy(root);if(mesh)Destroy(mesh);if(mat)Destroy(mat);}
        IEnumerator Check(){
            while(!p.Ready||p.gpu.Passes<170)yield return null;
            foreach(int id in new[]{1,2,3,5,6,4,0}){
                foreach(int src in id==0?new[]{0,1,2,3,4}:new[]{0,1}){
                    Toggle(true);choice=id;link=src;stream=src>0;line=2;
                    Adjust(Scale==1?1:-1);
                    yield return new WaitForSecondsRealtime(.35f);
                    double began=Time.realtimeSinceStartupAsDouble;
                    Apply();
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
            Toggle(true);choice=0;link=0;stream=false;Resize(1);Apply();
            Debug.Log("Haus CHECK done");
        }
    }
}
