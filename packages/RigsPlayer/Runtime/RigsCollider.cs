using System;
using System.Threading.Tasks;
using UnityEngine;

namespace RigsV6
{
    // The collision mesh of an archive as one MeshCollider under the player. PhysX prepares it on another thread.
    internal sealed class RigsCollider : IDisposable
    {
        const MeshColliderCookingOptions Cooking=MeshColliderCookingOptions.CookForFasterSimulation|MeshColliderCookingOptions.EnableMeshCleaning|
            MeshColliderCookingOptions.WeldColocatedVertices|MeshColliderCookingOptions.UseFastMidphase;
        readonly GameObject host;
        readonly Mesh mesh;
        readonly Task bake;
        internal MeshCollider Collider{get;private set;}

        internal RigsCollider(Transform parent,RigsClip clip){
            // Baked into the space of the player, because the drawn model is mirrored.
            var model=RigsGpu.Model(clip,Matrix4x4.identity);
            var points=Array.ConvertAll(clip.solidVertices,p=>model.MultiplyPoint3x4(p));
            var faces=(int[])clip.solidTriangles.Clone();
            for(int i=0;i<faces.Length;i+=3)(faces[i],faces[i+1])=(faces[i+1],faces[i]);
            mesh=new Mesh{name="RIGS collider",hideFlags=HideFlags.DontSave,vertices=points,triangles=faces};
            host=new GameObject("RIGS collider"){hideFlags=HideFlags.DontSave,layer=parent.gameObject.layer};
            host.transform.SetParent(parent,false);
            var id=mesh.GetEntityId();
            bake=Task.Run(()=>Physics.BakeMesh(id,false,Cooking));
        }
        internal void Update(){
            if(Collider||!bake.IsCompleted)return;
            Collider=host.AddComponent<MeshCollider>();
            Collider.cookingOptions=Cooking;Collider.sharedMesh=mesh;
        }
        public void Dispose(){
            try{bake.Wait();}catch(AggregateException){}
            if(Application.isPlaying){UnityEngine.Object.Destroy(host);UnityEngine.Object.Destroy(mesh);}
            else{UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(mesh);}
        }
    }
}
