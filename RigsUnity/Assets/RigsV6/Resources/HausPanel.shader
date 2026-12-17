Shader "RigsV6/HausPanel" {
 Properties { _MainTex("Glyphs",2D)="white"{} }
 SubShader {
 Tags { "Queue"="Transparent+490" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
 Pass {
 Cull Off ZWrite Off ZTest Always Blend SrcAlpha OneMinusSrcAlpha
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #pragma multi_compile _ STEREO_INSTANCING_ON STEREO_MULTIVIEW_ON
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
 struct V {float4 pos:POSITION;half4 color:COLOR;float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID};
 struct O {float4 pos:SV_POSITION;half4 color:COLOR;float2 uv:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO};
 O vert(V i){
    O o=(O)0;
    UNITY_SETUP_INSTANCE_ID(i);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.pos=TransformObjectToHClip(i.pos.xyz);o.color=i.color;o.uv=i.uv;return o;
 }
 half4 frag(O i):SV_Target{
    half a=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv).a;
    return half4(i.color.rgb,i.uv.x<0?1:a);
 }
 ENDHLSL
 }
 }
}
