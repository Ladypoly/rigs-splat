using System.IO;
using UnityEditor;
using UnityEngine;

namespace RigsV6.Editor
{
    public static partial class Checks
    {
        static readonly string[] SceneFiles={"DetailPC/Church-Refit.rigs","Spatial/Haus-Spatial.rigs","Motion/scans/Lioness-Spatial.rigs","V6/Perch-v6.rigs","MMA/mma.rigs"};
        public static void FlowMenuChecks(){
            MotionChecks();
            CheckPointer();
            var up=new Vector3(-.0901f,.8352f,.5425f).normalized;
            foreach(float yaw in new[]{0f,55f,180f})
                Require(Vector3.Dot(PerchViewer.SubjectRotation(true,yaw)*up,Vector3.up)>.99999f,"MMA floor normal");
            Require(SceneLibrary.Preset("../outputs/Formats/haus.rigs")==5,"Static user scan");
            Require(SceneLibrary.Preset("../outputs/MMA/mma.rigs")==16,"User animation");
            Require(SceneLibrary.Preset("../outputs/V6/Perch-v6.rigs")==3,"User tree");
            Require(SceneLibrary.Preset("../outputs/Spatial/Haus-Spatial.rigs")==RigsTestHarness.LionessFlow,"User spatial scan");
            Require(HausMenu.Scenes.Length==5&&HausMenu.Names.Length==5&&SceneFiles.Length==5,"Scene menu");
            const string dir="../outputs/FlowPC/Menu/";
            Directory.CreateDirectory(dir);
            var go=new GameObject("Flow checks");
            go.SetActive(false);
            var preview=go.AddComponent<QuestPreview>();
            preview.selection=AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute");
            preview.splats=AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader");
            var previous=RenderTexture.active;
            preview.OnEnable();
            try{
                for(int i=0;i<6;i++){
                    int index=i%5;
                    string name=Path.GetFileNameWithoutExtension(SceneFiles[index]);
                    preview.Open("../outputs/"+SceneFiles[index]);
                    int id=HausMenu.Scenes[index];
                    Require(string.Equals(Path.GetFileName(SceneFiles[index]),RigsTestHarness.Files[id],System.StringComparison.OrdinalIgnoreCase),"Device file mapping");
                    for(int step=0,n=0;n<128;step++){
                        preview.Render(1f/72);
                        Require(preview.Failure==null&&step<5000,name+" load "+preview.Failure);
                        if(preview.Running){
                            n++;
                            Require(preview.FlowActive==(index<3),"Flow choice "+name);
                            if(index<3)Require(preview.Selected<=62500,"Flow budget");
                        }
                        System.Threading.Thread.Sleep(3);
                    }
                    if(index>=3)Require(preview.Frame>0,"Animation did not advance");
                    for(int eye=0;eye<2;eye++){
                        var rt=preview.EyeImage(eye==1);
                        RenderTexture.active=rt;
                        var image=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                        image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);image.Apply();
                        File.WriteAllBytes(dir+name+eye+".png",image.EncodeToPNG());
                        int visible=0;
                        foreach(var px in image.GetPixels32())if(px.r+px.g+px.b>24)visible++;
                        Object.DestroyImmediate(image);
                        Require(visible>1000,"Blank eye "+name);
                        Debug.Log($"Flow scene {name} eye={eye} lit={visible} frame={preview.Frame} selected={preview.Selected}");
                    }
                    RenderTexture.active=previous;
                    // Cycle the Detail button on the open scan and return to Balanced.
                    if(index<3)for(int k=0;k<HausMenu.Priorities.Length;k++){
                        preview.NextPriority();
                        for(int n=0;n<40;n++){
                            preview.Render(1f/72);
                            Require(preview.Failure==null&&preview.Running&&preview.Selected<=62500,"Detail budget");
                            System.Threading.Thread.Sleep(3);
                        }
                        Require(preview.ActivePriority==preview.priority,"Detail button "+name);
                    }
                    Require(preview.priority==DetailPriority.Balanced,"Detail default");
                }
            }finally{
                RenderTexture.active=previous;
                preview.OnDisable();
                Object.DestroyImmediate(go);
            }
        }
    }
}
