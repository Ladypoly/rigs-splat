// Drop into a Unity 6 URP project. One fixed rig, opaque collider-backed geometry.
// Attach to a unit-scale GameObject. Assign a captured (expanded) rig.json TextAsset.
using System;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Rendering;

[DefaultExecutionOrder(10000)]
public sealed class SplatRig : MonoBehaviour
{
    [Serializable] public sealed class View
    {
        public string name;
        public float fx, fy, cx, cy;
        public float[] qvec, tvec;
    }
    [Serializable] public sealed class Rig
    {
        public string schema;
        public int width, height, count;
        public float fps;
        public View[] cameras;
    }

    public TextAsset calibration;
    public LayerMask subjectLayers;
    public bool captureOnStart;
    public bool includeColliderDepth = true;

    private Camera[] views;
    private Rig rig;
    private RenderTexture target;
    private Texture2D rgb;
    private string folder;
    private int index;
    private float oldDelta;
    private bool recording;
    private Matrix4x4 initialTransform;

    static Vector3 Map(Vector3 p) => new Vector3(p.x, p.z, p.y);

    void Start()
    {
        if (!calibration || transform.lossyScale != Vector3.one)
            throw new InvalidOperationException("Assign expanded rig.json and use unit scale");
        rig = JsonUtility.FromJson<Rig>(calibration.text);
        if (rig.schema != "splat-rig/1" || rig.cameras == null || rig.fps <= 0 ||
            rig.count < 1 || rig.width < 1 || rig.height < 1)
            throw new InvalidDataException("Expected a calibrated splat-rig/1 take");
        views = new Camera[rig.cameras.Length];
        for (int i = 0; i < views.Length; ++i)
        {
            View v = rig.cameras[i];
            if (!Regex.IsMatch(v.name, @"^cam-[0-9]+$") || v.fx != v.fy ||
                v.cx != rig.width * .5f || v.cy != rig.height * .5f)
                throw new InvalidDataException("Expected centered square-pixel pinhole cameras");
            var q = v.qvec;
            var t = v.tvec;
            var inverse = Quaternion.Inverse(new Quaternion(q[1], q[2], q[3], q[0]));
            Camera cam = new GameObject(v.name).AddComponent<Camera>();
            views[i] = cam;
            cam.enabled = false;
            cam.transform.SetParent(transform, false);
            cam.transform.localPosition = Map(inverse * new Vector3(-t[0],-t[1],-t[2]));
            cam.transform.localRotation = Quaternion.LookRotation(Map(inverse * Vector3.forward),
                                                                 Map(inverse * Vector3.down));
            cam.aspect = (float)rig.width / rig.height;
            cam.fieldOfView = 2 * Mathf.Rad2Deg * Mathf.Atan(.5f * rig.height / v.fy);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.nearClipPlane = .01f;
            cam.allowMSAA = cam.allowHDR = false;
            cam.cullingMask = subjectLayers;
        }
        if (!captureOnStart) return;
        if (subjectLayers.value == 0) throw new InvalidOperationException("Set subjectLayers");
        initialTransform = transform.localToWorldMatrix;
        folder = Path.Combine(Application.persistentDataPath, "Splats", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "rig.json"), calibration.text);
        foreach (var cam in views) Directory.CreateDirectory(Path.Combine(folder, cam.name));
        target = new RenderTexture(rig.width, rig.height, 24, RenderTextureFormat.ARGB32,
                                   RenderTextureReadWrite.sRGB);
        target.Create();
        rgb = new Texture2D(rig.width, rig.height, TextureFormat.RGB24, false);
        oldDelta = Time.captureDeltaTime;
        Time.captureDeltaTime = 1 / rig.fps;
        recording = true;
        Debug.Log("Capturing into " + folder);
    }

    void LateUpdate()
    {
        if (!recording) return;
        try
        {
            if (transform.localToWorldMatrix != initialTransform)
                throw new InvalidOperationException("Keep the rig fixed");
            if (includeColliderDepth) Physics.SyncTransforms();
            foreach (Camera cam in views)
            {
                string stem = Path.Combine(folder, cam.name, index.ToString("D6"));
                var request = new RenderPipeline.StandardRequest { destination = target };
                if (!RenderPipeline.SupportsRenderRequest(cam, request))
                    throw new NotSupportedException("A URP renderer supporting StandardRequest is required");
                RenderPipeline.SubmitRenderRequest(cam, request);
                var previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = target;
                    rgb.ReadPixels(new Rect(0,0,rig.width,rig.height),0,0,false);
                    rgb.Apply(false);
                    File.WriteAllBytes(stem+".png", rgb.EncodeToPNG());
                }
                finally { RenderTexture.active = previous; }
                if (includeColliderDepth) WriteGeometry(cam, stem+".f32");
            }
            if (++index == rig.count)
            {
                File.WriteAllText(Path.Combine(folder, includeColliderDepth ? "complete" : "rgb-only"), index.ToString());
                StopCapture();
            }
        }
        catch { StopCapture(); throw; }
    }

    // Top-down, little-endian float32 (axial metres, rig-space normal XYZ in Blender axes).
    void WriteGeometry(Camera cam, string file)
    {
        using var writer = new BinaryWriter(new BufferedStream(File.Create(file)));
        for (int y=0; y<rig.height; ++y)
        for (int x=0; x<rig.width; ++x)
        {
            Ray ray = cam.ViewportPointToRay(new Vector3((x+.5f)/rig.width,1-(y+.5f)/rig.height,0));
            float z = 0;
            Vector3 n = Vector3.zero;
            if (Physics.Raycast(ray,out RaycastHit hit,cam.farClipPlane,subjectLayers,QueryTriggerInteraction.Ignore))
            {
                z = Vector3.Dot(cam.transform.forward, hit.point-cam.transform.position);
                n = Map(transform.InverseTransformDirection(hit.normal));
            }
            writer.Write(z); writer.Write(n.x); writer.Write(n.y); writer.Write(n.z);
        }
    }

    void StopCapture()
    {
        if (!recording) return;
        recording = false;
        Time.captureDeltaTime = oldDelta;
        target.Release();
        Destroy(target);
        Destroy(rgb);
    }
    void OnDisable() => StopCapture();
    void OnDestroy()
    {
        if (views != null) foreach (var cam in views) if (cam) Destroy(cam.gameObject);
    }
}
