using UnityEngine;
using UnityEngine.XR;

namespace RigsV6
{
    // Panel space is in design pixels. Both hands use the same snap-turn transform as the head.
    internal sealed class HausPointer
    {
        readonly PerchViewer viewer;
        readonly Transform panel;
        readonly Mesh mesh;
        readonly MeshRenderer renderer;
        const int Segments=18;
        readonly Vector3[] verts=new Vector3[4+2*(Segments+1)];
        readonly bool[] held={true,true};
        readonly bool[] logged=new bool[2];
        int active=1;
        public static readonly Color32 Amber=new Color32(255,201,101,255);
        public HausPointer(PerchViewer owner,Transform root,Material mat){
            viewer=owner;panel=root;
            var node=new GameObject("Aim ray",typeof(MeshFilter),typeof(MeshRenderer));
            node.transform.SetParent(root,false);
            mesh=new Mesh{name="Touch aim"};mesh.MarkDynamic();
            node.GetComponent<MeshFilter>().sharedMesh=mesh;
            renderer=node.GetComponent<MeshRenderer>();renderer.sharedMaterial=mat;
            renderer.sortingOrder=251;renderer.enabled=false;
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            var colors=new Color32[verts.Length];
            var uv=new Vector2[verts.Length];
            var tri=new int[6+6*Segments];
            for(int i=0;i<verts.Length;i++){
                uv[i]=Vector2.left;
                colors[i]=i<4?new Color32(131,248,222,255):i<Segments+5?new Color32(6,23,29,255):Amber;
            }
            tri[0]=0;tri[1]=1;tri[2]=2;tri[3]=0;tri[4]=2;tri[5]=3;
            for(int k=0;k<2;k++)for(int j=0;j<Segments;j++){
                int c=4+k*(Segments+1),n=6+3*(k*Segments+j);
                tri[n]=c;tri[n+1]=c+1+j;tri[n+2]=c+1+(j+1)%Segments;
            }
            mesh.vertices=verts;mesh.colors32=colors;mesh.uv=uv;mesh.triangles=tri;
        }
        public void Reset(){held[0]=held[1]=true;renderer.enabled=false;}
        public void Dispose()=>Object.Destroy(mesh);
        // Shared with the menu layout. Targets are two per row, then Cancel and Apply.
        internal const int Rows=5,Cancel=2*Rows,Apply=Cancel+1;
        internal const float RowHalf=33;
        internal static float RowY(int i)=>171-i*74;
        public static int Hit(Vector2 q){
            if(q.y>=-303&&q.y<=-223&&Mathf.Abs(q.x)<=382&&Mathf.Abs(q.x)>=10)
                return q.x<0?Cancel:Apply;
            for(int i=0;i<Rows;i++){
                if(Mathf.Abs(q.y-RowY(i))>RowHalf)continue;
                if(q.x>=-174&&q.x<=-86)return 2*i;
                if(q.x>=294&&q.x<=382)return 2*i+1;
            }
            return -1;
        }
        struct Aim{
            public bool tracked,click,inside;
            public Vector3 start,end;
            public int target;
        }
        Aim Read(int hand){
            var input=InputDevices.GetDeviceAtXRNode(hand==0?XRNode.LeftHand:XRNode.RightHand);
            input.TryGetFeatureValue(CommonUsages.trigger,out float amount);
            input.TryGetFeatureValue(CommonUsages.triggerButton,out bool button);
            bool pose=input.TryGetFeatureValue(CommonUsages.devicePosition,out var origin);
            pose&=input.TryGetFeatureValue(CommonUsages.deviceRotation,out var rot);
            bool aim=false;
#if ENABLE_INPUT_SYSTEM
            var dev=hand==0?UnityEngine.InputSystem.XR.XRController.leftHand:UnityEngine.InputSystem.XR.XRController.rightHand;
            if(dev!=null){
                amount=Mathf.Max(amount,dev.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("trigger")?.ReadValue()??0);
                button|=dev.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("triggerPressed")?.isPressed??false;
                var position=dev.TryGetChildControl<UnityEngine.InputSystem.Controls.Vector3Control>("pointerPosition");
                var rotation=dev.TryGetChildControl<UnityEngine.InputSystem.Controls.QuaternionControl>("pointerRotation");
                if(position!=null&&rotation!=null){
                    var q=rotation.ReadValue();var v=position.ReadValue();
                    if(Quaternion.Dot(q,q)>.9f&&v.sqrMagnitude>.00001f){
                        origin=v;rot=q;aim=pose=true;
                    }
                }
            }
#endif
            var optical=HybridHands.Read(hand);
            if(optical.active){
                origin=optical.position;rot=optical.rotation;amount=0;button=optical.index;aim=pose=true;
            }
            if(!pose||!optical.active&&input.TryGetFeatureValue(CommonUsages.isTracked,out bool tracked)&&!tracked){
                held[hand]=true;return new Aim{target=-1};
            }
            if(!logged[hand]){logged[hand]=true;Debug.Log($"Haus ray hand={hand} aimPose={aim}");}
            bool down=button||amount>(held[hand]?.28f:.63f);
            var ray=viewer.HandRay(origin,rot);
            Vector3 a=panel.InverseTransformPoint(ray.origin);
            Vector3 dir=panel.InverseTransformDirection(ray.direction);
            float distance=dir.z>.01f?-a.z/dir.z:-1;
            var end=a+dir*(distance>0&&distance<2400?distance:720f);
            bool inside=distance>0&&distance<2400&&Mathf.Abs(end.x)<=416&&Mathf.Abs(end.y)<=329;
            var result=new Aim{tracked=true,click=down&&!held[hand],inside=inside,start=a,end=end,target=inside?Hit(end):-1};
            held[hand]=down;return result;
        }
        public int Point(out bool click){
            Aim l=Read(0),r=Read(1);
            if(l.click&&l.inside)active=0;
            else if(r.click&&r.inside)active=1;
            else if(!l.tracked||(!l.inside&&r.inside))active=1;
            else if(!r.tracked||(!r.inside&&l.inside))active=0;
            var a=active==0?l:r;
            click=a.click&&a.target>=0;
            renderer.enabled=a.tracked;
            if(!a.tracked)return -1;
            var d=a.end-a.start;
            Vector3 eye=panel.InverseTransformPoint(viewer.transform.position);
            Vector3 side=Vector3.Cross(d,eye-a.start).normalized*1.65f;
            verts[0]=a.start-side;verts[1]=a.start+side;verts[2]=a.end+side;verts[3]=a.end-side;
            for(int k=0;k<2;k++){
                int c=4+k*(Segments+1);verts[c]=a.end;
                float radius=(a.target>=0?13f:10f)-k*3.5f;
                for(int j=0;j<Segments;j++){
                    float angle=2*Mathf.PI*j/Segments;
                    verts[c+1+j]=a.end+new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0)*radius;
                }
            }
            mesh.vertices=verts;mesh.RecalculateBounds();
            if(click)Debug.Log($"Haus pointer hand={active} target={a.target}");
            return a.target;
        }
    }
}
