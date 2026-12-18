Shader "RigsV6/Surface"
{
 SubShader
 {
  Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
  Pass
  {
   Cull Off ZTest LEqual ZWrite Off Blend One OneMinusSrcAlpha
   HLSLPROGRAM
   #pragma target 5.0
   #pragma multi_compile_local _ RIGS_COMPACT
   #pragma multi_compile_local _ RIGS_FOCUS
   #pragma multi_compile_local _ RIGS_MOTION
   #pragma multi_compile_local _ RIGS_INDEXED
   #pragma multi_compile_local _ RIGS_SOFT
   #pragma multi_compile_local _ RIGS_SILK
   #pragma multi_compile_local_vertex _ RIGS_MIP
   #pragma multi_compile_local_fragment _ RIGS_LAYERS
   #pragma vertex Vert
   #pragma fragment Frag
   #pragma multi_compile _ STEREO_INSTANCING_ON STEREO_MULTIVIEW_ON
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

   struct Splat {float4 pos;float4 major;float4 minor;float4 color;};
   StructuredBuffer<Splat> _SplatData;
   StructuredBuffer<uint2> _Order;
   #if defined(RIGS_SILK)
   StructuredBuffer<uint2> _SoftColor;
   #endif
   Texture2DArray<float4> _Probe;
   SamplerState sampler_Probe;
   float4x4 _Clip0, _Clip1;
   float4 _Camera0, _Camera1, _ScreenSizeRigs;
   float _Flow;
   float _TransitionTime,_FadeDuration,_Surface,_Core,_Fitted;
   float _MovieRadius;
   uint _RowCapacity;
   struct Input {uint id:SV_VertexID; uint instanceID:SV_InstanceID;};
   struct Output {
     float4 pos:SV_POSITION;
     float2 uv:TEXCOORD0;
     half4 color:TEXCOORD1;
     #if defined(RIGS_SILK)
       float2 otherUV:TEXCOORD2;
       half3 correction:TEXCOORD3;
     #endif
     UNITY_VERTEX_OUTPUT_STEREO
   };
   float3 ProbeColor(Splat s,float3 n,float3 dir)
   {
     float3 ray=reflect(dir,n);
     float2 st=float2(atan2(ray.y,ray.x)/6.28318530718,asin(clamp(ray.z,-1.,1.))/3.14159265359)+.5;
     float bin=clamp((-dot(n,dir)-.2)*5.,0.,4.);
     float index=s.major.w*5.+floor(bin);
     float3 a=_Probe.SampleLevel(sampler_Probe,float3(st,index),0).rgb;
     float3 b=_Probe.SampleLevel(sampler_Probe,float3(st,min(index+1.,s.major.w*5.+4.)),0).rgb;
     return saturate(s.color.rgb+6.*s.minor.w*lerp(a*a,b*b,frac(bin)));
   }
   float PageWeight(float stamp)
   {
     float t=saturate((_TransitionTime-abs(stamp))/_FadeDuration);
     float eased=t*t*(3.-2.*t);
     float f=lerp(eased,t,.76*_Flow);
     return stamp<0?1.-f:f;
   }
   Output Vert(Input input)
   {
     Output o=(Output)0;
     UNITY_SETUP_INSTANCE_ID(input);
     UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
     uint eye=0,idx=input.instanceID;
     #if defined(UNITY_STEREO_INSTANCING_ENABLED)
       eye=unity_StereoEyeIndex;idx>>=1;
     #elif defined(UNITY_STEREO_MULTIVIEW_ENABLED)
       eye=unity_StereoEyeIndex;
     #endif
     #if defined(RIGS_INDEXED)
       idx=input.id>>2;
     #endif
     float4x4 vp=eye==0?_Clip0:_Clip1;
     float4 cam=eye==0?_Camera0:_Camera1;
     o.pos=float4(2.,2.,2.,1.);
     if(idx>=_RowCapacity)return o;
     uint row=_Order[idx].y;
     if(row>=_RowCapacity)return o;
     Splat s=_SplatData[row];
     float4 p=mul(vp,float4(s.pos.xyz,1));
     float3 a=s.major.xyz,b=s.minor.xyz;
     float sigma=max(length(a),length(b));
     float nearLimit=cam.w*max(.01,4.*sigma);
     o.pos=float4(2.,2.,2.,1.);
     if(p.w<=nearLimit || sigma<=1e-10)return o;
     float3 n=normalize(cross(a,b));
     float3x3 axes=float3x3(a,b,n*s.pos.w);
     float3 dx=mul(axes,vp[0].xyz-vp[3].xyz*(p.x/p.w))*(.5*_ScreenSizeRigs.x/p.w);
     float3 dy=mul(axes,vp[1].xyz-vp[3].xyz*(p.y/p.w))*(.5*_ScreenSizeRigs.y/p.w);
     float x=sqrt(dot(dx,dx)+.25),y=dot(dx,dy)/x,z=sqrt(max(.25,dot(dy,dy)+.25-y*y));
     #if defined(RIGS_MIP)
       // Conserve energy when the pixel filter widens subpixel splats.
       float before=max(0.,dot(dx,dx)*dot(dy,dy)-dot(dx,dy)*dot(dx,dy));
       s.color.w*=sqrt(before)/max(1e-6,x*z);
     #endif
     float extent=max(x,length(float2(y,z)))/min(_ScreenSizeRigs.x,_ScreenSizeRigs.y);
     float stretched=extent;
     if(_Flow>0){
       // Perspective stretches a splat towards the edge of the view, so large sky splats would
       // fade in and out as the head turns. Distant ones are limited by their angular size.
       float range=length(s.pos.xyz-cam.xyz);
       float angular=max(sigma,s.pos.w)/range*.5*_ScreenSizeRigs.y*length(vp[1].xyz)/length(vp[3].xyz)/min(_ScreenSizeRigs.x,_ScreenSizeRigs.y);
       extent=lerp(extent,min(extent,angular),smoothstep(8.,12.,range));
     }
     if(extent>=.15||stretched>=.6)return o;
     float fade=smoothstep(nearLimit,1.5*nearLimit,p.w)*(1.-smoothstep(.085,.15,extent))*(1.-smoothstep(.4,.6,stretched));
     // Two triangles per Gaussian. The same sorted ID is used by both eyes.
     #if defined(RIGS_INDEXED)
       uint corner=input.id&3;
     #else
       uint corner=input.id==3?2:(input.id==4?1:(input.id==5?3:input.id));
     #endif
     #if defined(RIGS_COMPACT)
       // Avoid shading the faint outer corners of the largest quads.
       float radius=min(2.22,sqrt(max(.0,2.*log(max(s.color.w*fade*50.,1.)))));
       #if defined(RIGS_FOCUS)
         float2 uv=p.xy/p.w;
         float edge=smoothstep(.04,.44,dot(uv,uv));
         radius=min(radius,2.22-.14*edge);
       #endif
       if(_Surface>.5){
         // Compensate for trimmed tails while retaining the fine Gaussian core.
         float major=max(x,length(float2(y,z)));
         float trim=smoothstep(1.25,8.,major);
         float size=1.+(_Surface>1.5?.10:0.)*trim;
         if(_Surface>2.5){
           // Coarser pages need more overlap as their projected samples shrink.
           // Retain original sizing for leaf splats, silhouettes and sky.
           float tier=-s.major.w-1.;
           float coarse=saturate(1.-tier*.40);
           float distanceWeight=smoothstep(1.5,10.,length(s.pos.xyz-cam.xyz));
           float small=1.-smoothstep(3.,16.,major);
           size+=coarse*small*(.04+.13*distanceWeight);
         }
         // Levels fitted to renders of the scan already have their final size and opacity.
         if(_Fitted>0){size=_Fitted;trim=0;}
         x*=size;y*=size;z*=size;
         float cap=_Surface>1.5?1.97:2.10;
         radius=min(radius,cap);
         fade*=1.+.12*trim;
       }
       #if defined(RIGS_INDEXED)
         // Bound fragments by post-fade opacity. Keep the same projected covariance.
         float visibility=1.;
         if(s.minor.w!=0){
           visibility=PageWeight(s.minor.w);
         }
         float opacity=saturate(s.color.w*fade*visibility);
         #if defined(RIGS_SOFT)
           // Hold the footprint fixed throughout a transition. A shrinking
           // rectangle would look like a moving tile even at constant depth.
           if(opacity<.001)return o;
           radius=2.18;
           if(_Fitted>0)radius=min(2.18,sqrt(max(0.,2.29*log(max(opacity*60.,1.)))));
           if(_Flow>0 && s.minor.w!=0){
             // When two layers overlap, compensate for source-over attenuation.
             float peak=saturate(s.color.w*fade);
             float mixAlpha=.55*peak*4.*visibility*(1.-visibility);
             fade=peak/max(.0001,s.color.w)*2./(1.+sqrt(1.-mixAlpha));
           }else fade*=1.+.18*visibility*(1.-visibility);
         #else
         #if defined(RIGS_MIP)
           if(opacity<.004)return o;
         #else
           if(opacity<.012)return o;
         #endif
         float bound=sqrt(max(0.,2.*log(max(opacity*43.,1.))));
         float trimmed=min(radius,min(_Surface>1.5?1.95:2.045,max(.6,bound)));
         #if defined(RIGS_MIP)
           radius=min(_MovieRadius,sqrt(max(0.,2.*log(max(opacity*255.,1.)))));
         #else
         fade*=1.+min(.045,.20*(radius-trimmed));
         radius=trimmed;
         #endif
         #endif
       #endif
       if(radius<=.01)return o;
     #else
       float radius=3.;
     #endif
     o.uv=float2((corner&1)!=0?radius:-radius,(corner&2)!=0?radius:-radius);
     p.xy+=float2(x*o.uv.x,y*o.uv.x+z*o.uv.y)*_ScreenSizeRigs.zw*p.w;
     o.pos=p;
     float3 rgb;
     #if defined(RIGS_COMPACT) && defined(UNITY_COLORSPACE_GAMMA)
       rgb=s.color.rgb;
     #else
     if(s.major.w<0)rgb=SRGBToLinear(s.color.rgb);
     else rgb=ProbeColor(s,n,normalize(s.pos.xyz-cam.xyz));
     #if defined(UNITY_COLORSPACE_GAMMA)
       rgb=LinearToSRGB(rgb);
     #endif
     #endif
     #if defined(RIGS_MOTION)
       if(s.minor.w!=0){
         fade*=PageWeight(s.minor.w);
       }
     #endif
     o.color=half4(rgb,saturate(s.color.w*fade));
     #if defined(RIGS_INDEXED)
       // Color and opacity are constant over the quad. Premultiply once per corner.
       o.color.rgb*=o.color.a;
     #endif
     #if defined(RIGS_SILK)
       uint2 pairData=_SoftColor[idx];
       if(pairData.y!=0){
         Splat back=_SplatData[pairData.x];
         float4 bp=mul(vp,float4(back.pos.xyz,1));
         float3 ba=back.major.xyz,bb=back.minor.xyz;
         float limit=cam.w*max(.01,4.*max(length(ba),length(bb)));
         if(bp.w>limit){
           float3x3 basis=float3x3(ba,bb,normalize(cross(ba,bb))*back.pos.w);
           float3 sx=mul(basis,vp[0].xyz-vp[3].xyz*(bp.x/bp.w))*(.5*_ScreenSizeRigs.x/bp.w);
           float3 sy=mul(basis,vp[1].xyz-vp[3].xyz*(bp.y/bp.w))*(.5*_ScreenSizeRigs.y/bp.w);
           float bx=sqrt(dot(sx,sx)+.25),by=dot(sx,sy)/bx,bz=sqrt(max(.25,dot(sy,sy)+.25-by*by));
           float major=max(bx,length(float2(by,bz)));
           float trim=smoothstep(1.25,8.,major);
           float size=1.+.10*trim+saturate(1.+(back.major.w+1.)*.40)*(1.-smoothstep(3.,16.,major))*(.04+.13*smoothstep(1.5,10.,length(back.pos.xyz-cam.xyz)));
           float2 delta=(p.xy/p.w-bp.xy/bp.w)*(.5*_ScreenSizeRigs.xy/size);
           o.otherUV=float2(delta.x/bx,(delta.y-by*delta.x/bx)/bz);
           float vis=back.minor.w==0?1.:PageWeight(back.minor.w);
           float peak=saturate(back.color.w*(1.+.12*trim)*smoothstep(limit,1.5*limit,bp.w)*(1.-smoothstep(.085,.15,major/min(_ScreenSizeRigs.x,_ScreenSizeRigs.y))));
           float alpha=peak*vis*2./(1.+sqrt(1.-.55*peak*4.*vis*(1.-vis)));
           float3 bg=back.color.rgb;
           #if !defined(UNITY_COLORSPACE_GAMMA)
             bg=SRGBToLinear(bg);
           #endif
           o.correction=(bg-rgb)*(o.color.a*alpha*asfloat(pairData.y));
         }
       }
     #endif
     return o;
   }
   half4 Frag(Output input):SV_Target
   {
     #if defined(RIGS_LAYERS)
       // Zero source alpha makes this pass additive with the standard blend state.
       return half4(1.,0,0,0);
     #endif
     #if defined(RIGS_INDEXED)
       #if defined(RIGS_SOFT)
         // Compact radial kernel. Both value and derivative reach zero
         // before crossing the projected quad edge, for either eye.
         float d=dot(input.uv,input.uv);
         half w=1.-smoothstep(3.2,2.18*2.18,d);
         half kernel=w*(half)exp2(-.63*d);
         // Strengthen the core while preserving peak opacity and soft tails.
         kernel+=_Core*kernel*kernel*(1.-kernel);
         #if defined(RIGS_SILK)
           float d2=dot(input.otherUV,input.otherUV);
           input.color.rgb+=input.correction*((1.-smoothstep(3.2,2.18*2.18,d2))*exp2(-.63*d2));
         #endif
         return input.color*kernel;
       #else
         return input.color*(half)exp2(-.72134752*dot(input.uv,input.uv));
       #endif
     #else
     half alpha=input.color.a*exp(-.5*dot(input.uv,input.uv));
     #if !defined(RIGS_COMPACT)
       clip(alpha-.0039);
     #endif
     return half4(input.color.rgb*alpha,alpha);
     #endif
   }
   ENDHLSL
  }
 }
}
