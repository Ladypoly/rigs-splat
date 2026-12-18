using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace RigsV6.Editor
{
    public static partial class Checks
    {
        public static void MenuAll(){BrandMenu();PriorityMenu();}
        // Draw the headset menu flat and as one Quest 2 eye sees it. Needs no scans.
        public static void BrandMenu(){
            const string dir="../outputs/AltVR/";
            const BindingFlags hidden=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
            CheckPointer();
            Directory.CreateDirectory(dir);
            Require(AltTheme.Text().name.StartsWith("Varela"),"menu text font");
            Debug.Log($"RIGS brand label={AltTheme.Label().name} logo={(AltTheme.Logo()?"supplied":"none")}");
            var host=new GameObject("Brand menu");host.SetActive(false);
            GameObject panel=null;
            try{
                var player=host.AddComponent<RigsPlayer>();
                host.AddComponent<Camera>();
                var viewer=host.AddComponent<PerchViewer>();viewer.player=player;
                var menu=host.AddComponent<HausMenu>();
                object Field(string name)=>typeof(HausMenu).GetField(name,hidden).GetValue(menu);
                void Put(string name,object value)=>typeof(HausMenu).GetField(name,hidden).SetValue(menu,value);
                void Call(string name,params object[] args)=>typeof(HausMenu).GetMethod(name,hidden).Invoke(menu,args);
                menu.Init(viewer);Call("Toggle",true);
                panel=(GameObject)Field("root");
                void Shot(string name,int w,int h,Matrix4x4 view,Matrix4x4 projection){
                    var rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32);rt.Create();
                    using var cmd=new CommandBuffer();
                    cmd.SetRenderTarget(rt);cmd.ClearRenderTarget(true,true,new Color32(0x3B,0x2A,0x6D,255));
                    cmd.SetViewProjectionMatrices(view,projection);
                    cmd.DrawMesh((Mesh)Field("mesh"),Matrix4x4.identity,(Material)Field("mat"));
                    Graphics.ExecuteCommandBuffer(cmd);
                    var old=RenderTexture.active;RenderTexture.active=rt;
                    var image=new Texture2D(w,h,TextureFormat.RGB24,false);
                    image.ReadPixels(new Rect(0,0,w,h),0,0);image.Apply();
                    File.WriteAllBytes(dir+name+".png",image.EncodeToPNG());
                    RenderTexture.active=old;Object.DestroyImmediate(image);
                    rt.Release();Object.DestroyImmediate(rt);
                }
                void State(string name,int line,int hover){
                    Put("line",line);Put("hover",hover);Call("Paint");
                    Shot(name,1296,1032,Matrix4x4.Translate(Vector3.back*5),Matrix4x4.Ortho(-432,432,-344,344,.1f,10));
                    // The panel opens 1.03 m ahead at 1.25 mm per unit.
                    var eye=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Translate(Vector3.forward*1.03f)*Matrix4x4.Scale(Vector3.one*.00125f);
                    Shot(name+"-eye",750,824,eye,Matrix4x4.Perspective(90,750f/824,.01f,100));
                }
                State("scene",0,-1);State("arrow",3,7);State("detail",4,8);
                Put("link",3);State("network",1,3);
                // Each setting applies by itself. Loads wait for a pause and the menu stays open.
                float Due()=>(float)Field("due");
                Put("link",1);Put("stream",true);Put("line",0);Put("sceneIndex",0);
                Call("Adjust",1);Call("Adjust",1);
                Require(Due()>0&&player.Test!=HausMenu.Scenes[2],"scene loads before the pause");
                Call("Apply");
                Require(Due()==0&&player.Test==HausMenu.Scenes[2]&&player.Streaming&&player.MenuOpen,"scene applies and menu stays open");
                Put("line",3);Call("Adjust",1);Call("Adjust",-1);
                Require(Due()==0,"stepping back cancels the load");
                Put("line",2);float scale=menu.Scale;Call("Adjust",1);
                Require(menu.Scale>scale&&Due()==0,"scale applies at once");
                Put("line",3);Call("Adjust",1);Call("Toggle",false);
                Require(player.Fidelity==1&&!player.MenuOpen,"closing keeps the last change");
                Debug.Log("RIGS brand menu passed");
            }finally{
                if(panel)Object.DestroyImmediate(panel);
                Object.DestroyImmediate(host);
            }
        }
    }
}
