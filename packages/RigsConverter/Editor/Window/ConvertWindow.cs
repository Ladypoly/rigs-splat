using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
namespace RigsV6.Convert
{
    // RIGS > Convert. Every dropped file joins a queue that is converted one by one into Assets/RIGS/Output.
    public sealed class ConvertWindow : EditorWindow
    {
        public const string OutputFolder="Assets/RIGS/Output";
        enum State{Waiting,Running,Done,Failed,Cancelled}
        [Serializable] sealed class Settings
        {
            public float scale=1;
            public bool sharpen,fullSpeed,compact=true;
            public Vector3 mintUp=new Vector3(.0901f,.5425f,.8352f),mintCenter=new Vector3(0,.18f,-.14f);
        }
        [Serializable] sealed class Item
        {
            public string source,output="",note="",detail="";
            public State state;
            public Settings settings;
            public bool Mint=>source.EndsWith(".mint",StringComparison.OrdinalIgnoreCase);
            public bool Open=>state==State.Waiting||state==State.Running;
        }
        [Serializable] sealed class Saved{public List<Item> items=new List<Item>();}

        public static Func<string,IConvertPreview> Preview;
        static string Project=>Path.GetDirectoryName(Application.dataPath);
        // Fills in the bundled and installed tools, for conversions started from a script.
        public static Options FindTools(Options o){Tools.Fill(o);return o;}
        static List<Item> queue=new List<Item>();
        static Converter job;
        static Item current;
        static int progressId;
        [SerializeField] Settings settings=new Settings();
        [SerializeField] bool options;
        IConvertPreview preview;
        string previewOf="",previewError;
        bool reveal;

        [MenuItem("RIGS/Convert...",priority=1)]
        public static void Open(){
            var w=GetWindow<ConvertWindow>("RIGS Convert");w.minSize=new Vector2(400,360);
        }
        static bool Running=>job!=null&&!job.Done;
        void OnEnable(){EditorApplication.update+=Step;}
        void OnDisable(){EditorApplication.update-=Step;ClosePreview();}
        void ClosePreview(){preview?.Dispose();preview=null;previewOf="";previewError=null;}

        // ---- Queue --------------------------------------------------------------------------------------

        // The list survives script reloads and play mode, but not a restart of the editor.
        [InitializeOnLoadMethod] static void Restore(){
            var saved=JsonUtility.FromJson<Saved>(SessionState.GetString("RIGS.Convert.Queue2","{}"));
            queue=saved?.items??new List<Item>();
            foreach(var i in queue)if(i.state==State.Running){i.state=State.Failed;i.note="Interrupted.";}
            EditorApplication.update+=Pump;
        }
        static void Save()=>SessionState.SetString("RIGS.Convert.Queue2",JsonUtility.ToJson(new Saved{items=queue}));

        static void Add(IEnumerable<string> paths,Settings settings){
            foreach(var given in paths){
                string path=Path.GetFullPath(given);
                if(Directory.Exists(path)){Add(Directory.GetFiles(path).Where(Supported).OrderBy(f=>f,StringComparer.OrdinalIgnoreCase),settings);continue;}
                if(queue.Any(i=>i.Open&&string.Equals(i.source,path,StringComparison.OrdinalIgnoreCase)))continue;
                var item=new Item{source=path,settings=JsonUtility.FromJson<Settings>(JsonUtility.ToJson(settings))};
                Check(item);queue.Add(item);
            }
            Save();
        }
        static bool Supported(string path)=>Converter.Accepts(path);
        static void Check(Item i){
            i.state=State.Waiting;i.note=i.detail="";
            try{
                if(!File.Exists(i.source))Fail(i,"File not found.");
                else if(!Supported(i.source))Fail(i,i.source.EndsWith(".psht",StringComparison.OrdinalIgnoreCase)?"Export the Postshot project to PLY or SPZ first.":"Not a splat file. Use PLY, SPLAT, SPZ, SOG, KSPLAT, MINT or a zip from SuperSplat.");
                else if(i.Mint){if(Tools.Get(Tools.Mintfmt)=="")Fail(i,Converter.NoMintfmt);else if(Tools.Get(Tools.MintPython)=="")Fail(i,Converter.NoMintPython);}
                else if(Converter.NeedsReader(i.source)&&Tools.Get(Tools.Node)=="")Fail(i,Converter.NoNode);
            }catch(Exception e){Fail(i,e.Message);}
        }
        static void Fail(Item i,string why){i.state=State.Failed;i.note=why;}

