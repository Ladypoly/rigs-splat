using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;

namespace RigsV6.Editor
{
    public static partial class Checks
    {
        public static void BuildQuest()=>BuildStream(true);
        public static void BuildStreamPC()=>BuildStream(false);
        public static void HausAndroid()=>BuildStream(true,true);
        public static void HausPC()=>BuildStream(false,true);
        public static void ResidencyPC()=>BuildStream(false,true,true);
        static void BuildStream(bool android,bool haus=false,bool residency=false)
        {
            PlayerSettings.SplashScreen.showUnityLogo=false;
            PlayerSettings.SplashScreen.show=false;
            Require(!PlayerSettings.SplashScreen.show&&!PlayerSettings.SplashScreen.showUnityLogo,"Unity splash must be disabled");
            Debug.Log("RIGS Unity splash disabled");
            var target=android?BuildTarget.Android:BuildTarget.StandaloneWindows64;
            Require(EditorUserBuildSettings.activeBuildTarget==target,"Wrong target");
            var scene=EditorSceneManager.OpenScene(ScenePath);
            var player=Object.FindFirstObjectByType<RigsPlayer>();
            player.clip=null;
            player.streamUrl="http://127.0.0.1:8797/"+(android?"quest":"scene")+".rigs";
            player.mobileProfile=android;
            player.detailSlots=160;
            player.visibleBudget=haus&&!android?200000:50000;
            player.haus=haus;
            if(haus)player.streamUrl="http://127.0.0.1:8806/spatial.rigs";
            string path=residency?"Assets/Sample/Residency.unity":haus?"Assets/Sample/Haus.unity":"Assets/Sample/StreamTest.unity";
            Require(EditorSceneManager.SaveScene(scene,path,true),"stream scene");
            System.IO.Directory.CreateDirectory("Builds");
            if(android){
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android,haus?"com.sidequest.rigs":"com.rigs.perchstream");
                PlayerSettings.productName=haus?"RIGS":"RIGS Stream Test";
                var xr=OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
                if(haus){
                    UnityEditor.XR.OpenXR.Features.FeatureHelpers.RefreshFeatures(BuildTargetGroup.Android);
                    foreach(var feature in new UnityEngine.XR.OpenXR.Features.OpenXRFeature[]{
                        xr.GetFeature<UnityEngine.XR.Hands.OpenXR.HandTracking>(),
                        xr.GetFeature<UnityEngine.XR.Hands.OpenXR.MetaHandTrackingAim>(),
                        xr.GetFeature<HandInteractionProfile>(),xr.GetFeature<HybridHands>()}){
                        Require(feature!=null,"Missing hand feature");
                        feature.enabled=true;EditorUtility.SetDirty(feature);
                    }
                }
                var perf=xr.GetFeature<UnityEngine.XR.OpenXR.Features.Extensions.PerformanceSettings.XrPerformanceSettingsFeature>();
                if(haus&&perf!=null){perf.enabled=true;EditorUtility.SetDirty(perf);}
                var touch=xr.GetFeature<OculusTouchControllerProfile>();
                Require(touch!=null,"Missing OpenXR Oculus Touch profile");
                var ffr=xr.GetFeature<UnityEngine.XR.OpenXR.Features.FoveatedRenderingFeature>();
                if(haus&&ffr!=null){ffr.enabled=true;EditorUtility.SetDirty(ffr);}
                touch.enabled=true;EditorUtility.SetDirty(touch);EditorUtility.SetDirty(xr);
                AssetDatabase.SaveAssets();
                var quality=new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
                var levels=quality.FindProperty("m_QualitySettings");
                for(int i=0;i<levels.arraySize;i++)
                    levels.GetArrayElementAtIndex(i).FindPropertyRelative("customRenderPipeline").objectReferenceValue=UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline;
                quality.ApplyModifiedPropertiesWithoutUndo();
                PlayerSettings.Android.forceInternetPermission=true;
                PlayerSettings.Android.targetArchitectures=AndroidArchitecture.ARM64;
                EditorUserBuildSettings.buildAppBundle=false;
            }else{
                PlayerSettings.SetUseDefaultGraphicsAPIs(target,false);
                PlayerSettings.SetGraphicsAPIs(target,new[]{UnityEngine.Rendering.GraphicsDeviceType.Direct3D11});
            }
            var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
                scenes=new[]{path},target=target,options=BuildOptions.CompressWithLz4,
                locationPathName=residency?"Builds/ResidencyWindows/Residency.exe":haus?(android?"Builds/Haus.apk":"Builds/HausWindows/Haus.exe"):android?"Builds/PerchStream.apk":"Builds/StreamWindows/PerchStream.exe"});
            Require(report.summary.result==UnityEditor.Build.Reporting.BuildResult.Succeeded,"stream build failed");
            Debug.Log("RIGS stream build complete "+report.summary.totalSize);
        }
    }
}
