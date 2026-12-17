using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace RigsV6.Editor
{
    [InitializeOnLoad]
    public static class QuestPreviewSetup
    {
        const string Path="Assets/Sample/QuestSimulator.unity";
        const string Flag="RIGS.VerifyQuestPreview";
        static QuestPreviewSetup(){
            EditorApplication.playModeStateChanged+=state=>{
                if(state==PlayModeStateChange.EnteredPlayMode&&SessionState.GetBool(Flag,false))EditorApplication.update+=Verify;
            };
        }
        public static void Create(){
            if(File.Exists(Path))return;
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var go=new GameObject("Quest 2  •  2D preview");
            var cam=go.AddComponent<Camera>();cam.clearFlags=CameraClearFlags.SolidColor;
            cam.backgroundColor=new Color(.025f,.055f,.075f);cam.cullingMask=0;cam.tag="MainCamera";
            var preview=go.AddComponent<QuestPreview>();
            preview.selection=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/RigsV6/Runtime/Select.compute");
            preview.splats=AssetDatabase.LoadAssetAtPath<Shader>("Assets/RigsV6/Runtime/Splat.shader");
            if(!preview.splats||!preview.selection||!EditorSceneManager.SaveScene(scene,Path))throw new IOException("RIGS preview scene setup failed");
            AssetDatabase.SaveAssets();
        }
        [MenuItem("RIGS/Play Quest 2 simulator")]
        public static void Open(){
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            Create();
            if(SceneManager.GetActiveScene().path!=Path)EditorSceneManager.OpenScene(Path);
            SessionState.SetBool(Flag,true);
            EditorApplication.delayCall+=()=>EditorApplication.EnterPlaymode();
        }
        static void Verify(){
            if(!EditorApplication.isPlaying){EditorApplication.update-=Verify;return;}
            var viewer=Object.FindFirstObjectByType<QuestPreview>();
            if(!viewer||viewer.Selected<50000||Time.frameCount<240)return;
            SessionState.SetBool(Flag,false);
            EditorApplication.update-=Verify;
            Directory.CreateDirectory("../outputs/Overdraw");
            var before=RenderTexture.active;
            for(int i=0;i<2;i++){
                var rt=viewer.EyeImage(i!=0);RenderTexture.active=rt;
                var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply();
                File.WriteAllBytes("../outputs/Overdraw/editor-eye"+i+".png",tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            RenderTexture.active=before;
            Debug.Log($"RIGS preview verified {viewer.scene} selected={viewer.Selected} frames={Time.frameCount}");
        }
    }
}
