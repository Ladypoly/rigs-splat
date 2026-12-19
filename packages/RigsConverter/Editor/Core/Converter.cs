using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
namespace RigsV6.Convert
{
    public sealed class Options
    {
        public string source,output;
        // External tools. ConvertWindow.FindTools fills these in. PLY and SPLAT need none of them.
        // Node.js and SplatTransform's cli.mjs read SPZ, SOG, KSPLAT, compressed PLY and what a zip holds.
        public string node="",reader="";
        // Folder with convert_mint.py and refine_any.py, and the folder that holds the mintfmt package.
        public string scripts="",mintfmt="";
        public float scale=1;
        public bool sharpen;
        // Smaller pages that need RIGS Player 0.1.16 or later (0.1.15 for scans without harmonics). Off writes files that every player reads. Sharpened scans are always written the older way.
        public bool compact=true;
        // Off leaves room for other programs: half the processor threads, low priority, and pauses and spare memory on the graphics card.
        public bool fullSpeed;
        public string sharpenPython="",mintPython="";
        // Tried in order when sharpenPython cannot load the GPU packages.
        public string[] sharpenOthers=Array.Empty<string>();
        // Floor normal and center of a MINT clip in its own axes. The defaults fit the MMA clip.
        public float[] mintUp={.0901f,.5425f,.8352f},mintCenter={0,.18f,-.14f};
    }
    // One conversion on a worker thread. The window polls Stage, Progress and Log.
    public sealed class Converter
    {
        public static readonly string[] Extensions={"ply","splat","spz","sog","ksplat","mint","zip"};
        // Unbundled SOG, and the streamed SOG that SuperSplat offers as a zip download.
        static readonly string[] Json={"lod-meta.json","meta.json"};
        static bool Named(string path,string name)=>string.Equals(Path.GetFileName(path),name,StringComparison.OrdinalIgnoreCase);
        static bool IsJson(string path)=>Array.Exists(Json,n=>Named(path,n));
        public static bool Accepts(string path)=>IsJson(path)||Array.IndexOf(Extensions,Path.GetExtension(path).TrimStart('.').ToLowerInvariant())>=0;
        // Unpacks a zip and returns the one splat file in it: lod-meta.json first, then meta.json, then any other.
        string Unzip(string zip,string folder){
            string root=Path.GetFullPath(folder)+Path.DirectorySeparatorChar;
            var files=new List<string>();
            long total=0;
            using(var z=ZipFile.OpenRead(zip)){
                foreach(var e in z.Entries){
                    stop.Token.ThrowIfCancellationRequested();
                    if(e.FullName.EndsWith("/")||e.FullName.EndsWith("\\"))continue;
                    string to=Path.GetFullPath(Path.Combine(root,e.FullName));
                    if(!to.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unsafe path in the zip: "+e.FullName);
                    if((total+=e.Length)>64L<<30)throw new InvalidDataException("The zip is too large.");
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    e.ExtractToFile(to,true);files.Add(to);
                }
            }
            int Depth(string p)=>p.Substring(root.Length).Split(Path.DirectorySeparatorChar).Length;
            var picks=new Func<string,bool>[]{p=>Named(p,"lod-meta.json"),p=>Named(p,"meta.json"),
                p=>{string x=Path.GetExtension(p).TrimStart('.').ToLowerInvariant();return x!="zip"&&x!="mint"&&Array.IndexOf(Extensions,x)>=0;}};
            foreach(var pick in picks){
                var found=files.FindAll(p=>pick(p));
                if(found.Count==0)continue;
                // Chunks of a streamed SOG each have a meta.json of their own, one folder down.
                int least=found.Min(Depth);
                var top=found.FindAll(p=>Depth(p)==least);
                if(top.Count!=1)throw new InvalidDataException("The zip holds more than one splat file: "+string.Join(", ",top.Take(4).Select(Path.GetFileName)));
                return top[0];
            }
            throw new InvalidDataException("No splat file in this zip.");
        }
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        readonly Stopwatch clock=Stopwatch.StartNew();
        public readonly ConcurrentQueue<string> Log=new ConcurrentQueue<string>();
        public readonly Options options;
        public volatile string Stage="Starting";
        volatile float progress;
        public float Progress=>progress;
        public double Seconds=>clock.Elapsed.TotalSeconds;
        public PackResult Result{get;private set;}
        public Task Task{get;private set;}
        public bool Done=>Task!=null&&Task.IsCompleted;
        public bool Cancelled=>stop.IsCancellationRequested;
        public string Error=>Task?.Exception?.GetBaseException() is Exception e&&!(e is OperationCanceledException)?e.Message:null;

        Converter(Options o){options=o;}
        public static Converter Start(Options o){
            var c=new Converter(o);
            c.Task=System.Threading.Tasks.Task.Run(()=>{try{c.Run();}finally{c.clock.Stop();}});
            return c;
        }
        public const string NoNode="Needs Node.js 20 or newer. Install it from nodejs.org, then press Retry.";
        public const string NoMintfmt="Needs the mintfmt package, which has no licence to be bundled. Choose its folder under Options, then press Retry.";
        public const string NoMintPython="Needs Python 3.10 or newer with NumPy 1.26 or newer. Install them, then press Retry.";
        public const string NoSharpen="Sharpening needs Python with PyTorch, Numba and diff_gaussian_rasterization. Turn it off or choose that Python under Options.";
        int Threads=>Math.Max(1,options.fullSpeed?Environment.ProcessorCount-2:Environment.ProcessorCount/2);
        static bool Windows=>Path.DirectorySeparatorChar=='\\';
        public void Cancel()=>stop.Cancel();
        void Say(string text)=>Log.Enqueue(text);
        public static string Count(int n)=>n.ToString("N0",CultureInfo.InvariantCulture);
        void Report(string stage,float value){Stage=stage;progress=value;}

        public static bool NeedsReader(string path){
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext==".mint")return false;
            if(ext==".zip"||IsJson(path))return true;
            using var s=SplatSource.Open(path);return s==null;
        }
        void Run(){
            var thread=Thread.CurrentThread;var old=thread.Priority;
            if(!options.fullSpeed)thread.Priority=System.Threading.ThreadPriority.BelowNormal;
            try{Convert();}finally{thread.Priority=old;}
        }
        void Convert(){
            var o=options;
            string source=Path.GetFullPath(o.source),output=Path.GetFullPath(o.output);
            if(!File.Exists(source))throw new FileNotFoundException("The source file is missing.");
            if(!output.EndsWith(".rigs",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("The output name must end in .rigs");
            if(string.Equals(source,output,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Choose an output different from the source.");
            string ext=Path.GetExtension(source).ToLowerInvariant();
            if(!Accepts(source))throw new NotSupportedException("Unsupported file type "+ext);
            string folder=Path.GetDirectoryName(output);Directory.CreateDirectory(folder);
            // Work in a private folder beside the output, so a failure never touches an earlier conversion.
            string work=Path.Combine(folder,".convert-"+Guid.NewGuid().ToString("N").Substring(0,8));
            Directory.CreateDirectory(work);
            try{
                string made=Path.Combine(work,"result.rigs");
                if(ext==".mint")Mint(source,made);
                else{if(o.sharpen&&string.IsNullOrEmpty(o.sharpenPython))throw new FileNotFoundException(NoSharpen);if(o.sharpen)PickPython();Splats(source,made,work);}
                stop.Token.ThrowIfCancellationRequested();
                if(o.sharpen&&ext!=".mint"){
                    if(Result.profile!="spatial-gs-1")Skip($"needs at least {Count(RigsPacker.SpatialMinimum)} splats");
                    else made=Sharpen(made,work);
                }
                stop.Token.ThrowIfCancellationRequested();
                if(File.Exists(output))File.Delete(output);
                File.Move(made,output);
                Result??=new PackResult{profile="anim-1"};
                Result.bytes=new FileInfo(output).Length;
                Report("Done",1);
            }finally{
                try{Directory.Delete(work,true);}catch(IOException){Say("Could not remove "+work);}
            }
        }
        void Splats(string source,string made,string work){
            if(Path.GetExtension(source).ToLowerInvariant()==".zip"){
                Report("Unpacking ZIP",0);
                source=Unzip(source,Path.Combine(work,"zip"));
                Say("Found "+Path.GetFileName(source)+" in the zip");
            }
            var src=IsJson(source)?null:SplatSource.Open(source);
            try{
                if(src==null){
                    if(string.IsNullOrEmpty(options.node)||!File.Exists(options.reader))throw new FileNotFoundException(NoNode);
                    Report("Reading "+(IsJson(source)?"SOG":Path.GetExtension(source).TrimStart('.').ToUpperInvariant()),0);
                    string plain=Path.Combine(work,"source.ply");
                    // A streamed SOG holds the scene several times. Level 0 is the full one.
                    string level=Named(source,"lod-meta.json")?"-L 0 ":"";
                    Process(options.node,$"\"{options.reader}\" -q -w {level}\"{source}\" \"{plain}\"",work,null);
                    src=SplatSource.Open(plain)??throw new InvalidDataException("The reader returned an unexpected layout.");
                }
                Space(made,src);
                Say($"{Count(src.Count)} splats, harmonics degree {(src.Rest==0?0:src.Rest==9?1:src.Rest==24?2:3)}");
                Result=RigsPacker.Pack(src,made,options.scale,stop.Token,Report,Threads,!options.fullSpeed,options.compact&&!options.sharpen);
                if(Result.skipped>0)Say($"{Count(Result.skipped)} broken splats left out");
                Say($"{Result.profile}, levels {string.Join(" / ",Array.ConvertAll(Result.levels,Count))}");
            }finally{src?.Dispose();}
        }
        static void Space(string path,SplatSource src){
            // The finest level is written twice, once as pages and once in the archive.
            long need=2L*src.Count*(36+2*Math.Max(24,Math.Min(45,src.Rest)));
            var drive=new DriveInfo(Path.GetPathRoot(path));
            if(drive.AvailableFreeSpace<need)throw new IOException($"Drive {drive.Name} needs about {(need/1e9).ToString("F1",CultureInfo.InvariantCulture)} GB free. Pick an output on another drive.");
        }
        static string Floats(float[] v)=>string.Join(" ",Array.ConvertAll(v,x=>x.ToString("R",CultureInfo.InvariantCulture)));
        void Mint(string source,string made){
            if(string.IsNullOrEmpty(options.mintfmt))throw new FileNotFoundException(NoMintfmt);
            if(string.IsNullOrEmpty(options.mintPython))throw new FileNotFoundException(NoMintPython);
            string script=Path.Combine(options.scripts,"convert_mint.py");
            Report("Converting MINT clip",0);
            Process(options.mintPython,$"-u \"{script}\" \"{source}\" \"{made}\" --up {Floats(options.mintUp)} --center {Floats(options.mintCenter)} --workers {Math.Min(4,Threads)}",Path.GetDirectoryName(made),line=>{
                var m=Regex.Match(line,@"^(\d+) of (\d+)");
                if(m.Success)progress=int.Parse(m.Groups[1].Value)/(float)int.Parse(m.Groups[2].Value);
            });
        }
        // Installed packages can still fail to load, and some versions of the rasterizer take other settings. Find out before the long work starts.
        void PickPython(){
            Report("Checking the GPU Python",0);
            string why="";
            foreach(var python in new[]{options.sharpenPython}.Concat(options.sharpenOthers).Distinct()){
                try{
                    Process(python,"\""+Path.Combine(options.scripts,"refine_any.py")+"\" --check",options.scripts,null);
                    options.sharpenPython=python;Say("Sharpening with "+python);return;
                }catch(Exception e) when(!(e is OperationCanceledException)){why=e.Message;Say("Skipped "+python+", its GPU packages do not work here.");}
            }
            throw new Exception("None of the Pythons found can sharpen. "+why);
        }
        void Skip(string why){Result.note="Not sharpened: "+why;Say(Result.note);}
        string Sharpen(string made,string work){
            string script=Path.Combine(options.scripts,"refine_any.py"),sharp=Path.Combine(work,"sharp.rigs");
            Report("Sharpening on the GPU",0);
            float steps=0;string skipped=null;
            Process(options.sharpenPython,$"-u \"{script}\" \"{made}\" \"{sharp}\""+(options.fullSpeed?"":" --gentle"),Path.GetDirectoryName(made),line=>{
                var m=Regex.Match(line,@"^steps (\d+)");if(m.Success)steps=int.Parse(m.Groups[1].Value);
                m=Regex.Match(line,@"^(\d+) views of (\d+)");if(m.Success)Report("Drawing the full scan",int.Parse(m.Groups[1].Value)/float.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture));
                m=Regex.Match(line,@"^references");if(m.Success)Report("Sharpening on the GPU",0);
                m=Regex.Match(line,@"^(\d+) loss");if(m.Success&&steps>0)progress=int.Parse(m.Groups[1].Value)/steps;
                if(line.StartsWith("skipped: ",StringComparison.Ordinal))skipped=line.Substring(9);
            });
            if(skipped==null)return sharp;
            Skip(skipped);return made;
        }
        void Process(string exe,string args,string folder,Action<string> line){
            var info=new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=folder};
            info.EnvironmentVariables["PYTHONIOENCODING"]="utf-8";
            // Keep Python from writing into the plugin folder.
            info.EnvironmentVariables["PYTHONDONTWRITEBYTECODE"]="1";
            // Number libraries otherwise start one thread per processor in every process.
            if(!options.fullSpeed)foreach(var name in new[]{"OMP_NUM_THREADS","OPENBLAS_NUM_THREADS","MKL_NUM_THREADS","NUMBA_NUM_THREADS"})
                info.EnvironmentVariables[name]=Math.Max(1,Threads/4).ToString(CultureInfo.InvariantCulture);
            if(!string.IsNullOrEmpty(options.mintfmt))info.EnvironmentVariables["PYTHONPATH"]=options.mintfmt;
            using var p=new Process{StartInfo=info};
            var tail=new ConcurrentQueue<string>();
            void Take(string text){
                if(string.IsNullOrWhiteSpace(text))return;
                tail.Enqueue(text);while(tail.Count>12)tail.TryDequeue(out _);
                if(line!=null){Say(text);line(text);}
            }
            p.OutputDataReceived+=(s,e)=>Take(e.Data);p.ErrorDataReceived+=(s,e)=>Take(e.Data);
            try{p.Start();}catch(System.ComponentModel.Win32Exception){throw new FileNotFoundException("Could not start "+exe+". Check that it is installed.");}
            // Worker processes started later inherit this.
            if(!options.fullSpeed)try{p.PriorityClass=ProcessPriorityClass.BelowNormal;}catch(Exception e) when(e is InvalidOperationException||e is System.ComponentModel.Win32Exception||e is NotSupportedException){}
            p.BeginOutputReadLine();p.BeginErrorReadLine();
            while(!p.WaitForExit(100))if(stop.IsCancellationRequested){Kill(p);stop.Token.ThrowIfCancellationRequested();}
            p.WaitForExit();
            if(p.ExitCode!=0)throw new Exception(Path.GetFileName(exe)+" failed:\n"+string.Join("\n",tail));
        }
        // Python starts worker processes of its own, so end the whole tree that this conversion started.
        static void Kill(Process p){
            if(!Windows){try{p.Kill();}catch(InvalidOperationException){}return;}
            try{
                using var k=System.Diagnostics.Process.Start(new ProcessStartInfo("taskkill",$"/T /F /PID {p.Id}"){UseShellExecute=false,CreateNoWindow=true});
                k.WaitForExit(5000);p.WaitForExit(5000);
            }catch(Exception){try{p.Kill();}catch(InvalidOperationException){}}
        }
    }
}
