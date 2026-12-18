using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
namespace RigsV6.Convert
{
    // RIGS > Convert. Turns a splat file into a .rigs archive on a worker thread.
    public sealed class ConvertWindow : EditorWindow
    {
        static Converter job;
        static int progressId;
        static readonly List<string> log=new List<string>();
        public static Func<string,IConvertPreview> Preview;
        static string Project=>Path.GetFullPath(Path.Combine(Application.dataPath,".."));
        // The RIGS repository when this project sits inside it. Other projects can name its folder under Tools.
        static string Home{get{string up=Path.GetDirectoryName(Project);return Converter.IsRepository(up)?up:"";}}
        static string Repository=>Setting("Repository",()=>Home);
        static string ReaderFolder=>Path.Combine(Project,"Library","RigsReader");
        static string Reader=>Converter.FindReader(ReaderFolder,Repository==""?"":Path.Combine(Repository,"gs_import"));
        [SerializeField] string source="",output="";
        [SerializeField] float scale=1;
        [SerializeField] bool sharpen;
        [SerializeField] Vector3 mintUp=new Vector3(.0901f,.5425f,.8352f),mintCenter=new Vector3(0,.18f,-.14f);
        string about,problem;
        bool tools,needsReader;
        Vector2 scroll;
        IConvertPreview preview;
        string previewError;
        Converter shown;

        [MenuItem("RIGS/Convert...",priority=1)]
        public static void Open(){
            var w=GetWindow<ConvertWindow>("RIGS Convert");w.minSize=new Vector2(430,420);
        }
        bool Running=>job!=null&&!job.Done;
        bool Mint=>source.EndsWith(".mint",StringComparison.OrdinalIgnoreCase);
        void OnEnable(){EditorApplication.update+=Step;if(source!="")Inspect();}
        void OnDisable(){EditorApplication.update-=Step;ClosePreview();}
        void ClosePreview(){preview?.Dispose();preview=null;previewError=null;}

        // ---- Job ----------------------------------------------------------------------------------------

        // A script reload or play mode would end the worker, so both wait until the conversion is over.
        static void Begin(Converter started){
            log.Clear();job=started;
            EditorApplication.LockReloadAssemblies();
            progressId=UnityEditor.Progress.Start(started.Setup?"RIGS reader":"RIGS convert",Path.GetFileName(started.options.source));
            UnityEditor.Progress.RegisterCancelCallback(progressId,()=>{job?.Cancel();return true;});
            EditorApplication.update+=Watch;
            EditorApplication.playModeStateChanged+=Block;
            EditorApplication.wantsToQuit+=Quit;
        }
        static void Watch(){
            while(job.Log.TryDequeue(out var line)){log.Add(line);if(log.Count>400)log.RemoveAt(0);}
            if(!job.Done){UnityEditor.Progress.Report(progressId,job.Progress,job.Stage);return;}
            EditorApplication.update-=Watch;EditorApplication.playModeStateChanged-=Block;EditorApplication.wantsToQuit-=Quit;
            EditorApplication.UnlockReloadAssemblies();
            UnityEditor.Progress.Finish(progressId,job.Error!=null?UnityEditor.Progress.Status.Failed:job.Cancelled?UnityEditor.Progress.Status.Canceled:UnityEditor.Progress.Status.Succeeded);
            if(job.Error!=null)Debug.LogWarning("RIGS convert failed: "+job.Error);
            else if(!job.Cancelled&&!job.Setup)Debug.Log($"RIGS converted {job.options.output} in {job.Seconds:F0} s");
        }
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

