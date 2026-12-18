using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace RigsV6.Convert
{
    // RIGS > Convert. Every dropped file joins a queue that is converted one by one into Assets/RIGS/Output.
    public sealed class ConvertWindow : EditorWindow
    {
        public const string OutputFolder="Assets/RIGS/Output";
        enum State{Waiting,NeedsReader,Running,Done,Failed,Cancelled}
        [Serializable] sealed class Settings
        {
            public float scale=1;
            public bool sharpen;
            public Vector3 mintUp=new Vector3(.0901f,.5425f,.8352f),mintCenter=new Vector3(0,.18f,-.14f);
        }
        [Serializable] sealed class Item
        {
            public string source,output="",note="",detail="";
            public State state;
            public Settings settings;
            public bool Mint=>source.EndsWith(".mint",StringComparison.OrdinalIgnoreCase);
            public bool Open=>state==State.Waiting||state==State.NeedsReader||state==State.Running;
        }
        [Serializable] sealed class Saved{public List<Item> items=new List<Item>();}

        public static Func<string,IConvertPreview> Preview;
        static string Project=>Path.GetFullPath(Path.Combine(Application.dataPath,".."));
        // The RIGS repository when this project sits inside it. Other projects can name its folder under Tools.
        static string Home{get{string up=Path.GetDirectoryName(Project);return Converter.IsRepository(up)?up:"";}}
        static string Repository=>Setting("Repository",()=>Home);
        static string ReaderFolder=>Path.Combine(Project,"Library","RigsReader");
        static string Reader=>Converter.FindReader(ReaderFolder,Repository==""?"":Path.Combine(Repository,"gs_import"));
        static List<Item> queue=new List<Item>();
        static Converter job;
        static Item current;
        static int progressId;
        static string setupError;
        [SerializeField] Settings settings=new Settings();
        bool options;
        Vector2 scroll;
        IConvertPreview preview;
        string previewOf="",previewError;

        [MenuItem("RIGS/Convert...",priority=1)]
        public static void Open(){
            var w=GetWindow<ConvertWindow>("RIGS Convert");w.minSize=new Vector2(360,300);
        }
        static bool Running=>job!=null&&!job.Done;
        void OnEnable(){EditorApplication.update+=Step;}
        void OnDisable(){EditorApplication.update-=Step;ClosePreview();}
        void ClosePreview(){preview?.Dispose();preview=null;previewOf="";previewError=null;}

        // ---- Queue --------------------------------------------------------------------------------------

        // The list survives script reloads and play mode, but not a restart of the editor.
        [InitializeOnLoadMethod] static void Restore(){
            var saved=JsonUtility.FromJson<Saved>(SessionState.GetString("RIGS.Convert.Queue","{}"));
            queue=saved?.items??new List<Item>();
            foreach(var i in queue)if(i.state==State.Running){i.state=State.Failed;i.note="Interrupted.";}
            EditorApplication.update+=Pump;
        }
        static void Save()=>SessionState.SetString("RIGS.Convert.Queue",JsonUtility.ToJson(new Saved{items=queue}));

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
        static bool Supported(string path)=>Array.IndexOf(Converter.Extensions,Path.GetExtension(path).TrimStart('.').ToLowerInvariant())>=0;
        static void Check(Item i){
            i.state=State.Waiting;i.note=i.detail="";
            try{
                if(!File.Exists(i.source))Fail(i,"File not found.");
                else if(!Supported(i.source))Fail(i,i.source.EndsWith(".psht",StringComparison.OrdinalIgnoreCase)?"Export the Postshot project to PLY or SPZ first.":"Not a splat file. Use PLY, SPLAT, SPZ, SOG, KSPLAT or MINT.");
                else if(i.Mint){if(!Converter.IsRepository(Repository))Fail(i,"MINT needs the RIGS repository. Choose its folder under Options.");}
                else if(Reader==""&&Converter.NeedsReader(i.source))i.state=State.NeedsReader;
            }catch(Exception e){Fail(i,e.Message);}
        }
        static void Fail(Item i,string why){i.state=State.Failed;i.note=why;}

        // A second conversion of the same file gets a number, so nothing is ever replaced.
        static string FreeName(string source){
            string name=Path.GetFileNameWithoutExtension(source);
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
            Begin(Converter.Start(new Options{source=next.source,output=next.output,root=Repository,reader=Reader,scale=s.scale,
                sharpen=s.sharpen&&!next.Mint,sharpenPython=SharpenPython,mintPython=MintPython,
                mintUp=new[]{s.mintUp.x,s.mintUp.y,s.mintUp.z},mintCenter=new[]{s.mintCenter.x,s.mintCenter.y,s.mintCenter.z}}));
        }
        // A script reload or play mode would end the worker, so both wait until the conversion is over.
        static void Begin(Converter started){
            job=started;
            EditorApplication.LockReloadAssemblies();
            progressId=UnityEditor.Progress.Start(started.Setup?"RIGS reader":"RIGS convert",Path.GetFileName(started.options.source));
            UnityEditor.Progress.RegisterCancelCallback(progressId,()=>{job?.Cancel();return true;});
            EditorApplication.playModeStateChanged+=Block;EditorApplication.wantsToQuit+=Quit;
        }
        static void Finish(){
            var j=job;var i=current;job=null;current=null;
            EditorApplication.playModeStateChanged-=Block;EditorApplication.wantsToQuit-=Quit;
            EditorApplication.UnlockReloadAssemblies();
            UnityEditor.Progress.Finish(progressId,j.Error!=null?UnityEditor.Progress.Status.Failed:j.Task.IsFaulted?UnityEditor.Progress.Status.Canceled:UnityEditor.Progress.Status.Succeeded);
            if(j.Setup){
                setupError=j.Error;
                foreach(var w in queue)if(w.state==State.NeedsReader)Check(w);
                Save();return;
            }
            i.detail=string.Join("\n",j.Log);
            if(j.Error!=null){Fail(i,j.Error);Debug.LogWarning($"RIGS could not convert {Path.GetFileName(i.source)}: {j.Error}");}
            else if(j.Task.IsCanceled||j.Task.IsFaulted)i.state=State.Cancelled;
            else{
                i.state=State.Done;i.note=$"{EditorUtility.FormatBytes(j.Result.bytes)}, {Math.Max(1,Math.Round(j.Seconds)):F0} s";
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

        // ---- Tools --------------------------------------------------------------------------------------

        static string Setting(string key,Func<string> find){
            string v=EditorPrefs.GetString("RIGS.Convert."+key,"");
            return v!=""?v:find();
        }
        static string MintPython=>Setting("MintPython",()=>{
            string own=Path.Combine(Repository,".venv","Scripts","python.exe");return File.Exists(own)?own:"python";
        });
        static string foundPython;
        static string SharpenPython=>Setting("SharpenPython",()=>{
            if(foundPython!=null)return foundPython;
            string user=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach(var conda in new[]{"miniconda3","anaconda3","miniforge3"}){
                string envs=Path.Combine(user,conda,"envs");
                if(!Directory.Exists(envs))continue;
                foreach(var env in Directory.GetDirectories(envs))
                    if(Directory.Exists(Path.Combine(env,"Lib","site-packages","diff_gaussian_rasterization"))&&File.Exists(Path.Combine(env,"python.exe")))
                        return foundPython=Path.Combine(env,"python.exe");
            }
            return foundPython="";
        });

        // ---- Window -------------------------------------------------------------------------------------

        string seen="";
        void Step(){
            string now=SessionState.GetString("RIGS.Convert.Queue","");
            if(Running||now!=seen){seen=now;Repaint();}
            if(preview!=null&&preview.Busy){
                try{preview.Step();}catch(Exception e){ClosePreview();previewError=e.Message;}
                Repaint();
            }
        }
        void OnGUI(){
            DropField();
            if(queue.Count>0)List();
            ReaderBox();
            OptionsBox();
            if(previewError!=null)EditorGUILayout.HelpBox("No preview: "+previewError,MessageType.Warning);
            if(preview!=null)View();else GUILayout.FlexibleSpace();
        }
        void DropField(){
            var e=Event.current;
            // The whole window takes a drop. The field lights up to show it.
            bool over=DragAndDrop.paths!=null&&DragAndDrop.paths.Length>0&&(e.type==EventType.DragUpdated||e.type==EventType.DragPerform||hover);
            var area=GUILayoutUtility.GetRect(100,4000,queue.Count==0?150:76,queue.Count==0?150:76);
            area=new Rect(area.x+8,area.y+8,area.width-16,area.height-12);
            bool mouse=area.Contains(e.mousePosition);
            if(e.type==EventType.Repaint){
                var line=over?new Color(.3f,.6f,1):EditorGUIUtility.isProSkin?new Color(1,1,1,.28f):new Color(0,0,0,.35f);
                EditorGUI.DrawRect(area,over?new Color(.3f,.6f,1,.16f):EditorGUIUtility.isProSkin?new Color(1,1,1,.04f):new Color(0,0,0,.04f));
                for(float x=0;x<area.width;x+=12){float w=Mathf.Min(7,area.width-x);EditorGUI.DrawRect(new Rect(area.x+x,area.y,w,1),line);EditorGUI.DrawRect(new Rect(area.x+x,area.yMax-1,w,1),line);}
                for(float y=0;y<area.height;y+=12){float h=Mathf.Min(7,area.height-y);EditorGUI.DrawRect(new Rect(area.x,area.y+y,1,h),line);EditorGUI.DrawRect(new Rect(area.xMax-1,area.y+y,1,h),line);}
                var big=new GUIStyle(EditorStyles.boldLabel){alignment=TextAnchor.LowerCenter,fontSize=14};
                var small=new GUIStyle(EditorStyles.miniLabel){alignment=TextAnchor.UpperCenter};
                float mid=area.center.y;
                GUI.Label(new Rect(area.x,mid-26,area.width,26),queue.Count==0?"Drop splat files here":"Drop more files to add them to the queue",big);
                GUI.Label(new Rect(area.x,mid+2,area.width,18),"or click to choose a file   (PLY, SPLAT, SPZ, SOG, KSPLAT, MINT)",small);
            }
            EditorGUIUtility.AddCursorRect(area,MouseCursor.Link);
            switch(e.type){
                case EventType.DragUpdated:case EventType.DragPerform:
                    if(DragAndDrop.paths==null||DragAndDrop.paths.Length==0)break;
                    DragAndDrop.visualMode=DragAndDropVisualMode.Copy;hover=true;
                    if(e.type==EventType.DragPerform){DragAndDrop.AcceptDrag();hover=false;Add(DragAndDrop.paths,settings);}
                    e.Use();Repaint();break;
                case EventType.DragExited:hover=false;Repaint();break;
                case EventType.MouseDown when mouse&&e.button==0:
                    e.Use();
                    string p=EditorUtility.OpenFilePanelWithFilters("Add a splat file","",new[]{"Splat files",string.Join(",",Converter.Extensions),"All files","*"});
                    if(p!="")Add(new[]{p},settings);
                    GUIUtility.ExitGUI();break;
            }
        }
        bool hover;
        void List(){
            Item remove=null;
            scroll=EditorGUILayout.BeginScrollView(scroll,GUILayout.Height(Mathf.Min(queue.Count*24+6,preview!=null?126:Mathf.Max(126,position.height-240))));
            foreach(var i in queue){
                var row=EditorGUILayout.GetControlRect(false,22);
                row.xMin+=6;row.xMax-=6;
                float right=row.xMax;
                bool Button(string text,string tip,float width){
                    right-=width;bool hit=GUI.Button(new Rect(right,row.y+1,width-3,20),new GUIContent(text,tip));return hit;
                }
                if(i.state==State.Running){
                    using(new EditorGUI.DisabledScope(job!=null&&job.Cancelled))if(Button("Cancel","Stop this file and continue with the next",58))job?.Cancel();
                }else{
                    if(Button("\u00d7","Remove from the list. Files stay on disk.",24))remove=i;
                    if(i.state==State.Done){
                        if(Button("Show","Select it in the Project window",48)){
                            var made=AssetDatabase.LoadMainAssetAtPath(Asset(i));
                            if(made){Selection.activeObject=made;EditorGUIUtility.PingObject(made);}else Fail(i,"The archive was moved or deleted.");
                        }
                        if(Preview!=null&&!i.Mint&&File.Exists(i.output))
                            if(Button(previewOf==i.output?"Close":"Preview","Look at the result",62)){
                                bool close=previewOf==i.output;ClosePreview();
                                if(!close)try{preview=Preview(i.output);previewOf=i.output;}catch(Exception e){previewError=e.Message;}
                            }
                    }
                    if(i.state==State.Failed||i.state==State.Cancelled)if(Button("Retry","Put it back in the queue",50)){Check(i);Save();}
                }
                string status=i.state==State.Waiting?"Waiting":i.state==State.NeedsReader?"Needs the reader":i.state==State.Cancelled?"Cancelled":i.state==State.Done?"Done, "+i.note:i.note;
                var name=new Rect(row.x,row.y,row.width*.36f,22);var info=new Rect(name.xMax+6,row.y,right-name.xMax-10,22);
                GUI.Label(name,new GUIContent(Path.GetFileName(i.source),i.source),Middle(Color.clear));
                if(i.state==State.Running&&job!=null)EditorGUI.ProgressBar(new Rect(info.x,info.y+2,info.width,18),job.Progress,job.Cancelled?"Cancelling":$"{job.Stage} {job.Progress*100:F0}%");
                else GUI.Label(info,new GUIContent(status.Split('\n')[0],status+(i.detail==""?"":"\n\n"+i.detail)),
                    Middle(i.state==State.Failed?new Color(.95f,.4f,.35f):i.state==State.Done?new Color(.35f,.75f,.4f):Color.clear));
            }
            EditorGUILayout.EndScrollView();
            if(remove!=null){if(previewOf==remove.output)ClosePreview();queue.Remove(remove);Save();}
            using(new EditorGUILayout.HorizontalScope()){
                int left=queue.Count(i=>i.state==State.Waiting||i.state==State.Running);
                GUILayout.Space(8);
                GUILayout.Label(left>0?$"{left} to go. Saved to {OutputFolder}":$"Saved to {OutputFolder}",EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                using(new EditorGUI.DisabledScope(!queue.Any(i=>i.state==State.Waiting)))
                    if(GUILayout.Button("Remove waiting",EditorStyles.miniButton)){queue.RemoveAll(i=>i.state==State.Waiting);Save();}
                using(new EditorGUI.DisabledScope(queue.All(i=>i.Open)))
                    if(GUILayout.Button("Clear finished",EditorStyles.miniButton)){ClosePreview();queue.RemoveAll(i=>!i.Open);Save();}
                GUILayout.Space(6);
            }
        }
        static GUIStyle Middle(Color c){
            var s=new GUIStyle(EditorStyles.label){alignment=TextAnchor.MiddleLeft,clipping=TextClipping.Clip};
            if(c!=Color.clear)s.normal.textColor=s.hover.textColor=c;
            return s;
        }
        void ReaderBox(){
            if(job!=null&&job.Setup){
                EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(false,20),job.Progress,$"{job.Stage}   {job.Seconds:F0} s");
                if(GUILayout.Button("Cancel"))job.Cancel();
                return;
            }
            if(!queue.Any(i=>i.state==State.NeedsReader))return;
            EditorGUILayout.HelpBox("SPZ, SOG, KSPLAT and compressed PLY need the SplatTransform reader. Installing it once downloads about 250 MB from npm into this project's Library folder and needs Node.js 22 or newer.",MessageType.Info);
            if(setupError!=null)EditorGUILayout.HelpBox(setupError,MessageType.Error);
            using(new EditorGUI.DisabledScope(Running))if(GUILayout.Button("Install reader"))InstallReader();
        }
        static void InstallReader()=>Begin(Converter.InstallReader(UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ConvertWindow).Assembly).resolvedPath,ReaderFolder));
        void OptionsBox(){
            EditorGUILayout.Space(2);
            options=EditorGUILayout.Foldout(options,"Options for files you add next",true);
            if(!options)return;
            using(new EditorGUI.IndentLevelScope()){
                settings.scale=Mathf.Max(1e-4f,EditorGUILayout.FloatField(new GUIContent("Metres per unit","Multiplies the scan size. Fine detail loads within about 2 m of the viewer, so scans in other units need this."),settings.scale));
                bool can=Converter.IsRepository(Repository)&&SharpenPython!="";
                using(new EditorGUI.DisabledScope(!can))
                    settings.sharpen=EditorGUILayout.ToggleLeft(new GUIContent("Sharpen on the GPU (about 10 minutes per scan)","Fits the reduced levels to renders of the full scan."),settings.sharpen&&can);
                if(settings.sharpen)EditorGUILayout.HelpBox("Sharpening uses Inria's rasterizer, which is licensed for non-commercial research only.",MessageType.Warning);
                else if(!can)EditorGUILayout.LabelField(" ","Needs the RIGS repository and its GPU Python.",EditorStyles.miniLabel);
                settings.mintUp=EditorGUILayout.Vector3Field(new GUIContent("MINT floor normal","Up direction of the clip in its own axes. The default fits the MMA clip."),settings.mintUp);
                settings.mintCenter=EditorGUILayout.Vector3Field(new GUIContent("MINT center","Point placed in front of the viewer. The default fits the MMA clip."),settings.mintCenter);
                Tool("RIGS repository","Repository",Repository);
                Tool("Python for MINT","MintPython",MintPython);
                Tool("Python for sharpening","SharpenPython",SharpenPython);
            }
        }
        static void Tool(string label,string key,string value){
            EditorGUI.BeginChangeCheck();
            string v=EditorGUILayout.DelayedTextField(label,value);
            if(EditorGUI.EndChangeCheck())EditorPrefs.SetString("RIGS.Convert."+key,v.Trim('"',' '));
        }
        void View(){
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("Outside view"))preview.Outside();
                if(GUILayout.Button("Inside view"))preview.Inside();
            }
            var area=GUILayoutUtility.GetRect(100,4000,100,4000);
            float w=Mathf.Min(area.width,area.height*preview.Image.width/preview.Image.height);
            var rect=new Rect(area.x+(area.width-w)*.5f,area.y,w,w*preview.Image.height/preview.Image.width);
            GUI.DrawTexture(rect,preview.Image,ScaleMode.StretchToFill,false);
            GUI.Label(new Rect(rect.x+6,rect.yMax-20,rect.width,18),$"{Converter.Count(preview.Selected)} splats drawn   Drag: turn   Right drag: move   Wheel: zoom",EditorStyles.whiteMiniLabel);
            var e=Event.current;int id=GUIUtility.GetControlID(FocusType.Passive);
            switch(e.GetTypeForControl(id)){
                case EventType.MouseDown:if(rect.Contains(e.mousePosition)){GUIUtility.hotControl=id;e.Use();}break;
                case EventType.MouseUp:if(GUIUtility.hotControl==id){GUIUtility.hotControl=0;e.Use();}break;
                case EventType.MouseDrag:if(GUIUtility.hotControl==id){if(e.button==0)preview.Turn(e.delta);else preview.Pan(e.delta);e.Use();}break;
                case EventType.ScrollWheel:if(rect.Contains(e.mousePosition)){preview.Zoom(e.delta.y);e.Use();}break;
            }
        }
    }
}
