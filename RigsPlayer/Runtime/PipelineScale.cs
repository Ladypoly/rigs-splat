using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RigsV6
{
    // Players share the URP asset. The lowest request applies, and the project's own scale returns after the last one.
    internal static class PipelineScale
    {
        static readonly Dictionary<object,float> claims=new Dictionary<object,float>();
        static UniversalRenderPipelineAsset asset;
        static float original;
        internal static void Claim(object owner,float scale){
            if(!asset||claims.Count==0){
                asset=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                if(!asset)return;
                original=asset.renderScale;
            }
            claims[owner]=scale;Apply();
        }
        internal static void Release(object owner){if(claims.Remove(owner))Apply();}
        static void Apply(){
            if(!asset)return;
            float scale=original;
            foreach(float s in claims.Values)scale=Mathf.Min(scale,s);
            asset.renderScale=scale;
        }
    }
}
