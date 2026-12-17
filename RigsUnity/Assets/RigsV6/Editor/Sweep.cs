using System;
using System.IO;
using UnityEngine;

namespace RigsV6.Editor
{
    public static partial class Checks
    {
        public static void Sweep()
        {
            Directory.CreateDirectory(Out);
            Validate();
            Stereo();
            Directory.CreateDirectory(Out+"quality");Directory.CreateDirectory(Out+"mobile");
            var rt=Target(true);
            var mono=Target(false);
            bool vk=SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Vulkan;
            using var log=new StreamWriter(Out+(vk?"vulkan.csv":"sweep.csv"));
            log.WriteLine("profile,frame,limit,zoom,selected,fine");
            int[] frames={1,6,13,19,26,32,36,43,50,56,63,71};
            foreach(bool dense in new[]{true,false}){
                using var gpu=CreateGpu(dense);
                string name=dense?"quality":"mobile";
                foreach(int limit in dense?new[]{100000,200000}:new[]{25000,50000}){
                    int peak=0,fineMax=0;
                    for(int i=0;i<72;i++){
                        float zoom=1+3f*Mathf.Pow(Mathf.Sin(i*Mathf.PI/36),2);
                        var r=CameraPair(gpu,i,limit,zoom,true,0,i*5);
                        Submit(gpu,r,rt);
                        int n=Inspect(gpu,r,out int fine);
                        peak=Math.Max(n,peak);fineMax=Math.Max(fine,fineMax);
                        log.WriteLine(FormattableString.Invariant($"{name},{i},{limit},{zoom:F3},{n},{fine}"));
                        if(!vk&&i==32&&limit==50000){Save(rt,0,"orbit-L");Save(rt,1,"orbit-R");}
                    }
                    Require(!dense?fineMax==0:limit!=200000||fineMax>0,"tier check");
                    Debug.Log($"RIGS {name} {limit} peak {peak}, max fine {fineMax}");
                }
                if(vk)continue;
                foreach(int z in new[]{1,2,4})foreach(int i in frames)for(int j=0;j<3;j++){
                    var r=CameraPair(gpu,i,dense?200000:50000,z,false,j);
                    Submit(gpu,r,mono);
                    Inspect(gpu,r,out _,false);
                    Save(mono,0,$"{name}/{z}_{i}_{j}");
                }
            }
            rt.Release();mono.Release();
            UnityEngine.Object.DestroyImmediate(rt);UnityEngine.Object.DestroyImmediate(mono);
            Debug.Log("RIGS sweep complete");
        }
    }
}
