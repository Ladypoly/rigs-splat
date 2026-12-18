using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace RigsV6.Editor
{
    public static class QuestPreviewSetup
    {
        const string Path="Assets/Sample/QuestSimulator.unity";
        public static void Create(){
            if(File.Exists(Path))return;
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var go=new GameObject("Quest 2  •  2D preview");
            var cam=go.AddComponent<Camera>();cam.clearFlags=CameraClearFlags.SolidColor;
            cam.backgroundColor=new Color(.025f,.055f,.075f);cam.cullingMask=0;cam.tag="MainCamera";
            var preview=go.AddComponent<QuestPreview>();
            preview.selection=AssetDatabase.LoadAssetAtPath<ComputeShader>(Checks.Root+"Select.compute");
            preview.splats=AssetDatabase.LoadAssetAtPath<Shader>(Checks.Root+"Splat.shader");
            if(!preview.splats||!preview.selection||!EditorSceneManager.SaveScene(scene,Path))throw new IOException("RIGS preview scene setup failed");
            AssetDatabase.SaveAssets();
        }
        [MenuItem("RIGS/Play Quest 2 simulator")]
        public static void Open(){
            if(EditorApplication.isPlayingOrWillChangePlaymode)return;
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            Create();
            if(SceneManager.GetActiveScene().path!=Path)EditorSceneManager.OpenScene(Path);
            EditorApplication.delayCall+=()=>EditorApplication.EnterPlaymode();
        }
    }
}
