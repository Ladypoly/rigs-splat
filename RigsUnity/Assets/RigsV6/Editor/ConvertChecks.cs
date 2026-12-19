using System;
using System.IO;
using System.Linq;
using RigsV6.Convert;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6.Editor
{
    // Batch conversion. RIGS_CONVERT holds source|output|scale|sharpen|legacy rows separated by semicolons.
    public static partial class Checks
    {
        public static void ConvertFiles(){
            foreach(var row in Environment.GetEnvironmentVariable("RIGS_CONVERT").Split(';')){
                var c=row.Split('|');
                var o=ConvertWindow.FindTools(new Options{source=c[0],output=c[1]});
                if(Environment.GetEnvironmentVariable("RIGS_PYTHON") is string python)o.mintPython=o.sharpenPython=python;
                if(c.Length>2)o.scale=float.Parse(c[2],System.Globalization.CultureInfo.InvariantCulture);
                o.sharpen=c.Length>3&&c[3]=="sharpen";
                o.compact=!(c.Length>4&&c[4]=="legacy");
                var job=Converter.Start(o);
                try{job.Task.Wait();}catch(AggregateException){}
                while(job.Log.TryDequeue(out var line))Debug.Log("RIGS convert "+line);
                Require(job.Error==null,"convert "+c[0]+": "+job.Error);
                Debug.Log(FormattableString.Invariant($"RIGS converted {Path.GetFileName(c[1])} {job.Result.profile} splats={job.Result.splats} skipped={job.Result.skipped} cells={job.Result.cells} bytes={job.Result.bytes} seconds={job.Seconds:F1}"));
                using var image=job.Result.profile=="anim-1"?null:new ConvertPreview(Path.GetFullPath(c[1]));
                if(image==null)continue;
                for(int view=0;view<2;view++){
                    if(view==1)image.Inside();
                    int n=0;for(;n<2400&&image.Busy;n++)image.Step();
                    Require(!image.Busy,"preview did not settle");
                    var tex=new Texture2D(750,824,TextureFormat.RGB24,false);var old=RenderTexture.active;
                    RenderTexture.active=image.image;tex.ReadPixels(new Rect(0,0,750,824),0,0);tex.Apply();RenderTexture.active=old;
                    int lit=tex.GetPixels32().Count(p=>p.r+p.g+p.b>30);
                    string png=Path.ChangeExtension(c[1],null)+(view==0?"-outside.png":"-inside.png");
                    File.WriteAllBytes(png,tex.EncodeToPNG());UnityEngine.Object.DestroyImmediate(tex);
                    Debug.Log($"RIGS preview {png} frames={n} selected={image.Selected} lit={lit}");
                    Require(lit>5000,"preview is empty");
                }
            }
            Debug.Log("RIGS convert checks passed");
        }
        // Small synthetic files: formats, harmonics, broken rows, cancel, bad inputs. Needs no scans.
        public static void ConvertChecks(){
            string dir=Path.GetFullPath(Path.Combine("Temp","ConvertChecks"));
            if(Directory.Exists(dir))Directory.Delete(dir,true);Directory.CreateDirectory(dir);
            string Make(string name,int n,int rest,int bad=0,bool cut=false){
                string path=Path.Combine(dir,name);var rng=new System.Random(7);
                using var w=new BinaryWriter(File.Create(path));
                string head="ply\nformat binary_little_endian 1.0\nelement camera 2\nproperty float fov\nelement vertex "+n+"\n"+
                    string.Concat("f_dc_0 f_dc_1 f_dc_2 x y z opacity scale_0 scale_1 scale_2 rot_0 rot_1 rot_2 rot_3".Split(' ').Concat(Enumerable.Range(0,rest).Select(i=>"f_rest_"+i)).Select(k=>"property float "+k+"\n"))+"end_header\n";
                w.Write(System.Text.Encoding.ASCII.GetBytes(head));w.Write(1f);w.Write(2f);
                float R()=>(float)rng.NextDouble()*2-1;
                for(int i=0;i<(cut?n-5:n);i++){
                    for(int k=0;k<3;k++)w.Write(R());
                    w.Write(i<bad?float.NaN:R()*4);w.Write(R());w.Write(R()*4);w.Write(2f);
                    for(int k=0;k<3;k++)w.Write(-4+R()*.3f);
                    w.Write(1f);w.Write(R());w.Write(R());w.Write(R());
                    for(int k=0;k<rest;k++)w.Write(R()*.1f);
                }
                return path;
            }
            Converter Go(string source,string output,float scale=1){
                var job=Converter.Start(new Options{source=source,output=output,scale=scale});
                try{job.Task.Wait();}catch(AggregateException){}
                return job;
            }
            foreach(int rest in new[]{0,9,24,45,72}){
                string made=Path.Combine(dir,"small"+rest+".rigs");
                var job=Go(Make("small"+rest+".ply",60000+rest,rest,3),made);
                Require(job.Error==null&&job.Result.skipped==3&&job.Result.harmonics==Math.Min(45,rest),"static "+rest+" "+job.Error);
                foreach(bool quality in new[]{true,false}){
                    var clip=RigsClip.Decode(File.ReadAllBytes(made),quality);
                    Require(clip.info.count==(quality?59997+rest:50000),"static tier");
                }
            }
            string tiny=Path.Combine(dir,"tiny.rigs");
            Require(Go(Make("tiny.ply",10,0),tiny).Error==null&&RigsClip.Decode(File.ReadAllBytes(tiny),true).info.count==10,"tiny");
            // Low harmonics in a large scan are padded, and scale moves positions and sizes together.
            foreach(var (rest,scale) in new[]{(9,1f),(45,2.5f)}){
                string made=Path.Combine(dir,"large.rigs");
                var job=Go(Make("large.ply",760000,rest),made,scale);
                Require(job.Error==null&&job.Result.profile=="spatial-gs-1"&&job.Result.harmonics==Math.Max(24,rest),"spatial "+job.Error);
                using var src=new RangeSource("",dir,default,made);
                var clip=RigsClip.Open(null,src,true);
                Require(clip.info.sourceCount==760000&&Mathf.Abs(clip.info.radius/scale-5.6f)<.6f,"spatial header radius "+clip.info.radius);
                using var view=new ConvertPreview(made);
                for(int i=0;i<2400&&view.Busy;i++)view.Step();
                Require(!view.Busy&&view.Selected>=50000&&view.Selected<=62500,"spatial view");
            }
            void Fails(string what,string source,string output){
                var job=Go(source,output);
                Require(job.Error!=null,what+" accepted");Debug.Log("RIGS convert rejects "+what+": "+job.Error);
            }
            string target=Path.Combine(dir,"keep.rigs");File.WriteAllText(target,"earlier result");
            Fails("cut file",Make("cut.ply",5000,0,0,true),target);
            string mesh=Path.Combine(dir,"mesh.ply");File.WriteAllText(mesh,"ply\nformat binary_little_endian 1.0\nelement vertex 3\nproperty float x\nproperty float y\nproperty float z\nend_header\n"+new string(' ',36));
            Fails("mesh",mesh,target);
            string odd=Path.Combine(dir,"odd.splat");File.WriteAllBytes(odd,new byte[33]);Fails("odd splat",odd,target);
            Fails("missing",Path.Combine(dir,"none.ply"),target);
            string self=Make("self.ply",100,0);Fails("wrong output name",self,self);
            Fails("all broken",Make("broken.ply",100,0,100),target);
            // A zip is unpacked first. It may hold one splat file, in any folder.
            string Zip(string name,params (string entry,string file)[] items){
                string path=Path.Combine(dir,name);
                using var z=System.IO.Compression.ZipFile.Open(path,System.IO.Compression.ZipArchiveMode.Create);
                foreach(var (entry,file) in items)System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z,file,entry);
                return path;
            }
            string small=Path.Combine(dir,"tiny.ply"),zipped=Path.Combine(dir,"zipped.rigs");
            Require(Go(Zip("one.zip",("scan/tiny.ply",small),("scan/license.txt",mesh)),zipped).Error==null&&RigsClip.Decode(File.ReadAllBytes(zipped),true).info.count==10,"zip");
            Fails("zip with two scans",Zip("two.zip",("a.ply",small),("b.ply",self)),target);
            Fails("zip without a scan",Zip("none.zip",("readme.txt",mesh)),target);
            Fails("zip with a path outside",Zip("slip.zip",("../out.ply",small)),target);
            Require(Directory.GetFiles(dir,"out.ply",SearchOption.AllDirectories).Length==0,"a zip wrote outside its folder");
            var big=Converter.Start(new Options{source=Path.Combine(dir,"large.ply"),output=target});
            while(big.Progress==0&&!big.Done)System.Threading.Thread.Sleep(1);
            big.Cancel();try{big.Task.Wait();}catch(AggregateException){}
            Require(big.Cancelled&&big.Error==null&&big.Result==null,"cancel "+big.Error);
            Require(File.ReadAllText(target)=="earlier result","a failed conversion replaced the old file");
            Require(Directory.GetDirectories(dir).Length==0,"leftover work folder");
            Directory.Delete(dir,true);
            Debug.Log("RIGS convert checks passed");
        }
    }
}
