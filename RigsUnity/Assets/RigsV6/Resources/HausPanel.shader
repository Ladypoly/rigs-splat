Shader "RigsV6/HausPanel" {
 Properties { _MainTex("Text glyphs",2D)="black"{} _LabelTex("Label glyphs",2D)="black"{} _LogoTex("Logo",2D)="black"{} }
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
 TEXTURE2D(_LabelTex); SAMPLER(sampler_LabelTex);
 TEXTURE2D(_LogoTex); SAMPLER(sampler_LogoTex);
 // uv.x below zero is a flat fill. Otherwise uv.z picks 0 text, 1 label, 2 logo or 3 rounded shape.
 // A shape has its corner radius in uv.x and outline width in uv.y, with its position and half size in box.
 struct V {float4 pos:POSITION;half4 color:COLOR;float4 uv:TEXCOORD0;float4 box:TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID};
 struct O {float4 pos:SV_POSITION;half4 color:COLOR;float4 uv:TEXCOORD0;float4 box:TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO};
 O vert(V i){
    O o=(O)0;
    UNITY_SETUP_INSTANCE_ID(i);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.pos=TransformObjectToHClip(i.pos.xyz);o.color=i.color;o.uv=i.uv;o.box=i.box;return o;
 }
 half4 frag(O i):SV_Target{
    half text=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv.xy).a;
    half label=SAMPLE_TEXTURE2D(_LabelTex,sampler_LabelTex,i.uv.xy).a;
    half logo=SAMPLE_TEXTURE2D(_LogoTex,sampler_LogoTex,i.uv.xy).a;
    float2 q=abs(i.box.xy)-i.box.zw+i.uv.x;
    float d=length(max(q,0))+min(max(q.x,q.y),0)-i.uv.x;
    float w=max(fwidth(d),.0001);
    float shape=saturate(.5-d/w);
    if(i.uv.y>0)shape*=saturate(.5+(d+i.uv.y)/w);
    half a=i.uv.x<0?1:i.uv.z>2.5?shape:i.uv.z>1.5?logo:i.uv.z>.5?label:text;
    return half4(i.color.rgb,i.color.a*a);
 }
 ENDHLSL
 }
 }
}
