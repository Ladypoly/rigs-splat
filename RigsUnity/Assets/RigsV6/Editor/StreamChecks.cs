using System;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEditor;

namespace RigsV6.Editor
{
    public static partial class Checks
    {
        public static void StreamChecks()
        {
            const string dir="../outputs/UnityStream/";
            bool vk=SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Vulkan;
            Directory.CreateDirectory(dir);
            using var log=new StreamWriter(dir+(vk?"vk.csv":"cuts.csv")){AutoFlush=true};
            log.WriteLine("profile,frame,limit,zoom,selected,fine,resident,loads,evictions,bytes");
            using var mem=new StreamWriter(dir+(vk?"vkMemory.csv":"memory.csv")){AutoFlush=true};
            mem.WriteLine("profile,baselineCpu,baselineGpu,cachePeak,streamGpu,startup,bytes,requests,hits,slots,loads,evictions");
            var stereo=Target(true);
            var mono=Target(false);
            foreach(bool dense in new[]{false,true}){
                long cpu=0,bytes;
                string name=dense?"quality":"mobile";
                Directory.CreateDirectory(dir+name);
                using(var eager=CreateGpu(dense)){
                    bytes=eager.BufferBytes;
                    foreach(var p in eager.clip.poses)cpu+=p.Length*4;
                    foreach(var b in eager.clip.bounds)cpu+=b.Length*16;
                }
                using var net=new RigsStream("http://127.0.0.1:8797/scene.rigs",Application.temporaryCachePath,dense,160);
                void Wait(Func<bool> done){
                    var clock=System.Diagnostics.Stopwatch.StartNew();
                    while(!done()){
                        if(net.failure!=null)throw net.failure;
                        if(clock.ElapsedMilliseconds>30000)throw new TimeoutException("Page timeout "+net.Current+" missing "+net.Missing);
                        Thread.Sleep(1);
                    }
                }
                Wait(()=>net.ready);
                Debug.Log($"RIGS {name} startup {net.InitialBytes}");
                int cap=dense?200000:50000;
                using var gpu=new RigsGpu(net.clip,AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute"),
                    AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader"),cap,net.Slots);
                uint[] cut=new uint[4*net.clip.Groups];
                void Draw(int i,int limit,float z,int camera,bool both,bool cold=false){
                    Wait(()=>net.Show(i));
                    var r=CameraPair(gpu,i,limit,z,both,camera,both?i*5:0);
                    var rt=both?stereo:mono;
                    Submit(gpu,r,rt);
                    Inspect(gpu,r,out _,false);
                    if(cold)Save(rt,0,"../UnityStream/first");
                    if(dense){
                        gpu.cut.GetData(cut);net.Plan(cut);
                        Wait(()=>{net.Upload(gpu);return net.Missing==0;});
                        Submit(gpu,r,rt);
                    }
                    int n=Inspect(gpu,r,out int fine,both);
                    Require(net.Resident<=net.Slots,"page overflow");
                    if(both)log.WriteLine(FormattableString.Invariant($"{name},{i},{limit},{z:F3},{n},{fine},{net.Resident},{net.Loads},{net.Evictions},{net.Source.Bytes}"));
                    else Save(mono,0,$"../UnityStream/{name}/{z}_{i}_{camera}");
                }
                if(dense&&!vk)Draw(32,cap,4,0,false,true);
                foreach(int limit in dense?new[]{100000,200000}:new[]{25000,50000})
                    for(int i=0;i<72;i++)Draw(i,limit,1+3f*Mathf.Pow(Mathf.Sin(i*Mathf.PI/36),2),0,true);
                if(!vk)foreach(int z in new[]{1,2,4})foreach(int i in new[]{1,6,13,19,26,32,36,43,50,56,63,71})
                    for(int j=0;j<3;j++)Draw(i,cap,z,j,false);
                long total=net.Source.Bytes;
                for(int i=0;i<72;i++)Wait(()=>net.Show(i));
                Require(net.Source.Bytes==total,"unexpected loop download");
                mem.WriteLine($"{name},{cpu},{bytes},{net.PeakBytes},{gpu.BufferBytes},{net.InitialBytes},{total},{net.Source.Requests},{net.Source.Hits},{net.Slots},{net.Loads},{net.Evictions}");
                Debug.Log($"RIGS stream checked {name} {total} bytes, {net.Evictions} evictions");
            }
            stereo.Release();mono.Release();
            UnityEngine.Object.DestroyImmediate(stereo);UnityEngine.Object.DestroyImmediate(mono);
        }
    }
}
