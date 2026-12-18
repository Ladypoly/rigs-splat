using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
namespace RigsV6.Convert
{
    // Finds the programs that the converter starts. Bundled copies come first, then the usual install folders.
    // A path typed under Options wins over both.
    static class Tools
    {
        internal const string Node="Node",Mintfmt="Mintfmt",MintPython="MintPython",SharpenPython="SharpenPython";
        static readonly Dictionary<string,string> found=new Dictionary<string,string>();
        static string package;
        static string Package=>package??=UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(Tools).Assembly).resolvedPath;
        static bool Windows=>Path.DirectorySeparatorChar=='\\';

        internal static void Fill(Options o){
            o.node=Get(Node);o.reader=Path.Combine(Package,"Reader~","splat-transform","bin","cli.mjs");
            o.scripts=Path.Combine(Package,"Scripts~");
            o.mintfmt=Get(Mintfmt);o.mintPython=Get(MintPython);o.sharpenPython=Get(SharpenPython);
            if(o.sharpenPython!=""&&!Chosen(SharpenPython))o.sharpenOthers=Pythons().Where(CanSharpen).ToArray();
        }
        internal static bool Chosen(string tool)=>EditorPrefs.GetString("RIGS.Convert."+tool,"")!="";
        internal static void Choose(string tool,string path){EditorPrefs.SetString("RIGS.Convert."+tool,path.Trim('"',' '));Refresh();}
        internal static void Refresh()=>found.Clear();
        // Full path of a tool, or an empty string.
        internal static string Get(string tool){
            string own=EditorPrefs.GetString("RIGS.Convert."+tool,"");
            if(own!=""&&(File.Exists(own)||Directory.Exists(own)))return own;
            if(!found.TryGetValue(tool,out var path))
                found[tool]=path=(tool==Node?Nodes().FirstOrDefault(GoodNode):tool==Mintfmt?Mintfmts().FirstOrDefault(HasMintfmt):
                    tool==MintPython?Pythons().FirstOrDefault(HasNumpy):
                    Pythons().FirstOrDefault(CanSharpen))??"";
            return path;
        }
        internal static bool Bundled(string path)=>path!=""&&path.StartsWith(Package,StringComparison.OrdinalIgnoreCase);