        internal void Pick(string path){
            source=path;GUI.FocusControl(null);
            output=Path.Combine(Home!=""?Path.Combine(Home,"outputs","Converted"):Path.GetDirectoryName(path),Path.GetFileNameWithoutExtension(path).Replace(".compressed","")+".rigs");
            Inspect();
        }
        void Inspect(){
            about=problem=null;needsReader=false;
            try{
                if(!File.Exists(source)){problem="File not found.";return;}
                string ext=Path.GetExtension(source).ToLowerInvariant(),size=EditorUtility.FormatBytes(new FileInfo(source).Length);
                if(Array.IndexOf(Converter.Extensions,ext.TrimStart('.'))<0){
                    problem=ext==".psht"?"Export the Postshot project to PLY or SPZ first.":"Use a PLY, SPLAT, SPZ, SOG, KSPLAT or MINT file.";return;
                }
                if(Mint){
                    about=$"Animated MINT clip, {size}";
                    if(!Converter.IsRepository(Repository))problem="MINT clips are converted by the RIGS repository's Python script. Choose the repository folder under Tools.";
                    return;
                }
                using var s=SplatSource.Open(source);
                about=s==null?$"{ext.TrimStart('.').ToUpperInvariant()}, {size}. Read through SplatTransform.":
                    $"{Converter.Count(s.Count)} splats, {size}. "+(s.Count>=RigsPacker.SpatialMinimum?"Keeps every splat and streams detail by distance.":"Small scan: fixed tiers of 200,000 (PC) and 50,000 (Quest) splats.");
                if(s==null&&Reader==""){needsReader=true;problem="This format needs the SplatTransform reader. Installing it once downloads about 250 MB from npm into this project's Library folder and needs Node.js 22 or newer.";}
            }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is FormatException){problem=e.Message;}
        }
        void Step(){
            if(Running){Repaint();return;}
            if(job!=null&&shown!=job){
                shown=job;Repaint();
                if(job.Setup){if(source!="")Inspect();return;}
                if(job.Error==null&&!job.Cancelled&&job.Result.profile!="mint-gs-1"&&File.Exists(job.options.output))Show(job.options.output);
            }
            if(preview!=null&&preview.Busy){
                try{preview.Step();}catch(Exception e){ClosePreview();previewError=e.Message;}
                Repaint();
            }
        }
        void Show(string path){
            ClosePreview();
            if(Preview==null)return;
            try{preview=Preview(path);}catch(Exception e){previewError=e.Message;}
        }
        void OnGUI(){
            Drop();
            EditorGUILayout.Space(4);
            using(new EditorGUI.DisabledScope(Running)){
                using(new EditorGUILayout.HorizontalScope()){
                    EditorGUI.BeginChangeCheck();
                    source=EditorGUILayout.DelayedTextField("Source",source).Trim('"',' ');
                    if(EditorGUI.EndChangeCheck()&&source!="")Pick(source);
                    if(GUILayout.Button("Browse",GUILayout.Width(62))){
                        string p=EditorUtility.OpenFilePanelWithFilters("Choose a splat file",source==""?"":Path.GetDirectoryName(source),new[]{"Splat files",string.Join(",",Converter.Extensions),"All files","*"});
                        if(p!="")Pick(Path.GetFullPath(p));
                    }
                }
                using(new EditorGUILayout.HorizontalScope()){
                    output=EditorGUILayout.TextField("Output",output);
                    if(GUILayout.Button("Browse",GUILayout.Width(62))){
                        string p=EditorUtility.SaveFilePanel("Save archive",output==""?Project:Path.GetDirectoryName(output),Path.GetFileNameWithoutExtension(output),"rigs");
                        if(p!="")output=Path.GetFullPath(p);
                    }
                }
                if(source=="")EditorGUILayout.HelpBox("Drop a PLY, SPLAT, SPZ, SOG, KSPLAT or MINT file here.",MessageType.Info);
                else if(problem!=null){
                    EditorGUILayout.HelpBox(problem,needsReader?MessageType.Info:MessageType.Error);
                    if(needsReader&&GUILayout.Button("Install reader"))
                        Begin(Converter.InstallReader(UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ConvertWindow).Assembly).resolvedPath,ReaderFolder));
                }
                else if(about!=null)EditorGUILayout.HelpBox(about,MessageType.None);
                if(Mint){
                    mintUp=EditorGUILayout.Vector3Field(new GUIContent("Floor normal","Up direction of the clip in its own axes. The default fits the MMA clip."),mintUp);
                    mintCenter=EditorGUILayout.Vector3Field(new GUIContent("Center","Point placed in front of the viewer. The default fits the MMA clip."),mintCenter);
                }else{
                    scale=EditorGUILayout.FloatField(new GUIContent("Metres per unit","Multiplies the scan size. Fine detail loads within about 2 m of the viewer, so scans in other units need this."),scale);
                    bool can=Converter.IsRepository(Repository)&&SharpenPython!="";
                    using(new EditorGUI.DisabledScope(!can))
                        sharpen=EditorGUILayout.ToggleLeft(new GUIContent("Sharpen reduced levels on the GPU (slow)","Fits the reduced levels to renders of the full scan. Uses a rasterizer licensed for non-commercial research."),sharpen&&can);
                    if(sharpen&&can)EditorGUILayout.HelpBox("The sharpening step uses Inria's rasterizer, which is licensed for non-commercial research only.",MessageType.Warning);
                    else if(!can)EditorGUILayout.LabelField(" ","Sharpening needs the RIGS repository and its GPU Python, see Tools.",EditorStyles.miniLabel);
                }
                tools=EditorGUILayout.Foldout(tools,"Tools",true);
                if(tools)using(new EditorGUI.IndentLevelScope()){
                    EditorGUI.BeginChangeCheck();
                    Tool("RIGS repository","Repository",Repository);
                    if(EditorGUI.EndChangeCheck()&&source!="")Inspect();
                    Tool("Python for MINT","MintPython",MintPython);
                    Tool("Python for sharpening","SharpenPython",SharpenPython);
                }
            }
            EditorGUILayout.Space(4);
            if(Running){
                var bar=EditorGUILayout.GetControlRect(false,20);
                EditorGUI.ProgressBar(bar,job.Progress,$"{job.Stage}   {job.Progress*100:F0}%   {job.Seconds:F0} s");
                using(new EditorGUI.DisabledScope(job.Cancelled))if(GUILayout.Button(job.Cancelled?"Cancelling":"Cancel",GUILayout.Height(24)))job.Cancel();
            }else using(new EditorGUI.DisabledScope(source==""||output==""||problem!=null||!(scale>0)||EditorApplication.isPlayingOrWillChangePlaymode)){
                if(GUILayout.Button("Convert",GUILayout.Height(28))&&Confirm()){
                    ClosePreview();shown=null;
                    Begin(Converter.Start(new Options{source=source,output=output,root=Repository,reader=Reader,scale=scale,sharpen=sharpen,sharpenPython=SharpenPython,mintPython=MintPython,
                        mintUp=new[]{mintUp.x,mintUp.y,mintUp.z},mintCenter=new[]{mintCenter.x,mintCenter.y,mintCenter.z}}));
                }
            }
            if(job!=null&&job.Done)Finished();
            if(log.Count>0&&preview==null){
                scroll=EditorGUILayout.BeginScrollView(scroll);
                EditorGUILayout.SelectableLabel(string.Join("\n",log),EditorStyles.miniLabel,GUILayout.Height(14*log.Count+8));
                EditorGUILayout.EndScrollView();
            }
            View();
        }
        bool Confirm()=>!File.Exists(output)||EditorUtility.DisplayDialog("Replace file?",output+"\nalready exists. Replace it?","Replace","Keep");
        static void Tool(string label,string key,string value){
            EditorGUI.BeginChangeCheck();
            string v=EditorGUILayout.DelayedTextField(label,value);
            if(EditorGUI.EndChangeCheck())EditorPrefs.SetString("RIGS.Convert."+key,v.Trim('"',' '));
        }
        void Finished(){
            if(job.Setup&&job.Error==null){
                if(!job.Cancelled)EditorGUILayout.HelpBox("The reader is installed.",MessageType.Info);
                return;
            }
            string made=job.options.output;
            if(job.Error!=null){EditorGUILayout.HelpBox(job.Error,MessageType.Error);return;}
            if(job.Cancelled){EditorGUILayout.HelpBox("Cancelled. Nothing was written.",MessageType.Info);return;}
            var r=job.Result;
            EditorGUILayout.HelpBox($"{Path.GetFileName(made)} is ready: {EditorUtility.FormatBytes(r.bytes)} in {job.Seconds:F0} s.",MessageType.Info);
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("Show in folder"))EditorUtility.RevealInFinder(made);
                if(preview!=null){
                    if(GUILayout.Button("Outside view"))preview.Outside();
                    if(GUILayout.Button("Inside view"))preview.Inside();
                }
            }
        }
        void View(){
            if(previewError!=null){EditorGUILayout.HelpBox("No preview: "+previewError,MessageType.Warning);return;}
            if(preview==null){GUILayout.FlexibleSpace();return;}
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
        void Drop(){
            var e=Event.current;
            if(Running||e.type!=EventType.DragUpdated&&e.type!=EventType.DragPerform)return;
            var paths=DragAndDrop.paths;
            if(paths==null||paths.Length!=1)return;
            DragAndDrop.visualMode=DragAndDropVisualMode.Copy;
            if(e.type==EventType.DragPerform){DragAndDrop.AcceptDrag();Pick(Path.GetFullPath(paths[0]));}
            e.Use();
        }
    }
}
