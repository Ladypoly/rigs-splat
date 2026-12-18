using System;
using UnityEngine;

namespace RigsV6
{
    // One asset in Resources refers to the shaders, so every build includes them and nobody assigns them.
    internal sealed class RigsShaders : ScriptableObject
    {
        public ComputeShader select,movie;
        public Shader splat,scene;
        static RigsShaders shared;
        internal static RigsShaders Shared{
            get{
                if(!shared)shared=Resources.Load<RigsShaders>("RigsShaders");
                if(!shared||!shared.select||!shared.movie||!shared.splat||!shared.scene)throw new InvalidOperationException("The RIGS Player package is incomplete. Reimport it.");
                return shared;
            }
        }
    }
}
