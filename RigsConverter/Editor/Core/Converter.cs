using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
namespace RigsV6.Convert
{
    public sealed class Options
    {
        public string source,output;
        // The RIGS repository, for MINT and sharpening. Empty when the plugin is used on its own.
        public string root="";
        // SplatTransform's cli.mjs, for formats that the C# reader does not know.
        public string reader="";
        public float scale=1;
        public bool sharpen;
        public string sharpenPython,mintPython;
        // Floor normal and center of a MINT clip in its own axes. The defaults fit the MMA clip.
        public float[] mintUp={.0901f,.5425f,.8352f},mintCenter={0,.18f,-.14f};
    }
    // One conversion on a worker thread. The window polls Stage, Progress and Log.
    public sealed class Converter
    {
        public static readonly string[] Extensions={"ply","splat","spz","sog","ksplat","mint"};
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

        public bool Setup{get;private set;}

        Converter(Options o){options=o;}
        public static Converter Start(Options o){
            var c=new Converter(o);
            c.Task=System.Threading.Tasks.Task.Run(()=>{try{c.Run();}finally{c.clock.Stop();}});
            return c;
        }
        // Downloads the pinned SplatTransform release with npm. A partial download never reaches the target folder.
        public static Converter InstallReader(string packageFolder,string target){
            var c=new Converter(new Options{source="reader"}){Setup=true};
            c.Task=System.Threading.Tasks.Task.Run(()=>{try{c.Install(packageFolder,target);}finally{c.clock.Stop();}});
            return c;
        }
        void Install(string packageFolder,string target){
            Report("Downloading the reader",0);
            string work=target+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
            Directory.CreateDirectory(work);
            try{
                foreach(var name in new[]{"package.json","package-lock.json"})File.Copy(Path.Combine(packageFolder,"Reader~",name),Path.Combine(work,name));
                const string npm="npm ci --no-audit --no-fund";
                try{
                    if(Windows)Process("cmd.exe","/d /c "+npm,work,Say);
                    else Process("/bin/sh","-lc \""+npm+"\"",work,Say);
                }catch(Exception e) when(!(e is OperationCanceledException)){throw new Exception("The reader could not be installed. Node.js 22 or newer is needed.\n"+e.Message);}
                if(!File.Exists(Path.Combine(work,Cli)))throw new FileNotFoundException("The download has no reader in it.");
                if(Directory.Exists(target))Directory.Delete(target,true);
                Directory.Move(work,target);
                Report("Done",1);
            }finally{
                try{if(Directory.Exists(work))Directory.Delete(work,true);}catch(Exception e) when(e is IOException||e is UnauthorizedAccessException){Say("Could not remove "+work);}
            }
        }
        static bool Windows=>Path.DirectorySeparatorChar=='\\';
        public void Cancel()=>stop.Cancel();
        void Say(string text)=>Log.Enqueue(text);
        public static string Count(int n)=>n.ToString("N0",CultureInfo.InvariantCulture);
        void Report(string stage,float value){Stage=stage;progress=value;}

        public static bool NeedsReader(string path){
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext==".mint")return false;
            using var s=SplatSource.Open(path);return s==null;
        }
        static readonly string Cli=Path.Combine("node_modules","@playcanvas","splat-transform","bin","cli.mjs");
        // First installed reader among these folders, or an empty string.
        public static string FindReader(params string[] folders){
            foreach(var f in folders)if(!string.IsNullOrEmpty(f)&&File.Exists(Path.Combine(f,Cli)))return Path.Combine(f,Cli);
            return "";
        }
        public static bool IsRepository(string folder)=>!string.IsNullOrEmpty(folder)&&File.Exists(Path.Combine(folder,"convert_mint.py"))&&File.Exists(Path.Combine(folder,"gs_import","refine_any.py"));

