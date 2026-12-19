using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace RigsV6.Tests
{
    // The clip in the Scene view while the editor is not playing. Batch mode has no driver, so the tests step the player.
    public sealed class EditModeTests
    {
        string folder;
        GameObject host;
        RigsPlayer player;
        [SetUp] public void Create(){
            GpuFixture.RequireCompute();
            folder=Path.Combine(Application.temporaryCachePath,"rigs-edit-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            host=new GameObject("RIGS edit test");player=host.AddComponent<RigsPlayer>();
        }
        [TearDown] public void Remove(){
            if(host)UnityEngine.Object.DestroyImmediate(host);
            for(int i=0;folder!=null&&Directory.Exists(folder);i++){
                try{Directory.Delete(folder,true);}catch(IOException) when(i<100){Thread.Sleep(20);}
            }
        }
        string Save(byte[] archive,string name){
            string path=Path.Combine(folder,name);File.WriteAllBytes(path,archive);return path;
        }
        void Until(Func<bool> done,string what){
            for(int i=0;!done();i++){
                if(i>4000)Assert.Fail("Timeout: "+what);
                player.EditStep();Thread.Sleep(5);
            }
        }
        [Test] public void EveryProfileShowsItsFirstFrame(){
            int n=0;
            foreach(var archive in new[]{TestArchives.Static(5000,0,TestArchives.Ground()),TestArchives.SharedSpatial,TestArchives.Frames(),TestArchives.Curves(),TestArchives.Surface()}){
                string path=Save(archive,n+++".rigs");
                player.source=path;
                player.EditStep();
                Assert.IsFalse(player.Ready,"The old clip closes at once");
                Until(()=>player.Ready,"open "+n);
                for(int i=0;i<20;i++){player.EditStep();Thread.Sleep(5);}
                Assert.AreEqual(0,player.Frame);
                Assert.Contains(player,RigsPlayer.Active);
                Assert.IsNull(player.auto);
                Assert.AreEqual(0,host.transform.childCount,"Nothing may be added to the open scene");
            }
        }
        [Test] public void FollowsTheInspector(){
            player.EditStep();
            Assert.IsFalse(player.Ready);
            player.source=Save(TestArchives.Static(5000),"a.rigs");
            Until(()=>player.Ready,"open");
            player.showInEditMode=false;player.EditStep();
            Assert.IsFalse(player.Ready);Assert.IsFalse(RigsPlayer.Active.Contains(player));
            player.showInEditMode=true;
            Until(()=>player.Ready,"open again");
            player.enabled=false;
            Assert.IsFalse(player.Ready);Assert.IsFalse(RigsPlayer.Edited.Contains(player));
            player.enabled=true;
            Until(()=>player.Ready,"enabled again");
            player.source="";player.EditStep();
            Assert.IsFalse(player.Ready);
        }
        [Test] public void AMissingFileWarnsOnce(){
            LogAssert.Expect(LogType.Warning,new Regex("RIGS cannot show this clip"));
            player.source=Path.Combine(folder,"none.rigs");
            Until(()=>player.editFailure!=null,"failure");
            for(int i=0;i<10;i++)player.EditStep();
            player.source=Save(TestArchives.Static(5000),"b.rigs");
            Until(()=>player.Ready,"open after a failure");
            Assert.IsNull(player.editFailure);
        }
        [Test] public void OneCameraLeads(){
            var a=new GameObject("a").AddComponent<Camera>();var b=new GameObject("b").AddComponent<Camera>();
            try{
                Assert.IsTrue(player.Follows(b));
                RigsPlayer.Lead=a;
                Assert.IsTrue(player.Follows(a));Assert.IsFalse(player.Follows(b));
            }finally{
                RigsPlayer.Lead=null;
                UnityEngine.Object.DestroyImmediate(a.gameObject);UnityEngine.Object.DestroyImmediate(b.gameObject);
            }
        }
    }
}
