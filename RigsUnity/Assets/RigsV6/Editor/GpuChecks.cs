using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEditor;

namespace RigsV6.Editor
{
    public static partial class Checks
    {
        static void Require(bool ok,string message){if(!ok)throw new Exception("RIGS "+message);}
        static RigsGpu CreateGpu(bool dense=true)
        {
            var clip=RigsClip.Decode(File.ReadAllBytes(Sample),dense);
            return new RigsGpu(clip,AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute"),
                AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader"),dense?200000:50000);
        }
        static readonly float[] az={19,-69,137},el={8,38,-9};
        static RigsGpu.Request CameraPair(RigsGpu gpu,int frame,int limit,float zoom,bool stereo,int camera=0,float orbit=0)
        {
            const int size=576;
            var model=RigsGpu.Model(gpu.clip,Matrix4x4.identity);
            float a=(az[camera]+orbit)*Mathf.Deg2Rad,b=el[camera]*Mathf.Deg2Rad;
            var pos=15.55f*new Vector3(Mathf.Sin(a)*Mathf.Cos(b),Mathf.Sin(b),-Mathf.Cos(a)*Mathf.Cos(b));
            var rotation=Quaternion.LookRotation(-pos,Vector3.up);
            var project=Matrix4x4.Perspective(2*Mathf.Atan(Mathf.Tan(24.5f*Mathf.Deg2Rad)/zoom)*Mathf.Rad2Deg,1,.05f,100);
            RigsGpu.View Eye(float shift)
            {
                var view=Matrix4x4.TRS(pos+rotation*Vector3.right*shift,rotation,new Vector3(1,1,-1)).inverse;
                var p=project;p.m02=-shift*.02f;
                return new RigsGpu.View(model,view,GL.GetGPUProjectionMatrix(p,true),size,size);
            }
            return new RigsGpu.Request{left=Eye(stereo?-.3f:0),right=Eye(stereo?.3f:0),frame=frame,limit=limit,
                width=size,height=size,instanced=stereo};
        }
        static RenderTexture Target(bool stereo)
        {
            var rt=new RenderTexture(576,576,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default){
                dimension=stereo?TextureDimension.Tex2DArray:TextureDimension.Tex2D,volumeDepth=stereo?2:1,antiAliasing=1};
            rt.Create();return rt;
        }
        static void Save(RenderTexture rt,int slice,string name)
        {
            var before=RenderTexture.active;
            Graphics.SetRenderTarget(rt,0,CubemapFace.Unknown,slice);
            var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
            tex.Apply();File.WriteAllBytes(Out+name+".png",tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            RenderTexture.active=before;
        }
        static void Submit(RigsGpu gpu,RigsGpu.Request r,RenderTexture rt,bool coverage=false)
        {
            using var cmd=new CommandBuffer{name="Rigs PC validation"};
            gpu.Prepare(CommandBufferHelpers.GetComputeCommandBuffer(cmd),r);
            cmd.SetRenderTarget(rt,0,CubemapFace.Unknown,-1);
            cmd.ClearRenderTarget(true,true,coverage?Color.clear:Color.black);
            if(r.instanced)cmd.EnableShaderKeyword("STEREO_INSTANCING_ON");
            gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),r);
            if(r.instanced){cmd.DisableShaderKeyword("STEREO_INSTANCING_ON");cmd.SetInstanceMultiplier(1);}
            Graphics.ExecuteCommandBuffer(cmd);
        }
        static int Inspect(RigsGpu gpu,RigsGpu.Request r,out int refined,bool sort=true)
        {
            uint[] args=new uint[4];gpu.args.GetData(args);
            int copies=r.instanced?2:1,n=(int)args[1]/copies;
            Require(args[0]==6&&args[1]==n*copies&&n>0&&n<=r.limit,"bad args "+string.Join(",",args));
            var cut=new uint[4*gpu.clip.Groups];gpu.cut.GetData(cut);
            refined=0;uint offset=0;
            for(int i=0;i<cut.Length;i+=4){
                Require(cut[i+3]==offset&&cut[i+1]<=5&&cut[i+2]<=128,"invalid cluster prefix");
                offset+=cut[i+2];if(cut[i+1]==5)refined++;
            }
            Require(offset==n,"budget mismatch");
            if(sort){
                var order=new uint[2*gpu.capacity];gpu.sorted.GetData(order);
                var seen=new bool[n];
                for(int i=0;i<n;i++){
                    var id=order[2*i+1];
                    if(id>=n||seen[id])throw new Exception($"bad permutation at {i}/{n} id {id}, key {order[i*2]}, frame {r.frame}, budget {r.limit}");
                    seen[id]=true;
                    if(i>0)Require(order[2*i]>order[2*i-2]||(order[2*i]==order[2*i-2]&&id>order[2*i-1]),"bad sort");
                }
            }
            return n;
        }
        public static void Smoke()
        {
            Debug.Log("RIGS GPU "+SystemInfo.graphicsDeviceName);
            using var gpu=CreateGpu();
            foreach(bool stereo in new[]{false,true}){
                var rt=Target(stereo);
                var r=CameraPair(gpu,32,stereo?50000:200000,2,stereo);
                Submit(gpu,r,rt);
                Save(rt,0,stereo?"left":"mono");
                if(stereo)Save(rt,1,"right");
                int n=Inspect(gpu,r,out int fine);
                Debug.Log($"RIGS stereo {stereo} selected {n} refined {fine}");
                rt.Release();UnityEngine.Object.DestroyImmediate(rt);
            }
        }
        public static void Stereo()
        {
            string api=SystemInfo.graphicsDeviceType.ToString();
            Debug.Log("RIGS backend "+api+" "+SystemInfo.graphicsDeviceName);
            using var gpu=CreateGpu(false);
            var pair=Target(true);
            var single=Target(false);
            var r=CameraPair(gpu,32,50000,2,true);
            Submit(gpu,r,pair);
            int n=Inspect(gpu,r,out _);
            for(int i=0;i<2;i++){
                Save(pair,i,api+"-pair-"+i);
                var eye=r;
                eye.instanced=false;
                // Preserve both frusta and the shared sort. Only change the draw matrix.
                using var cmd=new CommandBuffer();
                gpu.Prepare(CommandBufferHelpers.GetComputeCommandBuffer(cmd),eye);
                cmd.SetRenderTarget(single);
                cmd.ClearRenderTarget(true,true,Color.black);
                if(i==1)eye.left=eye.right;
                gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),eye);
                Graphics.ExecuteCommandBuffer(cmd);
                Require(Inspect(gpu,eye,out _)==n,"eye count mismatch");
                Save(single,0,api+"-single-"+i);
            }
            pair.Release();single.Release();
            UnityEngine.Object.DestroyImmediate(pair);UnityEngine.Object.DestroyImmediate(single);
            Debug.Log("RIGS stereo reference count "+n);
        }
    }
}
