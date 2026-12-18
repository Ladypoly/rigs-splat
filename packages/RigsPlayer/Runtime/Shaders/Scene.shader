Shader "RigsV6/Scene"
{
 // One draw for several players whose splats share one sorted list. The look of every kind of clip must match
 // Splat.shader, which draws a player on its own; SceneTests compares the two.
 SubShader
 {
  Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
  Pass
  {
   Cull Off ZTest LEqual ZWrite Off Blend One OneMinusSrcAlpha
   HLSLPROGRAM
   #pragma target 5.0
   #pragma vertex Vert
   #pragma fragment Frag
   #pragma multi_compile _ STEREO_INSTANCING_ON STEREO_MULTIVIEW_ON
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

   struct Splat {float4 pos;float4 major;float4 minor;float4 color;};
   StructuredBuffer<Splat> _SplatData;
   StructuredBuffer<uint2> _Order;
   // One entry per player, 64 at most. Rows stay in the space of their own clip.
   float4x4 _Clip0[64],_Clip1[64];
   float4 _Camera0[64],_Camera1[64];
   float4 _Player[64]; // kind, opacity, radius of curve movies
   float4 _Spatial[64]; // clock, fade duration, surface class, fitted size
   float4 _ScreenSizeRigs;
   uint _RowCapacity;
   #define FULL 0      // surface clip, or a still scan with fine detail
   #define STILL 1
   #define FRAMES 2
   #define CURVES 3
   #define SPATIAL 4
   struct Input {uint id:SV_VertexID; uint instanceID:SV_InstanceID;};
   struct Output {
     float4 pos:SV_POSITION;
     float3 uv:TEXCOORD0; // z: how much of the soft edge of spatial scans applies
     half4 color:TEXCOORD1;
     UNITY_VERTEX_OUTPUT_STEREO
   };
   Output Vert(Input input)
   {
     Output o=(Output)0;
     UNITY_SETUP_INSTANCE_ID(input);
     UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
     uint eye=0,idx=input.id>>2,corner=input.id&3;
     #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED)
       eye=unity_StereoEyeIndex;
     #endif
     o.pos=float4(2.,2.,2.,1.);
     if(idx>=_RowCapacity)return o;
     uint row=_Order[idx].y,slot=(row>>24)&63u;
     row&=0xffffffu;
     if(row>=_RowCapacity)return o;
     Splat s=_SplatData[row];
     float4x4 vp=eye==0?_Clip0[slot]:_Clip1[slot];
     float4 cam=eye==0?_Camera0[slot]:_Camera1[slot];
     float4 info=_Player[slot];
     int kind=(int)info.x;
     float4 p=mul(vp,float4(s.pos.xyz,1));
     float3 a=s.major.xyz,b=s.minor.xyz;
     float sigma=max(length(a),length(b));
     float nearLimit=cam.w*max(.01,4.*sigma);
     if(p.w<=nearLimit || sigma<=1e-10)return o;
     float3 n=normalize(cross(a,b));
     float3x3 axes=float3x3(a,b,n*s.pos.w);
     float3 dx=mul(axes,vp[0].xyz-vp[3].xyz*(p.x/p.w))*(.5*_ScreenSizeRigs.x/p.w);
     float3 dy=mul(axes,vp[1].xyz-vp[3].xyz*(p.y/p.w))*(.5*_ScreenSizeRigs.y/p.w);
     float x=sqrt(dot(dx,dx)+.25),y=dot(dx,dy)/x,z=sqrt(max(.25,dot(dy,dy)+.25-y*y));
     if(kind==CURVES){
       float before=max(0.,dot(dx,dx)*dot(dy,dy)-dot(dx,dy)*dot(dx,dy));
       s.color.w*=sqrt(before)/max(1e-6,x*z);
     }
     float major=max(x,length(float2(y,z)));
     float extent=major/min(_ScreenSizeRigs.x,_ScreenSizeRigs.y),stretched=extent;
     float range=length(s.pos.xyz-cam.xyz);
     if(kind==SPATIAL){
       float angular=max(sigma,s.pos.w)/range*.5*_ScreenSizeRigs.y*length(vp[1].xyz)/length(vp[3].xyz)/min(_ScreenSizeRigs.x,_ScreenSizeRigs.y);
       extent=lerp(extent,min(extent,angular),smoothstep(8.,12.,range));
     }
     if(extent>=.15||stretched>=.6)return o;
     float fade=smoothstep(nearLimit,1.5*nearLimit,p.w)*(1.-smoothstep(.085,.15,extent))*(1.-smoothstep(.4,.6,stretched));
     float radius;
     if(kind==SPATIAL){
       float4 state=_Spatial[slot];
       if(state.z>.5){
         float trim=smoothstep(1.25,8.,major);
         float size=1.+(state.z>1.5?.10:0.)*trim;
         if(state.z>2.5){
           float tier=-s.major.w-1.;
           float coarse=saturate(1.-tier*.40);
           float distanceWeight=smoothstep(1.5,10.,range);
           float small=1.-smoothstep(3.,16.,major);
           size+=coarse*small*(.04+.13*distanceWeight);
         }
         if(state.w>0){size=state.w;trim=0;}
         x*=size;y*=size;z*=size;
         fade*=1.+.12*trim;
       }
       float visibility=1.;
       if(s.minor.w!=0){
         float t=saturate((state.x-abs(s.minor.w))/state.y);
         float f=lerp(t*t*(3.-2.*t),t,.76);
         visibility=s.minor.w<0?1.-f:f;
       }
       float opacity=saturate(s.color.w*fade*visibility);
       if(opacity<.001)return o;
       radius=2.18;
       if(state.w>0)radius=min(2.18,sqrt(max(0.,2.29*log(max(opacity*60.,1.)))));
       if(s.minor.w!=0){
         float peak=saturate(s.color.w*fade);
         float mixAlpha=.55*peak*4.*visibility*(1.-visibility);
         fade=peak/max(.0001,s.color.w)*2./(1.+sqrt(1.-mixAlpha));
       }
       fade*=visibility;
     }else if(kind==CURVES){
       float opacity=saturate(s.color.w*fade);
       if(opacity<.004)return o;
       radius=min(info.z,sqrt(max(0.,2.*log(max(opacity*255.,1.)))));
     }else if(kind==FRAMES){
       float opacity=saturate(s.color.w*fade);
       if(opacity<.012)return o;
       radius=min(2.22,sqrt(max(0.,2.*log(max(s.color.w*fade*50.,1.)))));
       float trimmed=min(radius,min(2.045,max(.6,sqrt(max(0.,2.*log(max(opacity*43.,1.)))))));
       fade*=1.+min(.045,.20*(radius-trimmed));
       radius=trimmed;
     }else if(kind==STILL)radius=min(2.22,sqrt(max(0.,2.*log(max(s.color.w*fade*50.,1.)))));
     else radius=min(3.,sqrt(max(0.,2.*log(max(s.color.w*fade*255.,1.)))));
     if(radius<=.01)return o;
     float2 uv=float2((corner&1)!=0?radius:-radius,(corner&2)!=0?radius:-radius);
     p.xy+=float2(x*uv.x,y*uv.x+z*uv.y)*_ScreenSizeRigs.zw*p.w;
     o.pos=p;
     // The fragment stage has one falloff. Other kinds than spatial scans are steeper, so their coordinates stretch.
     o.uv=kind==SPATIAL?float3(uv,1.):float3(uv*1.07005,0.);
     float3 rgb=s.color.rgb;
     // Surface clips carry linear colour.
     #if defined(UNITY_COLORSPACE_GAMMA)
       if(s.major.w>=0)rgb=LinearToSRGB(rgb);
     #else
       if(s.major.w<0)rgb=SRGBToLinear(rgb);
     #endif
     float alpha=saturate(s.color.w*fade)*info.y;
     o.color=half4(rgb*alpha,alpha);
     return o;
   }
   half4 Frag(Output input):SV_Target
   {
     float d=dot(input.uv.xy,input.uv.xy);
     half w=1.-(half)input.uv.z*smoothstep(3.2,2.18*2.18,d);
     return input.color*(w*(half)exp2(-.63*d));
   }
   ENDHLSL
  }
 }
}
