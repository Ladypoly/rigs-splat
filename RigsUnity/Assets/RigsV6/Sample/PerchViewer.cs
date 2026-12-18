using UnityEngine;
using UnityEngine.XR;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace RigsV6
{
    // Sample controls are kept separate from the renderer.
    public sealed class PerchViewer : MonoBehaviour
    {
        public RigsPlayer player;
        // Saved inspection cameras for the Haus test clip, in the source coordinate frame.
        public static void HouseView(int index,out Vector3 position,out Quaternion rotation){
            position=index==0?new Vector3(-2,1,3.4641f):index==1?new Vector3(0,1,4):Vector3.zero;
            rotation=index==2?Quaternion.identity:Quaternion.LookRotation(new Vector3(index==1?1.25f:.5f,.5f,0)-position);
        }
        // Exterior tower, in the mirrored-Y scan coordinates used by the viewer.
        public const float ChurchFov=70f;
        public static void ChurchView(out Vector3 position,out Quaternion rotation){
            position=new Vector3(-8.1f,2.2f,-9.5f);
            rotation=Quaternion.Euler(-15.5f,15f,0f);
        }
        bool initialized,inside,flip,house;
        int view;
        Vector3 eye;
        Vector3 originalPosition,originalScale;
        Quaternion originalRotation;
        void Enter(bool enable){
            inside=enable;
            if(inside){
                var data=player.gpu.clip;
                var q=flip?Quaternion.Euler(180,0,0):Quaternion.identity;
                player.transform.localScale=Vector3.one*(data.info.radius/5.9f);
                player.transform.SetPositionAndRotation(q*Vector3.Scale(data.Center,new Vector3(1,-1,1)),q);
                var cam=GetComponent<Camera>();cam.fieldOfView=house?62:90;cam.nearClipPlane=.001f;cam.farClipPlane=10000;
                eye=Vector3.zero;Quaternion facing=Quaternion.identity;
                if(player.Church||data.info.sourceCount==23925644){
                    cam.fieldOfView=ChurchFov;ChurchView(out eye,out facing);
                }else if(house)HouseView(view,out eye,out facing);
                yaw=-facing.eulerAngles.y;pitch=Mathf.DeltaAngle(0,facing.eulerAngles.x);
            }else{
                player.transform.localScale=originalScale;
                player.transform.SetPositionAndRotation(originalPosition,originalRotation);
                var cam=GetComponent<Camera>();cam.fieldOfView=40;cam.nearClipPlane=.01f;cam.farClipPlane=50;
                yaw=19;pitch=8;distance=1.555f;
            }
        }
        float yaw=19,pitch=8,distance=1.555f;
        HausMenu panel;
        readonly SceneGrab grab=new SceneGrab();
        void OnEnable(){if(Application.platform==RuntimePlatform.Android)RigsFeature.Attach(GetComponent<Camera>());Application.onBeforeRender+=HeadPose;}
        void Start(){
            if(Application.platform==RuntimePlatform.Android&&player.haus&&!player.benchmarking){
                panel=gameObject.AddComponent<HausMenu>();panel.Init(this);
            }
        }
        internal void Recenter(){
            grab.Cancel();
            motion.Reset();placed=false;
            player.transform.localScale=Vector3.one;
        }
        internal void ScaleBy(float ratio){
            if(!placed||!player.Ready)return;
            var t=player.transform;
            if(!player.Tree&&!player.Movie&&!player.ObjectScan)t.position=transform.position+ratio*(t.position-transform.position);
            t.localScale*=ratio;
        }
        void OnDisable(){if(Application.platform==RuntimePlatform.Android)RigsFeature.Detach();Application.onBeforeRender-=HeadPose;}
        readonly PerchMotion motion=new PerchMotion();
        internal Ray HandRay(Vector3 origin,Quaternion rotation){
            var start=motion.Position(origin);
            var direction=motion.Yaw*rotation*Vector3.forward;
            var parent=transform.parent;
            return parent?new Ray(parent.TransformPoint(start),parent.TransformDirection(direction)):new Ray(start,direction);
        }
        internal static float SubjectScale(bool movie,bool objectScan)=>movie?.24f:objectScan?.094f:.075f;
        // The converted MMA clip has a sloping floor in the mirrored-Y scan frame.
        // Level it before applying the viewer heading. Other archives keep their axes.
        internal static Quaternion SubjectRotation(bool mma,float heading){
            var yaw=Quaternion.Euler(0,heading+19,0);
            return mma?yaw*Quaternion.FromToRotation(new Vector3(-.0901f,.8352f,.5425f),Vector3.up):yaw;
        }
        bool placed;
        bool leftSeen,rightSeen;
        Vector2 Stick(bool left,out bool primary){
            var device=InputDevices.GetDeviceAtXRNode(left?XRNode.LeftHand:XRNode.RightHand);
            device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton,out primary);
            bool found=device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxis,out var stick);
#if ENABLE_INPUT_SYSTEM
            var hand=left?UnityEngine.InputSystem.XR.XRController.leftHand:UnityEngine.InputSystem.XR.XRController.rightHand;
            if(hand!=null){
                var axis=hand.TryGetChildControl<UnityEngine.InputSystem.Controls.Vector2Control>("thumbstick");
                if(axis!=null){found=true;if(axis.ReadValue().sqrMagnitude>stick.sqrMagnitude)stick=axis.ReadValue();}
                primary|=hand.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("primaryButton")?.isPressed??false;
            }
#endif
            if(found && !(left?leftSeen:rightSeen)){
                Debug.Log("RIGS Touch "+(left?"left":"right")+" ready");
                if(left)leftSeen=true;else rightSeen=true;
            }
            return stick;
        }
        bool qualityHeld;
        void Navigate(){
            if(!placed||!Application.isFocused||!player.Ready||player.MenuOpen||(panel&&panel.Blocked)){grab.Cancel();return;}
            var move=Stick(true,out _);
            var turn=Stick(false,out bool reset);
            var lh=HybridHands.Read(0);var rh=HybridHands.Read(1);
            float leftLift=0;
            if(lh.active){move=lh.stick;leftLift=lh.lift;}
            else{
                var device=InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
                device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.triggerButton,out bool modifier);
                device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger,out float trigger);
