#if !RIGS_INTERNALS
using System.Collections.Generic;
using UnityEditor.Build;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace RigsV6.Editor
{
    // The splat shader also has test switches. Keep only the combinations that the player can select.
    sealed class VariantStripper : IPreprocessShaders
    {
        public int callbackOrder=>0;
        static readonly string[] Names={"RIGS_COMPACT","RIGS_FOCUS","RIGS_MOTION","RIGS_INDEXED","RIGS_SOFT","RIGS_SILK","RIGS_LAYERS","RIGS_MIP"};
        // Bits in the order of Names.
        static readonly HashSet<int> Used=new HashSet<int>{
            0,          // surface clip
            1,          // still scan
            1|8,        // frame movie, and the fragment stage of a curve movie
            1|8|128,    // curve movie
            1|2|4|8|16  // spatial scan
        };
        public void OnProcessShader(Shader shader,ShaderSnippetData snippet,IList<ShaderCompilerData> data){
            if(shader.name!="RigsV6/Surface")return;
            var keys=new LocalKeyword[Names.Length];
            for(int i=0;i<keys.Length;i++)keys[i]=new LocalKeyword(shader,Names[i]);
            for(int i=data.Count-1;i>=0;i--){
                int bits=0;
                for(int k=0;k<keys.Length;k++)if(data[i].shaderKeywordSet.IsEnabled(keys[k]))bits|=1<<k;
                if(!Used.Contains(bits))data.RemoveAt(i);
            }
        }
    }
}
#endif
