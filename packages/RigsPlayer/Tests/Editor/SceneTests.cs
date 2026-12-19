using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace RigsV6.Tests
{
    // Several players in one list: the same picture as alone, the right order, and the budget.
    public sealed class SceneTests
    {
        const int Size=GpuFixture.Size;
        readonly List<RigsPlayer> players=new List<RigsPlayer>();
        readonly List<IDisposable> open=new List<IDisposable>();
        RigsScene.View view;
        [SetUp] public void Open(){GpuFixture.RequireCompute();RigsScene.Shared=true;view=new RigsScene.View();}
        [TearDown] public void Close(){
            foreach(var p in players){RigsPlayer.Active.Remove(p);p.gpu.Dispose();p.gpu=null;UnityEngine.Object.DestroyImmediate(p.gameObject);}
            foreach(var d in open)d.Dispose();
            players.Clear();open.Clear();
            RigsScene.Trim();RigsScene.Shared=false;RigsScene.Budget=0;RigsScene.View.Density=1;
        }
        RigsPlayer Add(RigsClip clip,Vector3 position,float scale=1){
            var p=new GameObject("RIGS scene test").AddComponent<RigsPlayer>();
            p.transform.position=position;p.transform.localScale=Vector3.one*scale;
            p.gpu=GpuFixture.Create(clip);
            if(clip.animated!=null)while(!clip.animated.Show(0)){clip.animated.ReadNext((RangeSource)open[open.Count-1]);clip.animated.Upload();}
            players.Add(p);RigsPlayer.Active.Add(p);
            return p;
        }
        RigsClip Streamed(byte[] archive){
            var source=new RangeSource(archive,default);open.Add(source);
            var clip=RigsClip.Open(null,source,false);
            if(clip.spatial!=null)RigsPlayer.DefaultSpatial(clip.spatial);
            return clip;
        }
        static RigsGpu.Request View(RigsPlayer p,bool stereo,float distance,float shift=0){
            var model=RigsGpu.Model(p.gpu.clip,p.transform.localToWorldMatrix);
            var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(50,1,.05f,1000),true);
            RigsGpu.View Eye(float x)=>new RigsGpu.View(model,Matrix4x4.TRS(new Vector3(x+shift,0,-distance),Quaternion.identity,new Vector3(1,1,-1)).inverse,projection,Size,Size);
            return new RigsGpu.Request{left=Eye(stereo?-.3f:0),right=Eye(stereo?.3f:0),limit=p.Limit,width=Size,height=Size,instanced=stereo};
        }
        void Draw(RenderTexture rt,bool stereo,float distance,float shift=0){
            // The scene takes its buffers from the first view that asks.
            view=RigsScene.For(Camera())??throw new InvalidOperationException("No scene");
            view.Begin();
            foreach(var p in RigsPlayer.Active)view.Add(p,View(p,stereo,distance,shift),RigsGpu.Model(p.gpu.clip,p.transform.localToWorldMatrix));
            bool any=view.Plan();
            using var cmd=new CommandBuffer{name="RIGS scene test"};
            if(any)view.Prepare(CommandBufferHelpers.GetComputeCommandBuffer(cmd));
            cmd.SetRenderTarget(rt,0,CubemapFace.Unknown,-1);cmd.ClearRenderTarget(true,true,Color.black);
            if(stereo)cmd.EnableShaderKeyword("STEREO_INSTANCING_ON");
            if(any)view.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),false);
            if(stereo){cmd.DisableShaderKeyword("STEREO_INSTANCING_ON");cmd.SetInstanceMultiplier(1);}
            Graphics.ExecuteCommandBuffer(cmd);
        }
        // Saving resets the plain numbers of materials that are not assets.
        [Test] public void SavingTheProjectKeepsThePicture(){
            const string path="Assets/rigs-save-test.asset";
            Add(Still(),Vector3.left*3);Add(Still(),Vector3.right*3);
            var rt=GpuFixture.Target(false);var asset=new Mesh();
            try{
                UnityEditor.AssetDatabase.CreateAsset(asset,path);
                Draw(rt,false,15);int before=GpuFixture.Lit(rt);Assert.Greater(before,500);
                UnityEditor.EditorUtility.SetDirty(asset);UnityEditor.AssetDatabase.SaveAssets();
                Draw(rt,false,15);Assert.AreEqual(before,GpuFixture.Lit(rt),.02*before);
            }finally{UnityEditor.AssetDatabase.DeleteAsset(path);GpuFixture.Release(rt);}
        }
        Camera camera;
        Camera Camera(){
            if(camera)return camera;
            var host=new GameObject("RIGS scene camera");open.Add(new Remove(host));
            return camera=host.AddComponent<Camera>();
        }
        sealed class Remove : IDisposable{readonly GameObject o;public Remove(GameObject x){o=x;}public void Dispose()=>UnityEngine.Object.DestroyImmediate(o);}
        static Color32[] Read(RenderTexture rt,int slice){
            var before=RenderTexture.active;
            Graphics.SetRenderTarget(rt,0,CubemapFace.Unknown,slice);
            var image=new Texture2D(Size,Size,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,Size,Size),0,0);
            RenderTexture.active=before;
            var pixels=image.GetPixels32();UnityEngine.Object.DestroyImmediate(image);
            return pixels;
        }
        // Splats in the list. Checks that their keys ascend and that every row occurs once.
        static int Inspect(int copies=1){
            var s=RigsScene.Current;var args=new uint[5];s.args.GetData(args);
            int n=(int)args[0]/6;Assert.AreEqual(copies,(int)args[1]);
            var order=new uint[2*s.sorted.count];s.sorted.GetData(order);
            var seen=new bool[n];int bad=0;
            for(int i=0;i<n;i++){
                uint row=order[2*i+1]&0xffffff;
                if(row>=n||seen[row]){bad++;continue;}
                seen[row]=true;
                if(i>0&&order[2*i]<order[2*i-2])bad++;
            }
            Assert.AreEqual(0,bad,"Wrong scene order");
            return n;
        }
        static RigsClip Still(int n=20000,bool dense=false)=>RigsClip.Decode(TestArchives.Static(n,24),dense);

        [Test] public void APlayerLooksTheSameAsAlone([Values("still","fine","spatial","frames","curves","surface")] string kind,[Values(false,true)] bool stereo){
            RigsScene.View.Density=1000;RigsScene.Budget=2000000;
            var clip=kind=="still"?Still(60000):kind=="fine"?Still(60000,true):kind=="surface"?RigsClip.Decode(TestArchives.Surface(),false):
                Streamed(kind=="spatial"?TestArchives.SharedSpatial:kind=="frames"?TestArchives.Frames():TestArchives.Curves());
            float scale=clip.Movie?.8f:1;
            var p=Add(clip,Vector3.zero,scale);Add(Still(),Vector3.back*500);
            var alone=GpuFixture.Target(stereo);var together=GpuFixture.Target(stereo);
            var request=View(p,stereo,15);
            if(clip.spatial!=null)for(int i=0;i<3;i++){
                clip.spatial.ReplayTime=i+1;clip.spatial.Observe(request);clip.spatial.Publish(p.gpu);
            }
            GpuFixture.Draw(p.gpu,request,alone);
            int n=GpuFixture.Inspect(p.gpu,request);
            Draw(together,stereo,15);
            Assert.AreEqual(n,Inspect(stereo?2:1));
            for(int eye=0;eye<(stereo?2:1);eye++){
                var a=Read(alone,eye);var b=Read(together,eye);
                long sum=0;int lit=0,worst=0;
                for(int i=0;i<a.Length;i++){
                    int d=Mathf.Max(Mathf.Abs(a[i].r-b[i].r),Mathf.Abs(a[i].g-b[i].g),Mathf.Abs(a[i].b-b[i].b));
                    if(a[i].r+a[i].g+a[i].b>60){lit++;sum+=d;}
                    worst=Mathf.Max(worst,d);
                }
                Assert.Greater(lit,500);
                Debug.Log($"RIGS {kind} eye {eye}: mean difference {sum/(float)lit:F2}, largest {worst}, {n} splats");
                Assert.Less(sum/(float)lit,kind=="surface"?4:1.5f);
            }
            GpuFixture.Release(alone);GpuFixture.Release(together);
        }
        [Test] public void OverlappingPlayersShareOneOrder([Values(false,true)] bool stereo){
            var a=Add(Still(),Vector3.left*2);var b=Add(Still(),Vector3.right*2,.5f);
            var rt=GpuFixture.Target(stereo);
            Draw(rt,stereo,20);Inspect(stereo?2:1);
            // Both players must be mixed in the list, not one after the other.
            var order=new uint[2*RigsScene.Current.sorted.count];RigsScene.Current.sorted.GetData(order);
            var args=new uint[5];RigsScene.Current.args.GetData(args);
            int changes=0;
            for(int i=1;i<args[0]/6;i++)if(order[2*i+1]>>24!=order[2*i-1]>>24)changes++;
            Assert.Greater(changes,1000);
            GpuFixture.Release(rt);
        }
        [Test] public void ManyPlayersKeepTheBudget([Values(5000,20000,62500)] int budget){
            RigsScene.Budget=budget;
            for(int i=0;i<20;i++)Add(Still(),new Vector3(i%5*4-8,i/5*4-6,i),.35f);
            players[7].Importance=4;
            var rt=GpuFixture.Target(false);
            Draw(rt,false,20);
            int n=Inspect();
            Assert.LessOrEqual(n,budget);Assert.Greater(GpuFixture.Lit(rt),1000);
            if(budget==5000)Assert.Greater(n,budget*3/4);
            // Standing still keeps the list.
            Draw(rt,false,20);Assert.IsTrue(view.Reused);
            Draw(rt,false,20,.1f);Assert.IsFalse(view.Reused,"after a step");
            Debug.Log("RIGS shown "+string.Join(" ",view.shown.ConvertAll(i=>players.IndexOf(i.player)+":"+i.limit)));
            players[3].transform.position+=Vector3.up*.01f;
            Draw(rt,false,20,.1f);Assert.IsFalse(view.Reused);
            GpuFixture.Release(rt);
        }
        [Test] public void FarAndHiddenPlayersCostNothing(){
            Add(Still(),Vector3.zero);Add(Still(),Vector3.back*100);Add(Still(),Vector3.forward*300,.01f);
            var rt=GpuFixture.Target(false);
            Draw(rt,false,20);
            Assert.AreEqual(1,view.shown.Count);Assert.AreSame(players[0],view.shown[0].player);
            GpuFixture.Release(rt);
        }
        [Test] public void SmallerLevelsHalve(){
            var clip=Still(60000);var l=clip.levels;
            int n=clip.info.count,at=0;
            for(int i=0;i<l.count.Length;i++){
                Assert.AreEqual(n,l.count[i]);Assert.AreEqual(at,l.start[i]);Assert.AreEqual((n+63)/64,l.mid[i].Length);
                at+=n;n=(n+1)/2;
            }
            Assert.LessOrEqual(l.count[l.Top],64);
            Assert.AreEqual(at*(9+12),clip.records.Length);
            // Every share is close to what was asked and never above it.
            var all=new SplatFrustum(Matrix4x4.zero,1);var rows=new uint[4*(clip.info.count/64+8)];
            for(int share=64;share<clip.info.count;share=share*5/4){
                int used=0,got=l.Cut(share,all,all,rows,ref used);
                Assert.LessOrEqual(got,share);Assert.Greater(got,share*.8f-64);
            }
        }
        [Test] public void AWorldMakesRoomForObjects(){
            RigsScene.Budget=62500;
            var world=Add(Streamed(TestArchives.SharedSpatial),Vector3.zero);
            for(int i=0;i<6;i++)Add(Still(),new Vector3(i-2.5f,0,-6),.1f);
            var rt=GpuFixture.Target(true);var pages=world.gpu.clip.spatial;
            for(int f=0;f<150;f++){
                pages.ReplayTime=f/72f;
                var source=(RangeSource)open[0];
                while(pages.DecodeNext(source)){}
                pages.Publish(world.gpu);
                Draw(rt,true,9,.02f*f);
            }
            int n=Inspect(2);
            Assert.Greater(pages.Ceded,0);Assert.LessOrEqual(n,62500+2500);
            Debug.Log($"RIGS world draws {pages.Selected}, gives {pages.Ceded}, scene {n}");
            GpuFixture.Release(rt);
        }
    }
}