        void Run(){
            var o=options;
            string source=Path.GetFullPath(o.source),output=Path.GetFullPath(o.output);
            if(!File.Exists(source))throw new FileNotFoundException("The source file is missing.");
            if(!output.EndsWith(".rigs",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("The output name must end in .rigs");
            if(string.Equals(source,output,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Choose an output different from the source.");
            string ext=Path.GetExtension(source).ToLowerInvariant();
            if(Array.IndexOf(Extensions,ext.TrimStart('.'))<0)throw new NotSupportedException("Unsupported file type "+ext);
            string folder=Path.GetDirectoryName(output);Directory.CreateDirectory(folder);
            // Work in a private folder beside the output, so a failure never touches an earlier conversion.
            string work=Path.Combine(folder,".convert-"+Guid.NewGuid().ToString("N").Substring(0,8));
            Directory.CreateDirectory(work);
            try{
                string made=Path.Combine(work,"result.rigs");
                if(ext==".mint")Mint(source,made);
                else{if(o.sharpen)NeedRepository();Splats(source,made,work);}
                stop.Token.ThrowIfCancellationRequested();
                if(o.sharpen&&ext!=".mint"){
                    if(Result.profile!="spatial-gs-1")Say($"Sharpening skipped. It needs at least {Count(RigsPacker.SpatialMinimum)} splats.");
                    else made=Sharpen(made,work);
                }
                stop.Token.ThrowIfCancellationRequested();
                if(File.Exists(output))File.Delete(output);
                File.Move(made,output);
                Result??=new PackResult{profile="mint-gs-1"};
                Result.bytes=new FileInfo(output).Length;
                Report("Done",1);
            }finally{
                try{Directory.Delete(work,true);}catch(IOException){Say("Could not remove "+work);}
            }
        }
        void Splats(string source,string made,string work){
            var src=SplatSource.Open(source);
            try{
                if(src==null){
                    string cli=options.reader;
                    if(!File.Exists(cli))throw new FileNotFoundException("This format needs the SplatTransform reader. Install it from the RIGS Convert window.");
                    Report("Reading "+Path.GetExtension(source).TrimStart('.').ToUpperInvariant(),0);
                    string plain=Path.Combine(work,"source.ply");
                    Process("node",$"\"{cli}\" -q -w \"{source}\" \"{plain}\"",work,null);
                    src=SplatSource.Open(plain)??throw new InvalidDataException("The reader returned an unexpected layout.");
                }
                Space(made,src);
                Say($"{Count(src.Count)} splats, harmonics degree {(src.Rest==0?0:src.Rest==9?1:src.Rest==24?2:3)}");
                Result=RigsPacker.Pack(src,made,options.scale,stop.Token,Report);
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
        void NeedRepository(){
            if(!IsRepository(options.root))throw new DirectoryNotFoundException("This step runs scripts from the RIGS repository. Choose its folder under Tools.");
        }
        void Mint(string source,string made){
            NeedRepository();
            string script=Path.Combine(options.root,"convert_mint.py");
            if(!File.Exists(script)||!Directory.Exists(Path.Combine(options.root,".research","mint-supplied","src","mintfmt")))
                throw new FileNotFoundException("MINT conversion needs the mintfmt package in .research/mint-supplied/src.");
            Report("Converting MINT clip",0);
            Process(options.mintPython,$"-u \"{script}\" \"{source}\" \"{made}\" --up {Floats(options.mintUp)} --center {Floats(options.mintCenter)}",options.root,line=>{
                var m=Regex.Match(line,@"^(\d+) of (\d+)");
                if(m.Success)progress=int.Parse(m.Groups[1].Value)/(float)int.Parse(m.Groups[2].Value);
            });
        }
        string Sharpen(string made,string work){
            string script=Path.Combine(options.root,"gs_import","refine_any.py"),sharp=Path.Combine(work,"sharp.rigs");
            Report("Sharpening on the GPU",0);
            float steps=0;
            Process(options.sharpenPython,$"-u \"{script}\" \"{made}\" \"{sharp}\"",options.root,line=>{
                var m=Regex.Match(line,@"^steps (\d+)");if(m.Success)steps=int.Parse(m.Groups[1].Value);
                m=Regex.Match(line,@"^(\d+) loss");if(m.Success&&steps>0)progress=int.Parse(m.Groups[1].Value)/steps;
            });
            return sharp;
        }
        void Process(string exe,string args,string folder,Action<string> line){
            if(string.IsNullOrEmpty(exe))throw new FileNotFoundException("Choose a Python program under Tools first.");
            var info=new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=folder};
            info.EnvironmentVariables["PYTHONIOENCODING"]="utf-8";
            using var p=new Process{StartInfo=info};
            var tail=new ConcurrentQueue<string>();
            void Take(string text){
                if(string.IsNullOrWhiteSpace(text))return;
                tail.Enqueue(text);while(tail.Count>12)tail.TryDequeue(out _);
                if(line!=null){Say(text);line(text);}
            }
            p.OutputDataReceived+=(s,e)=>Take(e.Data);p.ErrorDataReceived+=(s,e)=>Take(e.Data);
            try{p.Start();}catch(System.ComponentModel.Win32Exception){throw new FileNotFoundException("Could not start "+exe+". Check that it is installed.");}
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
