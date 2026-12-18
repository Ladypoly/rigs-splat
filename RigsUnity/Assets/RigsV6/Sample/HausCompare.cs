using System;
using System.IO;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6
{
    // Fixed monocular render targets make the same views measurable on either device.
    // The test modes use the shipped compute kernels and materials, separate from the live XR camera.
    internal sealed class HausCompare : MonoBehaviour
    {
        RigsTestHarness player;
        string mode,folder;
        const int Size=576;
        public static string Mode(string key="hausTest"){
#if UNITY_ANDROID && !UNITY_EDITOR
            using var unity=new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity=unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var intent=activity.Call<AndroidJavaObject>("getIntent");
            return intent.Call<string>("getStringExtra",key);
#else
            var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"-"+key);
            return i>=0&&i+1<args.Length?args[i+1]:null;
#endif
        }
        public void Init(RigsTestHarness p,string test){
            player=p;mode=test;
            folder=Application.persistentDataPath;
#if UNITY_STANDALONE_WIN
            folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../outputs/Spatial/pc"));
#endif
            Directory.CreateDirectory(folder);
            Application.runInBackground=true;
        }
        public static RigsGpu.Request View(int camera,int limit,float yaw=0){
            PerchViewer.HouseView(camera,out var pos,out var rotation);
            rotation*=Quaternion.AngleAxis(yaw,Vector3.up);
            var view=Matrix4x4.TRS(pos,rotation,new Vector3(1,1,-1)).inverse;
            var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(62,1,.001f,10000),true);
            var eye=new RigsGpu.View(Matrix4x4.Scale(new Vector3(1,-1,1)),view,projection,Size,Size);
            return new RigsGpu.Request{left=eye,right=eye,width=Size,height=Size,limit=limit};
        }
#if UNITY_STANDALONE_WIN
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();
        [System.Runtime.InteropServices.DllImport("psapi.dll")]
        static extern bool GetProcessMemoryInfo(IntPtr process, [System.Runtime.InteropServices.Out] byte[] info, int bytes);
#endif
        static long Memory(){
#if UNITY_ANDROID && !UNITY_EDITOR
            using var debug=new AndroidJavaClass("android.os.Debug");
            return debug.CallStatic<long>("getPss")*1024;
#else
#if UNITY_STANDALONE_WIN
            var counters=new byte[IntPtr.Size*8+8];
            if(!GetProcessMemoryInfo(GetCurrentProcess(),counters,counters.Length))throw new IOException("Cannot read working set");
            return IntPtr.Size==8?BitConverter.ToInt64(counters,16):BitConverter.ToUInt32(counters,12);
#else
            return 0;
#endif
#endif
        }
        IEnumerator Start(){
            while(!player.Ready)yield return null;
            var gpu=player.gpu;
            var page=gpu.clip.spatial;
            var rt=new RenderTexture(Size,Size,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default);
            rt.Create();
            var tex=new Texture2D(Size,Size,TextureFormat.RGB24,false);
            var args=new uint[4];
            using var cmd=new CommandBuffer{name="Haus benchmark"};
            string log=Path.Combine(folder,mode+".csv");
            bool sweep=mode.StartsWith("sweep");
            File.WriteAllText(log,sweep?"i,yaw,selected,drawn,loads,evictions,entered,exited,switches,blends,missing\n":"view,budget,selected,originals,gpu,process,bytes,loads,evictions,resident,queuePeak,ms\n");
            for(int j=0;j<(sweep?49:4);j++){
                float yaw=(j-24)*.375f;
                var r=sweep?View(0,50000,yaw):View(j%3,mode=="fast"||mode=="focus"||mode=="still"?50000:gpu.capacity);
                double start=Time.realtimeSinceStartupAsDouble;
                if(sweep){
                    page.NoGpuCull=mode=="sweepLock";
                    page.ReplayTime=j/72f;
                    if(j==0)page.Plan(r);
                    else if(mode!="sweepLock"&&mode!="sweepHold"){
                        page.FreezeFrustum=mode=="sweepCells";
                        page.Observe(r);
                    }
                }else page?.Plan(r);
                page?.Publish(gpu);
                void Draw(){
                    cmd.Clear();
                    gpu.Prepare(CommandBufferHelpers.GetComputeCommandBuffer(cmd),r);
                    cmd.SetRenderTarget(rt);cmd.ClearRenderTarget(true,true,Color.black);
                    gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),r);
                    Graphics.ExecuteCommandBuffer(cmd);
                }
                void Capture(string name){
                    var old=RenderTexture.active;RenderTexture.active=rt;
                    tex.ReadPixels(new Rect(0,0,Size,Size),0,0);tex.Apply();
                    RenderTexture.active=old;
                    File.WriteAllBytes(Path.Combine(folder,name+".png"),tex.EncodeToPNG());
                }
                if(sweep){
                    if(j==0){
                        while(page.Missing>0)yield return null;
                        page.ReplayTime=.25f;page.Publish(gpu);page.ReplayTime=0;
                    }
                    Draw();gpu.args.GetData(args);
                    if(args[1]==0||args[1]>200000)throw new Exception("Invalid sweep count");
                    Capture(mode+j);
                    File.AppendAllText(log,FormattableString.Invariant($"{j},{yaw},{page.Selected},{args[1]},{page.Loads},{page.Evictions},{page.Entered},{page.Exited},{page.Switches},{page.Blends},{page.Missing}\n"));
                    continue;
                }
                Draw();
                if(j==0&&page!=null)Capture(mode=="focus"?"cold-focus":"cold");
                while(page!=null&&page.Missing>0){
                    if(Time.realtimeSinceStartupAsDouble-start>120)throw new TimeoutException("Haus detail "+page.Missing);
                    yield return null;
                }
                if(gpu.Motion){yield return new WaitForSecondsRealtime(.14f);page.Publish(gpu);}
                var ms=(int)((Time.realtimeSinceStartupAsDouble-start)*1000);
                for(int n=0;n<10;n++){Draw();yield return null;}
                gpu.args.GetData(args);
                if(args[0]!=6||args[1]==0||args[1]>r.limit)throw new Exception("Invalid Haus indirect count "+args[1]);
                Capture(mode+j);
                GC.Collect();yield return null;
                long memory=Memory();
                string row=$"{j},{r.limit},{args[1]},{page?.Original??0},{gpu.BufferBytes},{memory},{player.NetworkBytes},{page?.Loads??0},{page?.Evictions??0},{page?.Resident??0},{page?.QueuePeak??0},{ms}";
                File.AppendAllText(log,row+"\n");
                Debug.Log("HAUS "+mode+" "+row);
            }
            rt.Release();Destroy(rt);Destroy(tex);
            Debug.Log("HAUS complete "+mode);
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            Application.Quit();
#endif
        }
    }
}
