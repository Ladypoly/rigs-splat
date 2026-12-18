using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RigsV6.Editor
{
    /// <summary>Adds the renderer feature and creates viewers. Both are also in the RIGS menu.</summary>
    public static class RigsSetup
    {
        // Every quality level may use its own URP asset, and each asset may have several renderers.
        static IEnumerable<ScriptableRendererData> Renderers(){
            var seen=new HashSet<ScriptableRendererData>();
            var pipelines=new List<RenderPipelineAsset>(GraphicsSettings.allConfiguredRenderPipelines){GraphicsSettings.currentRenderPipeline};
            foreach(var pipeline in pipelines)
                if(pipeline is UniversalRenderPipelineAsset urp)
                    foreach(var data in urp.rendererDataList.ToArray())
                        if(data&&seen.Add(data))yield return data;
        }
        static bool Has(ScriptableRendererData data)=>data.rendererFeatures.Exists(f=>f is RigsFeature);

        /// <summary>Null when the active renderer is ready, otherwise what is missing.</summary>
        public static string Problem(){
            if(!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp))
                return "RIGS draws in URP only. Assign a URP asset in the Graphics settings.";
            foreach(var data in urp.rendererDataList.ToArray())
                if(data&&data.rendererFeatures.Exists(f=>f is RigsFeature&&f.isActive))return null;
            return "The active URP renderer has no RIGS feature, so this clip will not be visible.";
        }

        [MenuItem("RIGS/Add to URP renderer",priority=20)]
        static void AddFromMenu(){
            int added=AddToRenderers();
            string problem=Problem();
            if(problem!=null)Debug.LogWarning(problem);
            else Debug.Log(added==0?"RIGS is already on every configured URP renderer.":$"RIGS added to {added} URP renderer(s).");
        }
        /// <summary>Adds the feature to every configured URP renderer that lacks it. Returns how many changed.</summary>
        public static int AddToRenderers(){
            int added=0;
            foreach(var data in Renderers()){
                if(Has(data)||!AssetDatabase.Contains(data))continue;
                if(!AssetDatabase.IsOpenForEdit(data)||AssetDatabase.GetAssetPath(data).StartsWith("Packages/")){
                    Debug.LogWarning("RIGS cannot change the renderer "+AssetDatabase.GetAssetPath(data),data);continue;
                }
                var feature=ScriptableObject.CreateInstance<RigsFeature>();
                feature.name="RIGS";
                AssetDatabase.AddObjectToAsset(feature,data);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature,out _,out long id);
                // URP keeps a list of file ids beside the features to repair missing scripts.
                var so=new SerializedObject(data);
                var list=so.FindProperty("m_RendererFeatures");
                list.arraySize++;list.GetArrayElementAtIndex(list.arraySize-1).objectReferenceValue=feature;
                var map=so.FindProperty("m_RendererFeatureMap");
                map.arraySize=list.arraySize;map.GetArrayElementAtIndex(map.arraySize-1).longValue=id;
                so.ApplyModifiedProperties();
                data.SetDirty();EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssetIfDirty(data);
                added++;
            }
            return added;
        }

        [MenuItem("RIGS/Create viewer",priority=21)]
        static void CreateFromMenu()=>CreateViewer();
        /// <summary>Adds the renderer feature if needed and puts a player in front of the main or Scene camera.</summary>
        public static RigsPlayer CreateViewer(){
            AddToRenderers();
            string problem=Problem();
            if(problem!=null)Debug.LogWarning(problem);
            var go=new GameObject("RIGS viewer");
            GameObjectUtility.SetParentAndAlign(go,Selection.activeGameObject);
            // A scan is 5.9 units in radius at scale 1. Start with a size that fits in view.
            go.transform.localScale=Vector3.one*.1f;
            var camera=Camera.main;
            if(camera)go.transform.position=camera.transform.position+camera.transform.forward*1.5f;
            var player=go.AddComponent<RigsPlayer>();
            Undo.RegisterCreatedObjectUndo(go,"Create RIGS viewer");
            Selection.activeGameObject=go;
            return player;
        }
    }
}
