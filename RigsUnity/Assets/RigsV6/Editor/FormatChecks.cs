using System;
using System.IO;
using UnityEditor;
using UnityEngine;
namespace RigsV6.Editor
{
    public static partial class Checks
    {
        static RigsGpu.Request Inside(RigsGpu gpu,int limit,bool stereo,int i,bool inverted,bool house=false,bool singleView=false){
            var model=Matrix4x4.Scale(inverted?new Vector3(1,1,-1):new Vector3(1,-1,1));
            var position=Vector3.zero;
            var rotation=Quaternion.Euler(0,120*i,0);
            if(singleView){
                position=new Vector3(i==1?-.05f:i==2?.05f:0,0,0);
                rotation=Quaternion.Euler(0,i==1?-12:i==2?12:0,0);
            }
            if(house)PerchViewer.HouseView(i,out position,out rotation);
            var project=Matrix4x4.Perspective(house||singleView?62:90,1,.001f,10000);
            RigsGpu.View Eye(float x){
                var pose=Matrix4x4.TRS(position+rotation*Vector3.right*x,rotation,new Vector3(1,1,-1));
                return new RigsGpu.View(model,pose.inverse,GL.GetGPUProjectionMatrix(project,true),576,576);
            }
            return new RigsGpu.Request{left=Eye(stereo?-.032f:0),right=Eye(stereo?.032f:0),frame=0,limit=limit,
                width=576,height=576,instanced=stereo};
        }
        public static void FormatRelease(){
            FormatChecks();
            BuildStreamPC();
        }
        public static void FormatChecks()=>RunFormats("Formats");
        public static void ScanChecks()=>RunFormats("Motion/scans");
        static void RunFormats(string folder)
        {
            string dir="../outputs/"+folder+"/";
            bool vk=SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Vulkan;
            var api=vk?"vk":"d3d";
            Directory.CreateDirectory(dir+api);
            using var log=new StreamWriter(dir+api+".csv"){AutoFlush=true};
            log.WriteLine("id,tier,count,shCoefficients,limit,view,stereo,selected,bytes");
            var stereo=Target(true);
            var mono=Target(false);
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute");
            var surface=AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader");
            foreach(var msg in ShaderUtil.GetComputeShaderMessages(shader))
                Debug.Log($"RIGS compute {msg.severity} {msg.line} {msg.message}");
            string[] names=File.ReadAllLines(dir+"cases.txt");
            foreach(var name in names){
                if(name.Length==0)continue;
                var file=File.ReadAllBytes(dir+name+".rigs");
                foreach(bool quality in new[]{true,false}){
                    int cap=quality?200000:50000;
                    var clip=RigsClip.Decode(file,quality);
                    Require(clip.IsStatic&&clip.info.count==Math.Min(cap,clip.info.sourceCount),"tier");
                    using var gpu=new RigsGpu(clip,shader,surface,cap);
                    string tier=quality?"full":"mobile";
                    for(int i=0;i<6;i++){
                        bool both=i>=3;
                        int limit=(i==4)?cap/2:cap;
                        var inside=name=="church"||name=="haus"||name=="plaza"||name=="road"||name=="sog"||name=="packed"||name=="spz3"||name=="spz4"||name=="stadium"||name=="sh3"||name=="panorama";
                        var r=inside?Inside(gpu,limit,both,i%3,name=="road"||name=="plaza"||name.StartsWith("spz"),name=="haus",name=="panorama"):
                            CameraPair(gpu,0,limit,1,both,i%3);
                        var rt=both?stereo:mono;
                        Submit(gpu,r,rt);
                        int n=Inspect(gpu,r,out _);
                        Require(n<=clip.info.count,"count");
                        log.WriteLine($"{name},{tier},{clip.info.count},{clip.info.rest},{limit},{i%3},{both},{n},{gpu.BufferBytes}");
                        if(!both)Save(rt,0,$"../{folder}/{api}/{name}-{tier}-{i}");
                        if(i==3)for(int eye=0;eye<2;eye++)Save(rt,eye,$"../{folder}/{api}/{name}-{tier}-eye{eye}");
                    }
                    var corrupt=(byte[])file.Clone();
                    corrupt[8]^=1;
                    bool failed=false;
                    try{RigsClip.Decode(corrupt,quality);}catch(InvalidDataException){failed=true;}
                    Require(failed,"header corruption accepted");
                    int block=12+BitConverter.ToInt32(file,4)+(quality?0:(clip.info.sizes.Length>1?clip.info.sizes[0]:0));
                    corrupt[8]^=1;corrupt[block+clip.info.sizes[quality?0:clip.info.sizes.Length-1]-1]^=1;
                    failed=false;
                    try{RigsClip.Decode(corrupt,quality);}catch(InvalidDataException){failed=true;}
                    Require(failed,"tier corruption accepted");
                }
                Debug.Log("RIGS format pass "+name);
            }
            if(folder=="Formats")using(var gpu=CreateGpu(false)){
                var r=CameraPair(gpu,32,50000,1,false,2);
                Submit(gpu,r,mono);Inspect(gpu,r,out _);
                Save(mono,0,"../"+folder+"/"+api+"/animated");
            }
            stereo.Release();mono.Release();
            UnityEngine.Object.DestroyImmediate(stereo);UnityEngine.Object.DestroyImmediate(mono);
            Debug.Log("RIGS format suite passed");
        }
    }
}