#if ENABLE_INPUT_SYSTEM
                var control=UnityEngine.InputSystem.XR.XRController.leftHand?.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("trigger");
                if(control!=null)trigger=Mathf.Max(trigger,control.ReadValue());
#endif
                leftLift=PerchMotion.TouchHeight(ref move,modifier||trigger>.6f);
            }
            if(rh.active)turn=rh.stick;
            if(player.haus&&player.gpu.capacity==200000){
                var hand=InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
                hand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton,out bool pressed);
#if ENABLE_INPUT_SYSTEM
                pressed|=UnityEngine.InputSystem.XR.XRController.rightHand?.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("secondaryButton")?.isPressed??false;
#endif
                if(pressed&&!qualityHeld){
                    player.visibleBudget=player.visibleBudget>50000?50000:200000;
                    Debug.Log("Haus budget "+player.visibleBudget);
                }
                qualityHeld=pressed;
            }
            if(motion.Step(move,turn,reset,transform.localPosition,transform.localRotation,Time.unscaledDeltaTime,leftLift)){
                grab.Cancel();
                placed=false;
                Debug.Log("RIGS Touch reset");
            }else if(panel&&!reset)grab.Update(this,panel);
        }
        void HeadPose(){
            if(!XRSettings.isDeviceActive)return;
            var head=InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if(head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.centerEyePosition,out var pos)&&
               head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.centerEyeRotation,out var rot))
            {
                transform.SetLocalPositionAndRotation(motion.Position(pos),motion.Yaw*rot);
                if(!placed && player.Ready && player.gpu.Passes>0){
                    // Place once in front of the initial gaze. The scene stays world locked.
                    if(player.haus&&!player.Tree&&!player.Movie&&!player.ObjectScan){
                        HouseView(0,out var start,out var facing);
                        // Match the desktop location and heading. XR owns pitch and projection.
                        if(player.Church)ChurchView(out start,out facing);
                        var clip=player.gpu.clip;
                        var orient=Quaternion.Euler(0,rot.eulerAngles.y-facing.eulerAngles.y,0);
                        float scale=(panel?panel.Scale:1f)*(player.Church?.24f:1f);
                        player.transform.localScale=Vector3.one*(clip.info.radius/5.9f)*scale;
                        player.transform.SetPositionAndRotation(pos+scale*(orient*(Vector3.Scale(clip.Center,new Vector3(1,-1,1))-start)),orient);
                    }else{
                        if(player.Tree||player.Movie||player.ObjectScan)player.transform.localScale=Vector3.one*(panel?panel.Scale:1f)*SubjectScale(player.Movie,player.ObjectScan);
                        player.transform.position=pos+rot*Vector3.forward*(player.Movie?1.32f:1.05f);
                        player.transform.rotation=SubjectRotation(player.Movie&&player.UserScene==null,rot.eulerAngles.y);
                    }
                    placed=true;
                }
            }
        }
        void LateUpdate()
        {
            if(XRSettings.isDeviceActive){HeadPose();Navigate();HeadPose();return;}
#if ENABLE_INPUT_SYSTEM
            bool scan=player.Ready&&player.gpu.clip.IsStatic;
            if(scan&&!initialized){
                initialized=true;
                player.visibleBudget=player.gpu.capacity;
                originalPosition=player.transform.position;originalRotation=player.transform.rotation;originalScale=player.transform.localScale;
                var args=System.Environment.GetCommandLineArgs();
                house=player.haus||System.Array.IndexOf(args,"-rigsHaus")>=0;
                flip=System.Array.IndexOf(args,"-rigsFlip")>=0;
                Enter(house||System.Array.IndexOf(args,"-rigsInside")>=0);
            }
            var mouse=Mouse.current;
            if(mouse!=null){
                if(mouse.leftButton.isPressed){
                    var d=mouse.delta.ReadValue();
                    yaw-=d.x*.25f;pitch=Mathf.Clamp(pitch+d.y*.25f,-85,85);
                }
                distance=Mathf.Clamp(distance*Mathf.Exp(-mouse.scroll.ReadValue().y*.0008f),.47f,5f);
            }
            var key=Keyboard.current;
            if(key!=null){
                if(key.spaceKey.wasPressedThisFrame)player.playing=!player.playing;
                if(key.digit1Key.wasPressedThisFrame)player.visibleBudget=25000;
                if(key.digit2Key.wasPressedThisFrame)player.visibleBudget=50000;
                if(key.digit3Key.wasPressedThisFrame)player.visibleBudget=100000;
                if(key.digit4Key.wasPressedThisFrame)player.visibleBudget=200000;
                if(scan&&key.iKey.wasPressedThisFrame)Enter(!inside);
                if(scan&&key.fKey.wasPressedThisFrame){flip=!flip;Enter(true);}
                if(scan&&house&&key.cKey.wasPressedThisFrame){view=(view+1)%3;Enter(true);}
                if(key.rKey.wasPressedThisFrame){
                    if(scan)Enter(inside);else{yaw=19;pitch=8;distance=1.555f;}
                }
                if(inside){
                    float Axis(Key positive,Key negative)=>(key[positive].isPressed?1:0)-(key[negative].isPressed?1:0);
                    var dir=new Vector3(Axis(Key.D,Key.A),Axis(Key.E,Key.Q),Axis(Key.W,Key.S));
                    eye+=Quaternion.Euler(pitch,-yaw,0)*dir.normalized*(key.leftShiftKey.isPressed?6f:1.4f)*Time.unscaledDeltaTime;
                }
                if(player.Ready&&(key.rightArrowKey.wasPressedThisFrame||key.leftArrowKey.wasPressedThisFrame)){
                    player.playing=false;
                    player.frame=(player.frame+player.FrameCount+(key.rightArrowKey.wasPressedThisFrame?1:-1))%player.FrameCount;
                }
            }
#endif
            Quaternion q=Quaternion.Euler(pitch,-yaw,0);
            transform.SetPositionAndRotation(inside?eye:q*Vector3.back*distance,q);
        }
    }
}