        static string Env(string name)=>Environment.GetEnvironmentVariable(name)??"";
        static string Home(params string[] more)=>Path.Combine(new[]{Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}.Concat(more).ToArray());
        static string Folder(Environment.SpecialFolder f,params string[] more)=>Path.Combine(new[]{Environment.GetFolderPath(f)}.Concat(more).ToArray());
        // Subfolders, newest version number first.
        static IEnumerable<string> Under(string folder,string pattern="*"){
            try{
                return Directory.Exists(folder)?Directory.GetDirectories(folder,pattern).OrderByDescending(d=>Number(Path.GetFileName(d))).ToArray():Array.Empty<string>();
            }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException){return Array.Empty<string>();}
        }
        static Version Number(string text){
            var m=Regex.Match(text,@"(\d+)(?:\.(\d+))?(?:\.(\d+))?");
            int Part(int i)=>m.Groups[i].Success&&int.TryParse(m.Groups[i].Value,out int n)?n:0;
            return new Version(Part(1),Part(2),Part(3));
        }
        static IEnumerable<string> OnPath()=>Env("PATH").Split(Path.PathSeparator).Select(p=>p.Trim('"',' ')).Where(p=>p!=""&&p.IndexOfAny(Path.GetInvalidPathChars())<0);

        static IEnumerable<string> Nodes(){
            string exe=Windows?"node.exe":"node";
            var folders=new List<string>{Path.Combine(Package,"Reader~")};
            folders.AddRange(OnPath());
            if(Windows){
                folders.Add(Folder(Environment.SpecialFolder.ProgramFiles,"nodejs"));
                folders.Add(Folder(Environment.SpecialFolder.LocalApplicationData,"Programs","nodejs"));
                folders.AddRange(Under(Env("NVM_HOME")!=""?Env("NVM_HOME"):Folder(Environment.SpecialFolder.ApplicationData,"nvm"),"v*"));
                folders.AddRange(Under(Folder(Environment.SpecialFolder.LocalApplicationData,"Volta","tools","image","node")));
                folders.AddRange(Under(Folder(Environment.SpecialFolder.ApplicationData,"fnm","node-versions")).Select(d=>Path.Combine(d,"installation")));
            }else{
                // Unity started from the Finder does not see the shell's PATH.
                folders.AddRange(new[]{"/opt/homebrew/bin","/usr/local/bin","/usr/bin"});
                folders.AddRange(Under(Home(".nvm","versions","node")).Select(d=>Path.Combine(d,"bin")));
            }
            return folders.Select(f=>Path.Combine(f,exe)).Where(File.Exists);
        }
        static bool GoodNode(string exe){
            try{
                using var p=Process.Start(new ProcessStartInfo(exe,"--version"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true});
                if(!p.WaitForExit(5000)){p.Kill();return false;}
                return Number(p.StandardOutput.ReadToEnd()).Major>=20;
            }catch(Exception e) when(e is System.ComponentModel.Win32Exception||e is InvalidOperationException){return false;}
        }

        // Every Python with its own packages: virtual environments, conda, python.org and Homebrew.
        static IEnumerable<string> Pythons(){
            var homes=new List<string>();
            foreach(var f in Near())homes.AddRange(new[]{Path.Combine(f,".venv"),Path.Combine(f,"venv")});
            homes.AddRange(new[]{Env("VIRTUAL_ENV"),Env("CONDA_PREFIX")});
            foreach(var p in OnPath())homes.Add(Regex.IsMatch(Path.GetFileName(p.TrimEnd('/','\\')),"^(Scripts|bin)$",RegexOptions.IgnoreCase)?Path.GetDirectoryName(p.TrimEnd('/','\\')):p);
            if(Windows){
                homes.AddRange(Under(Folder(Environment.SpecialFolder.LocalApplicationData,"Programs","Python")));
                homes.AddRange(Under(Folder(Environment.SpecialFolder.ProgramFiles),"Python3*"));
                homes.AddRange(Under(Path.GetPathRoot(Environment.SystemDirectory),"Python3*"));
            }else homes.AddRange(new[]{"/opt/homebrew","/usr/local","/usr"});
            // Conda lists all of its environments here, also those outside its own folder.
            string list=Home(".conda","environments.txt");
            try{if(File.Exists(list))homes.AddRange(File.ReadAllLines(list).Select(l=>l.Trim()));}catch(IOException){}
            foreach(var conda in new[]{"miniconda3","anaconda3","miniforge3","mambaforge"})
                foreach(var root in new[]{Home(conda),Folder(Environment.SpecialFolder.CommonApplicationData,conda)}){homes.Add(root);homes.AddRange(Under(Path.Combine(root,"envs")));}
            return homes.Where(h=>!string.IsNullOrEmpty(h)).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(h=>(Windows?new[]{Path.Combine(h,"Scripts","python.exe"),Path.Combine(h,"python.exe")}:new[]{Path.Combine(h,"bin","python3")}).FirstOrDefault(File.Exists))
                .Where(p=>p!=null);
        }
        static IEnumerable<string> Packages(string python){
            string home=Path.GetDirectoryName(python);
            if(Regex.IsMatch(Path.GetFileName(home),"^(Scripts|bin)$",RegexOptions.IgnoreCase))home=Path.GetDirectoryName(home);
            if(Windows){
                var all=new List<string>{Path.Combine(home,"Lib","site-packages")};
                // Packages installed for the user only. Virtual environments have no python3xx.dll and do not see them.
                foreach(var dll in Directory.GetFiles(home,"python3??.dll"))
                    all.Add(Folder(Environment.SpecialFolder.ApplicationData,"Python","P"+Path.GetFileNameWithoutExtension(dll).Substring(1),"site-packages"));
                return all;
            }
            return Under(Path.Combine(home,"lib"),"python3*").Select(d=>Path.Combine(d,"site-packages"));
        }
        static bool Has(string python,string package)=>Packages(python).Any(s=>Directory.Exists(Path.Combine(s,package)));
        static bool CanSharpen(string python)=>Has(python,"numpy")&&Has(python,"torch")&&Has(python,"numba")&&Has(python,"diff_gaussian_rasterization");
        static bool HasNumpy(string python)=>Has(python,"numpy")&&Packages(python).Any(s=>Under(s,"numpy-*.dist-info").Any(d=>Number(Path.GetFileName(d))>=new Version(1,26,0)));

        // The project, the folders above it and their direct subfolders. This reaches a RIGS repository beside the project.
        // The plugin's own folder is in that repository when it was installed from disk.
        static IEnumerable<string> Near(){
            string project=Path.GetDirectoryName(UnityEngine.Application.dataPath.Replace('/',Path.DirectorySeparatorChar));
            var list=new List<string>{project};
            foreach(var start in new[]{project,Package}){
                string up=Path.GetDirectoryName(start);
                for(int n=0;n<4&&up!=null;n++,up=Path.GetDirectoryName(up)){list.Add(up);if(Path.GetDirectoryName(up)!=null)list.AddRange(Under(up));}
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase);
        }
        static bool HasMintfmt(string folder)=>folder!=""&&File.Exists(Path.Combine(folder,"mintfmt","container.py"))&&File.Exists(Path.Combine(folder,"mintfmt","codec.py"));
        static IEnumerable<string> Mintfmts(){
            foreach(var f in Near())foreach(var sub in new[]{Path.Combine(f,".research","mint-supplied","src"),Path.Combine(f,"src"),f})
                if(HasMintfmt(sub)){EditorPrefs.SetString("RIGS.Convert.LastMintfmt",sub);yield return sub;}
            // Found earlier by any project on this PC.
            yield return EditorPrefs.GetString("RIGS.Convert.LastMintfmt","");
            foreach(var p in Pythons())foreach(var s in Packages(p))yield return s;
        }
    }
}
