using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.MetaQuestSupport;

namespace RigsV6.Editor
{
    public static partial class Checks
    {
        const string ScenePath="Assets/Sample/TreeCreature.unity";

        public static void Setup()
        {
            const string rendererPath="Assets/Sample/PerchRenderer.asset",urpPath="Assets/Sample/PerchPipeline.asset";
            var renderer=AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
            if(!renderer){
                renderer=ScriptableObject.CreateInstance<UniversalRendererData>();
                renderer.renderingMode=RenderingMode.Forward;
                AssetDatabase.CreateAsset(renderer,rendererPath);
                var feature=ScriptableObject.CreateInstance<RigsFeature>();
                feature.name="RIGS v6";feature.Create();
                AssetDatabase.AddObjectToAsset(feature,renderer);
                renderer.rendererFeatures.Add(feature);renderer.SetDirty();
                EditorUtility.SetDirty(renderer);
            }
            var urp=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(urpPath);
            if(!urp){
                urp=UniversalRenderPipelineAsset.Create(renderer);
                urp.msaaSampleCount=1;urp.supportsHDR=false;urp.renderScale=1;
                AssetDatabase.CreateAsset(urp,urpPath);
            }
            GraphicsSettings.defaultRenderPipeline=urp;
            QualitySettings.renderPipeline=urp;
            PlayerSettings.companyName="RIGS";
            PlayerSettings.productName="Perch";
            PlayerSettings.defaultScreenWidth=1280;PlayerSettings.defaultScreenHeight=800;
            PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android,"com.rigs.perch");
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android,ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures=AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion=AndroidSdkVersions.AndroidApiLevel32;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android,false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android,new[]{GraphicsDeviceType.Vulkan});
            var settings=new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            settings.FindProperty("activeInputHandler").intValue=1;
            settings.ApplyModifiedPropertiesWithoutUndo();
            const BuildTargetGroup android=BuildTargetGroup.Android;
            if(!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey,out XRGeneralSettingsPerBuildTarget xr)){
                xr=ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(xr,"Assets/XR/General.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey,xr,true);
            }
            if(!xr.HasManagerSettingsForBuildTarget(android))xr.CreateDefaultManagerSettingsForBuildTarget(android);
            var manager=xr.ManagerSettingsForBuildTarget(android);
            if(manager.activeLoaders.Count==0)
                Require(XRPackageMetadataStore.AssignLoader(manager,typeof(OpenXRLoader).FullName,android),"OpenXR loader");
            xr.SettingsForBuildTarget(android).InitManagerOnStart=true;
            EditorUtility.SetDirty(xr);EditorUtility.SetDirty(manager);
            FeatureHelpers.RefreshFeatures(android);
            var oxr=OpenXRSettings.GetSettingsForBuildTargetGroup(android);
            oxr.renderMode=OpenXRSettings.RenderMode.SinglePassInstanced;
            var meta=oxr.GetFeature<MetaQuestFeature>();
            Require(meta!=null,"missing Meta Quest feature");
            meta.enabled=true;
            EditorUtility.SetDirty(meta);EditorUtility.SetDirty(oxr);
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var obj=new GameObject("Tree creature + branch");
            obj.transform.localScale=Vector3.one*.1f;
            var player=obj.AddComponent<RigsPlayer>();
            player.clip=AssetDatabase.LoadAssetAtPath<TextAsset>(Sample);
            player.selection=AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute");
            player.splatShader=AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader");
            var camera=new GameObject("Perch camera").AddComponent<Camera>();
            camera.tag="MainCamera";camera.nearClipPlane=.01f;camera.farClipPlane=50;
            camera.fieldOfView=40;camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.025f,.105f,.14f,1);
            var q=Quaternion.Euler(8,-19,0);
            camera.transform.SetPositionAndRotation(q*Vector3.back*1.555f,q);
            camera.gameObject.AddComponent<PerchViewer>().player=player;
            camera.GetUniversalAdditionalCameraData().renderPostProcessing=false;
            Require(EditorSceneManager.SaveScene(scene,ScenePath),"scene write");
            EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene(ScenePath,true)};
            AssetDatabase.SaveAssets();
            Debug.Log("RIGS setup complete, Android loader "+manager.activeLoaders[0].name+" "+oxr.renderMode);
        }
        public static void BuildPC()
        {
            Require(EditorUserBuildSettings.activeBuildTarget==BuildTarget.StandaloneWindows64,"PC target required");
            var build=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
                scenes=new[]{ScenePath},locationPathName="Builds/Windows/Perch.exe",target=BuildTarget.StandaloneWindows64,
                options=BuildOptions.CompressWithLz4});
            Require(build.summary.result==UnityEditor.Build.Reporting.BuildResult.Succeeded,"PC build failed");
            Debug.Log("RIGS PC build complete");
        }
    }
}
