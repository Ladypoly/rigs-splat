#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;
namespace RigsV6
{
    // Only installed by the standalone PC test switch. No headset or XR loader.
    public sealed class PcVerification : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartTest(){
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-rigsTest")>=0)
                Camera.main.gameObject.AddComponent<PcVerification>();
        }
        RigsTestHarness player;
        RenderTexture target;
        int progress;
        double start;
        void Start(){
            player=GetComponent<PerchViewer>().player;
            player.playing=false;
            target=new RenderTexture(960,720,24);
            GetComponent<Camera>().targetTexture=target;
            QualitySettings.vSyncCount=0;
        }
        void Update(){
            if(Time.realtimeSinceStartup>100){Debug.LogError("RIGS test timeout");Application.Quit(1);return;}
            if(!player.Ready)return;
            if(player.gpu.clip.IsStatic){
                if(Application.isBatchMode)GetComponent<Camera>().Render();
                if(++progress<(player.Residency?90:12))return;
                if(player.Residency){
                    var cache=player.gpu.clip.spatial;
                    Debug.Log($"RIGS residency live pages={cache?.Loads} target={cache?.TierBudget} selected={cache?.Selected}");
                    if(cache==null||cache.Loads==0||!cache.Adaptive||player.gpu.capacity!=cache.Most||cache.Selected>cache.Capacity){
                        Application.Quit(4);return;
                    }
                }
                var args=new uint[4];player.gpu.args.GetData(args);
                Debug.Log($"RIGS static selected={args[1]} capacity={player.gpu.capacity} bytes={player.NetworkBytes}");
                Application.Quit(args[0]==6&&args[1]>0&&args[1]<=player.gpu.capacity?0:3);return;
            }
            int frame=(progress+62)%72;
            player.frame=frame;
            if(player.network!=null&&!player.network.Show(frame))return;
            if(progress==154 && player.network!=null && player.network.Slots>0 && player.ResidentPages==0){
                if(Application.isBatchMode)GetComponent<Camera>().Render();
                return;
            }
            if(progress==10 || progress==82 || progress==154){
                if(progress!=10){
                    var data=new uint[4];player.gpu.args.GetData(data);
                    var sec=Time.realtimeSinceStartupAsDouble-start;
                    Debug.Log($"RIGS PC URP {player.visibleBudget} final instances {data[1]} 72 poses elapsed {sec:F4} s");
                    if(data[0]!=6||data[1]<100||data[1]>player.visibleBudget){Application.Quit(2);return;}
                    Debug.Log($"RIGS resident pages {player.ResidentPages} transferred {player.NetworkBytes} gpu {player.gpu.BufferBytes} alloc {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()}");
                    var old=RenderTexture.active;RenderTexture.active=target;
                    var tex=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
                    tex.ReadPixels(new Rect(0,0,target.width,target.height),0,0);tex.Apply();
                    File.WriteAllBytes(Path.Combine(Application.dataPath,"..","capture-"+player.visibleBudget+".png"),tex.EncodeToPNG());
                    Destroy(tex);RenderTexture.active=old;
                }
                if(progress==154){Application.Quit(0);return;}
                player.visibleBudget=progress==10?50000:player.gpu.capacity;
                if(progress==82 && player.network!=null && player.network.Slots>0)GetComponent<Camera>().fieldOfView=11;
                start=Time.realtimeSinceStartupAsDouble;
            }
            // Standalone batch mode skips automatic camera rendering.
            if(Application.isBatchMode)GetComponent<Camera>().Render();
            progress++;
        }
    }
}
#endif