        // A second conversion of the same file gets a number, so nothing is ever replaced.
        static string FreeName(string source){
            string name=Path.GetFileNameWithoutExtension(source);
            // lod-meta.json and meta.json say nothing. Their folder has the name of the scan.
            if(source.EndsWith("meta.json",StringComparison.OrdinalIgnoreCase))name=Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(source)));
            if(name.EndsWith(".compressed",StringComparison.OrdinalIgnoreCase))name=name.Substring(0,name.Length-11);
            string path=Path.Combine(Project,OutputFolder,name+".rigs");
            for(int n=2;File.Exists(path);n++)path=Path.Combine(Project,OutputFolder,name+" "+n+".rigs");
            return path;
        }
        static void Pump(){
            if(job!=null){
                if(!job.Done){UnityEditor.Progress.Report(progressId,job.Progress,job.Stage);return;}
                Finish();
            }
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling)return;
            var next=queue.Find(i=>i.state==State.Waiting);
            if(next==null)return;
            var s=next.settings;
            next.state=State.Running;next.output=FreeName(next.source);current=next;Save();
            Begin(Converter.Start(FindTools(new Options{source=next.source,output=next.output,scale=s.scale,
                sharpen=s.sharpen&&!next.Mint,fullSpeed=s.fullSpeed,compact=s.compact,
                mintUp=new[]{s.mintUp.x,s.mintUp.y,s.mintUp.z},mintCenter=new[]{s.mintCenter.x,s.mintCenter.y,s.mintCenter.z}})));
        }
        // A script reload or play mode would end the worker, so both wait until the conversion is over.
        static void Begin(Converter started){
            job=started;
            EditorApplication.LockReloadAssemblies();
            progressId=UnityEditor.Progress.Start("RIGS convert",Path.GetFileName(started.options.source));
            UnityEditor.Progress.RegisterCancelCallback(progressId,()=>{job?.Cancel();return true;});
            EditorApplication.playModeStateChanged+=Block;EditorApplication.wantsToQuit+=Quit;
        }
        static void Finish(){
            var j=job;var i=current;job=null;current=null;
            EditorApplication.playModeStateChanged-=Block;EditorApplication.wantsToQuit-=Quit;
            EditorApplication.UnlockReloadAssemblies();
            UnityEditor.Progress.Finish(progressId,j.Error!=null?UnityEditor.Progress.Status.Failed:j.Task.IsFaulted?UnityEditor.Progress.Status.Canceled:UnityEditor.Progress.Status.Succeeded);
            i.detail=string.Join("\n",j.Log);
            if(j.Error!=null){Fail(i,j.Error);Debug.LogWarning($"RIGS could not convert {Path.GetFileName(i.source)}: {j.Error}");}
            else if(j.Task.IsCanceled||j.Task.IsFaulted)i.state=State.Cancelled;
            else{
                i.state=State.Done;i.note=$"{EditorUtility.FormatBytes(j.Result.bytes)}, {Math.Max(1,Math.Round(j.Seconds)):F0} s"+(string.IsNullOrEmpty(j.Result.note)?"":". "+j.Result.note);
                string asset=Asset(i);
                AssetDatabase.ImportAsset(asset);
                Debug.Log($"RIGS converted {asset} in {j.Seconds:F0} s",AssetDatabase.LoadMainAssetAtPath(asset));
            }
            Save();
        }
        static string Asset(Item i)=>OutputFolder+"/"+Path.GetFileName(i.output);
        static void Block(PlayModeStateChange state){
            if(state!=PlayModeStateChange.ExitingEditMode)return;
            EditorApplication.isPlaying=false;
            Debug.LogWarning("RIGS is still converting. Wait for it or cancel it before entering play mode.");
        }
        static bool Quit(){
            job.Cancel();
            try{job.Task.Wait(8000);}catch(AggregateException){}
            return true;
        }

        // ---- Window -------------------------------------------------------------------------------------

        // Colours, type and shapes follow https://altvr.app/branding, like the Quest menu and the browser converter.
        const string Look="Packages/com.sidequest.creator-sdk.rigs-converter/Editor/Window/ConvertWindow.uss";
        string seen;
        ScrollView page;
        Button drop;
        Label dropTitle,count;
        VisualElement rows,foot,panel,stage;
        Button waiting,finished;
        Image picture;
        Label drawn;
        VisualElement fill;Label progress;Button cancel;

        void CreateGUI(){
            var root=rootVisualElement;root.Clear();seen=null;
            root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(Look));root.AddToClassList("window");
            var head=Box(root,"head");
            var title=Box(head,"title");Text(title,"Convert to RIGS","h1");Text(title,".","h1","dot");
            Text(head,"Drop your splats here and find them in "+OutputFolder+".","lead");
            page=new ScrollView{horizontalScrollerVisibility=ScrollerVisibility.Hidden};page.AddToClassList("page");root.Add(page);

            drop=new Button(Browse);drop.AddToClassList("drop");drop.generateVisualContent+=Dashes;page.Add(drop);
            dropTitle=Text(drop,"","droptitle");
            Text(drop,"PLY, SPLAT, SPZ, SOG, KSPLAT, MINT or a zip from SuperSplat. Folders work too.","small");
            rows=Box(page,"rows");
            foot=Box(page,"foot");count=Text(foot,"","small","grow");
            waiting=Pill(foot,"Remove waiting",()=>{queue.RemoveAll(i=>i.state==State.Waiting);Save();},"quiet");
            finished=Pill(foot,"Clear finished",()=>{ClosePreview();queue.RemoveAll(i=>!i.Open);Save();},"quiet");
            stage=Box(page,"stage");
            var toggle=Pill(page,"Options",null,"quiet","options");toggle.clicked+=()=>{options=!options;Options(toggle);};
            panel=Box(page,"panel");Options(toggle);

            // The whole window takes a drop. The field lights up to show it.
            root.RegisterCallback<DragUpdatedEvent>(e=>{
                if(DragAndDrop.paths==null||DragAndDrop.paths.Length==0)return;
                DragAndDrop.visualMode=DragAndDropVisualMode.Copy;Hover(true);
            });
            root.RegisterCallback<DragPerformEvent>(e=>{
                Hover(false);
                if(DragAndDrop.paths==null||DragAndDrop.paths.Length==0)return;
                DragAndDrop.AcceptDrag();Add(DragAndDrop.paths,settings);
            });
            root.RegisterCallback<DragLeaveEvent>(e=>Hover(false));
            root.RegisterCallback<DragExitedEvent>(e=>Hover(false));
            Step();
        }
        void Hover(bool on){drop.EnableInClassList("over",on);drop.MarkDirtyRepaint();}
        void Browse(){
            string p=EditorUtility.OpenFilePanelWithFilters("Add a splat file","",new[]{"Splat files",string.Join(",",Converter.Extensions),"All files","*"});
            if(p!="")Add(new[]{p},settings);
        }
        void Step(){
            if(drop==null)return;
            string now=SessionState.GetString("RIGS.Convert.Queue2","");
            if(now!=seen){seen=now;Rows();}
            if(job!=null&&fill!=null){
                fill.style.width=Length.Percent(job.Progress*100);
                progress.text=job.Cancelled?"Cancelling":$"{job.Stage}, {job.Progress*100:F0}%";cancel.SetEnabled(!job.Cancelled);
            }
            if(preview!=null&&preview.Busy){
                try{preview.Step();picture?.MarkDirtyRepaint();if(drawn!=null)drawn.text=Drawn;}
                catch(Exception e){ClosePreview();previewError=e.Message;Stage();}
            }
        }

        static VisualElement Box(VisualElement parent,params string[] classes){
            var v=new VisualElement();foreach(var c in classes)v.AddToClassList(c);parent.Add(v);return v;
        }
        static Label Text(VisualElement parent,string text,params string[] classes){
            var v=new Label(text);foreach(var c in classes)v.AddToClassList(c);parent.Add(v);return v;
        }
        static Button Pill(VisualElement parent,string text,Action click,params string[] classes){
            var v=new Button(click){text=text.ToUpperInvariant()};v.AddToClassList("pill");foreach(var c in classes)v.AddToClassList(c);parent.Add(v);return v;
        }
        // Style sheets have no dashed borders.
        static void Dashes(MeshGenerationContext context){
            var e=context.visualElement;var p=context.painter2D;
            float w=e.layout.width,h=e.layout.height,radius=16,at=0;
            if(!(w>40&&h>40))return;
            p.lineWidth=2;p.strokeColor=e.ClassListContains("over")||e.ClassListContains("lit")?new Color32(0x28,0xC5,0xCA,255):new Color32(255,255,255,70);
            var r=new Rect(1,1,w-2,h-2);float arc=radius*Mathf.PI/2,wide=r.width-2*radius,high=r.height-2*radius,all=2*(wide+high)+4*arc;
            Vector2 Point(float d){
                for(int side=0;;side=(side+1)%4){
                    float line=side%2==0?wide:high;
                    Vector2 along=side==0?Vector2.right:side==1?Vector2.up:side==2?Vector2.left:Vector2.down,inward=new Vector2(-along.y,along.x);
                    Vector2 start=side==0?new Vector2(r.x+radius,r.y):side==1?new Vector2(r.xMax,r.y+radius):side==2?new Vector2(r.xMax-radius,r.yMax):new Vector2(r.x,r.yMax-radius);
                    if(d<=line)return start+along*d;
                    d-=line;
                    if(d<=arc){float a=d/radius;return start+along*(line+radius*Mathf.Sin(a))+inward*(radius*(1-Mathf.Cos(a)));}
                    d-=arc;
                }
            }
            int dashes=Mathf.RoundToInt(all/14);float step=all/dashes;
            for(int n=0;n<dashes;n++,at=n*step){
                p.BeginPath();p.MoveTo(Point(at));
                for(int k=1;k<=4;k++)p.LineTo(Point(Mathf.Min(at+step*.58f*k/4,all-.01f)));
                p.Stroke();
            }
        }

        void Rows(){
            rows.Clear();fill=null;
            drop.EnableInClassList("compact",queue.Count>0);drop.MarkDirtyRepaint();
            dropTitle.text=queue.Count==0?"Drop splats here, or click to choose":"Drop more to add them to the queue";
            foreach(var item in queue){
                var i=item;var row=Box(rows,"row");
                var info=Box(row,"info");
                var name=Text(info,Path.GetFileName(i.source),"name");name.tooltip=i.source;
                if(i.state==State.Running){
                    fill=Box(Box(info,"track"),"fill");progress=Text(info,"","small");
                    cancel=Pill(row,"Cancel",()=>job?.Cancel());cancel.tooltip="Stop this one and carry on with the next";
                    continue;
                }
                string status=i.state==State.Waiting?"Waiting":i.state==State.Cancelled?"Cancelled":i.state==State.Done?"Done, "+i.note:i.note;
                var note=Text(info,status.Split('\n')[0],"small",i.state==State.Failed?"bad":i.state==State.Done?"good":"plain");
                note.tooltip=status+(i.detail==""?"":"\n\n"+i.detail);
                if(i.state==State.Done){
                    if(Preview!=null&&!i.Mint&&File.Exists(i.output))Pill(row,previewOf==i.output?"Close":"Preview",()=>Toggle(i));
                    Pill(row,"Show",()=>{
                        var made=AssetDatabase.LoadMainAssetAtPath(Asset(i));
                        if(made){Selection.activeObject=made;EditorGUIUtility.PingObject(made);}else{Fail(i,"The archive was moved or deleted.");Save();}
                    },"main").tooltip="Select it in the Project window";
                }
                if(i.state==State.Failed||i.state==State.Cancelled)Pill(row,"Retry",()=>{Tools.Refresh();Check(i);Save();});
                var remove=Pill(row,"\u00d7",()=>{if(previewOf==i.output)ClosePreview();queue.Remove(i);Save();},"remove");
                remove.tooltip="Remove from the list. Files stay on disk.";
            }
            foot.style.display=queue.Count>0?DisplayStyle.Flex:DisplayStyle.None;
            int left=queue.Count(i=>i.Open);
            count.text=left>0?$"{left} to go":queue.All(i=>i.state==State.Done)?"All done":"";
            waiting.style.display=queue.Any(i=>i.state==State.Waiting)?DisplayStyle.Flex:DisplayStyle.None;
            finished.style.display=queue.Any(i=>!i.Open)?DisplayStyle.Flex:DisplayStyle.None;
            Stage();
        }

        // ---- Preview ------------------------------------------------------------------------------------

        void Toggle(Item i){
            bool close=previewOf==i.output;ClosePreview();
            if(!close)try{preview=Preview(i.output);previewOf=i.output;reveal=true;}catch(Exception e){previewError=e.Message;}
            Rows();
        }
        string Drawn=>$"{Converter.Count(preview.Selected)} splats drawn. Drag to turn, right drag to move, wheel to zoom.";
        void Stage(){
            stage.Clear();picture=null;drawn=null;
            if(previewError!=null)Text(stage,"No preview: "+previewError,"small","bad");
            if(preview==null)return;
            picture=new Image{image=preview.Image,scaleMode=ScaleMode.ScaleAndCrop};picture.AddToClassList("picture");stage.Add(picture);
            picture.RegisterCallback<GeometryChangedEvent>(e=>{
                if(preview==null)return;
                float height=e.newRect.width*preview.Image.height/preview.Image.width;
                if(Mathf.Abs(height-e.newRect.height)>1)picture.style.height=height;
                else if(reveal){reveal=false;page.ScrollTo(stage);}
            });
            picture.RegisterCallback<PointerDownEvent>(e=>{((VisualElement)e.currentTarget).CapturePointer(e.pointerId);e.StopPropagation();});
            picture.RegisterCallback<PointerUpEvent>(e=>((VisualElement)e.currentTarget).ReleasePointer(e.pointerId));
            picture.RegisterCallback<PointerMoveEvent>(e=>{
                if(preview==null||!((VisualElement)e.currentTarget).HasPointerCapture(e.pointerId))return;
                if((e.pressedButtons&1)!=0)preview.Turn(e.deltaPosition);else preview.Pan(e.deltaPosition);
            });
            picture.RegisterCallback<WheelEvent>(e=>{preview?.Zoom(e.delta.y);e.StopPropagation();});
            var bar=Box(stage,"foot");drawn=Text(bar,Drawn,"small","grow");
            Pill(bar,"Outside",()=>preview?.Outside());Pill(bar,"Inside",()=>preview?.Inside());
        }

        // ---- Options ------------------------------------------------------------------------------------

        void Options(Button toggle){
            toggle.text=options?"HIDE OPTIONS":"OPTIONS";
            panel.Clear();panel.style.display=options?DisplayStyle.Flex:DisplayStyle.None;
            if(!options)return;
            Text(panel,"For files you add next","h2");
            var scale=new FloatField("Metres per unit"){value=settings.scale,isDelayed=true,tooltip="Multiplies the scan size. Fine detail loads within about 2 m of the viewer, so scans in other units need this."};
            scale.RegisterValueChangedCallback(e=>{settings.scale=e.newValue>0?e.newValue:1;scale.SetValueWithoutNotify(settings.scale);});panel.Add(scale);
            var full=new Toggle("Use full speed"){value=settings.fullSpeed,tooltip="Uses nearly all processor threads and the whole graphics card."};
            full.RegisterValueChangedCallback(e=>settings.fullSpeed=e.newValue);panel.Add(full);
            Text(panel,"Off keeps your PC usable while we convert. It takes a bit longer.","small","hint");
            var compact=new Toggle("Smaller file"){value=settings.compact,tooltip="Stores splats with fewer bits and harmonics in a shared palette. A third smaller without harmonics, up to five times smaller with them."};
            compact.RegisterValueChangedCallback(e=>settings.compact=e.newValue);panel.Add(compact);
            Text(panel,"Needs RIGS Player 0.1.16 or later (0.1.15 for scans without harmonics). Turn off for older players. Sharpened scans are not made smaller yet.","small","hint");
            bool can=Tools.Get(Tools.SharpenPython)!="";
            var sharpen=new Toggle("Sharpen on the GPU"){value=settings.sharpen&&can,tooltip="Fits the reduced levels to renders of the full scan."};
            sharpen.RegisterValueChangedCallback(e=>settings.sharpen=e.newValue);sharpen.SetEnabled(can);panel.Add(sharpen);
            settings.sharpen&=can;
            Text(panel,can?"Takes about 10 to 20 minutes per scan. The rasterizer it uses is for non-commercial research only.":"No Python with PyTorch, Numba and diff_gaussian_rasterization found.","small","hint");
            var up=new Vector3Field("MINT floor normal"){value=settings.mintUp,tooltip="Up direction of the clip in its own axes. The default fits the MMA clip."};
            up.RegisterValueChangedCallback(e=>settings.mintUp=e.newValue);panel.Add(up);
            var center=new Vector3Field("MINT centre"){value=settings.mintCenter,tooltip="Point placed in front of the viewer. The default fits the MMA clip."};
            center.RegisterValueChangedCallback(e=>settings.mintCenter=e.newValue);panel.Add(center);
            Text(panel,"Tools","h2");
            Text(panel,"We look for these ourselves. Clear a field to search again.","small");
            void Tool(string label,string tool,string tip){
                string path=Tools.Get(tool);
                var field=new TextField(label){isDelayed=true,tooltip=tip+"\n"+path,value=path==""?"Not found":!Tools.Chosen(tool)&&Tools.Bundled(path)?"Bundled":path};
                field.EnableInClassList("missing",path=="");
                field.RegisterValueChangedCallback(e=>{Tools.Choose(tool,e.newValue);Options(toggle);});panel.Add(field);
            }
            Tool("Node.js",Tools.Node,"Reads SPZ, SOG, KSPLAT and compressed PLY.");
            Tool("Python for MINT",Tools.MintPython,"Python 3.10 or newer with NumPy.");
            Tool("mintfmt folder",Tools.Mintfmt,"The folder that contains the mintfmt package.");
            Tool("Python for sharpening",Tools.SharpenPython,"Python with PyTorch, Numba and diff_gaussian_rasterization.");
        }
    }
}
