using System;
using UnityEngine;

namespace RigsV6
{
    // Smaller versions of a still scan for scenes with several players. Every level has half the splats of the one
    // before. Group g of 64 splats stands for groups 2g and 2g+1 of the finer level, so any group can be swapped for its
    // two finer ones on its own, and the splat count follows a budget in small steps.
    internal sealed class SplatLevels
    {
        internal readonly int[] start,count;   // first record and splats of every level, finest first
        internal readonly Vector3[][] mid,half; // box of every group
        internal uint[] rows;                  // records of the levels after the first
        internal int Top=>count.Length-1;
        SplatLevels(int levels){start=new int[levels];count=new int[levels];mid=new Vector3[levels][];half=new Vector3[levels][];}

        internal static SplatLevels Build(uint[] source,int n,int rest,Vector4[] bounds){
            int levels=1;
            for(int k=n;k>64;k=(k+1)/2)levels++;
            var result=new SplatLevels(levels);
            int stride=9+(rest+1)/2,colors=3+rest;
            for(int l=0,k=n,at=0;l<levels;l++,k=(k+1)/2){
                result.start[l]=at;result.count[l]=k;at+=k;
                result.mid[l]=new Vector3[(k+63)/64];result.half[l]=new Vector3[(k+63)/64];
            }
            for(int g=0;g<result.mid[0].Length;g++){
                result.mid[0][g]=(bounds[2*g]+bounds[2*g+1])*.5f;result.half[0][g]=(bounds[2*g+1]-bounds[2*g])*.5f;
            }
            result.rows=new uint[(result.start[levels-1]+result.count[levels-1]-n)*stride];
            if(levels==1)return result;
            var a=new Shape[n];var ca=new float[n*colors];
            for(int i=0;i<n;i++)a[i]=Read(source,i*stride,ca,i*colors,colors);
            var b=new Shape[(n+1)/2];var cb=new float[b.Length*colors];
            var used=new bool[128];
            for(int l=1;l<levels;l++){
                int fine=result.count[l-1],next=0;
                for(int block=0;block<fine;block+=128){
                    int size=Math.Min(128,fine-block);
                    Array.Clear(used,0,size);
                    var lo=Vector3.positiveInfinity;var hi=Vector3.negativeInfinity;
                    int group=next/64;
                    for(int i=0;i<size;i++){
                        if(used[i])continue;
                        used[i]=true;
                        // The nearest free neighbour of a similar colour.
                        ref var p=ref a[block+i];
                        int best=-1,c0=(block+i)*colors;float low=float.PositiveInfinity;
                        for(int j=i+1;j<size;j++){
                            if(used[j])continue;
                            ref var q=ref a[block+j];
                            float x=p.x-q.x,y=p.y-q.y,z=p.z-q.z;int c1=(block+j)*colors;
                            float r=ca[c0]-ca[c1],g=ca[c0+1]-ca[c1+1],u=ca[c0+2]-ca[c1+2];
                            float cost=(x*x+y*y+z*z+.1f*(p.Trace+q.Trace))*(1+.6f*(r*r+g*g+u*u));
                            if(cost<low){low=cost;best=j;}
                        }
                        if(best<0){b[next]=p;Array.Copy(ca,c0,cb,next*colors,colors);}
                        else{
                            used[best]=true;
                            ref var q=ref a[block+best];
                            float m=p.mass+q.mass,t=m>0?q.mass/m:.5f;
                            b[next]=Merge(p,q,t);
                            for(int k=0,c1=(block+best)*colors;k<colors;k++)cb[next*colors+k]=Mathf.Lerp(ca[c0+k],ca[c1+k],t);
                        }
                        var reach=Write(ref b[next],cb,next*colors,colors,result.rows,(result.start[l]-n+next)*stride);
                        var at=new Vector3(b[next].x,b[next].y,b[next].z);
                        lo=Vector3.Min(lo,at-reach);hi=Vector3.Max(hi,at+reach);
                        next++;
                    }
                    result.mid[l][group]=(lo+hi)*.5f;result.half[l][group]=(hi-lo)*.5f;
                }
                (a,b)=(b,a);(ca,cb)=(cb,ca);
            }
            return result;
        }
        // Centre, covariance and covered area times opacity.
        struct Shape
        {
            public float x,y,z,xx,xy,xz,yy,yz,zz,mass;
            public float Trace=>xx+yy+zz;
        }
        static Shape Merge(in Shape p,in Shape q,float t){
            float s=1-t,w=s*t,x=q.x-p.x,y=q.y-p.y,z=q.z-p.z;
            return new Shape{x=p.x+t*x,y=p.y+t*y,z=p.z+t*z,
                xx=s*p.xx+t*q.xx+w*x*x,xy=s*p.xy+t*q.xy+w*x*y,xz=s*p.xz+t*q.xz+w*x*z,
                yy=s*p.yy+t*q.yy+w*y*y,yz=s*p.yz+t*q.yz+w*y*z,zz=s*p.zz+t*q.zz+w*z*z,mass=p.mass+q.mass};
        }
        static float Half(uint[] rows,int d,int i)=>Mathf.HalfToFloat((ushort)(rows[d+(i>>1)]>>(16*(i&1))));
        static float Area(float a,float b,float c)=>a*b+b*c+a*c;
        static Shape Read(uint[] rows,int d,float[] color,int at,int colors){
            float F(int k)=>BitConverter.Int32BitsToSingle(unchecked((int)rows[d+k]));
            float Q(int k)=>(short)(rows[d+3+(k>>1)]>>(16*(k&1)))/32767f;
            float w=Q(0),x=Q(1),y=Q(2),z=Q(3),s=2/Mathf.Max(1e-12f,w*w+x*x+y*y+z*z);
            var a=new Vector3(1-s*(y*y+z*z),s*(x*y+z*w),s*(x*z-y*w));
            var b=new Vector3(s*(x*y-z*w),1-s*(x*x+z*z),s*(y*z+x*w));
            var c=new Vector3(s*(x*z+y*w),s*(y*z-x*w),1-s*(x*x+y*y));
            float u=Mathf.Exp(Half(rows,d,10)),v=Mathf.Exp(Half(rows,d,11)),t=Mathf.Exp(Half(rows,d,12)),opacity=Half(rows,d,13);
            for(int k=0;k<colors;k++)color[at+k]=Half(rows,d,k<3?14+k:15+k);
            float mass=opacity*Area(u,v,t);u*=u;v*=v;t*=t;
            return new Shape{x=F(0),y=F(1),z=F(2),mass=mass,
                xx=u*a.x*a.x+v*b.x*b.x+t*c.x*c.x,xy=u*a.x*a.y+v*b.x*b.y+t*c.x*c.y,xz=u*a.x*a.z+v*b.x*b.z+t*c.x*c.z,
                yy=u*a.y*a.y+v*b.y*b.y+t*c.y*c.y,yz=u*a.y*a.z+v*b.y*b.z+t*c.y*c.z,zz=u*a.z*a.z+v*b.z*b.z+t*c.z*c.z};
        }
        // Returns how far the splat reaches along each axis.
        static Vector3 Write(ref Shape p,float[] color,int at,int colors,uint[] rows,int d){
            Axes(p,out var a,out var b,out var size);
            float u=Mathf.Sqrt(Mathf.Max(size.x,1e-14f)),v=Mathf.Sqrt(Mathf.Max(size.y,1e-14f)),t=Mathf.Sqrt(Mathf.Max(size.z,1e-14f));
            // Keep the light that the two blocked. What does not fit under full opacity widens the splat a little.
            float opacity=p.mass/Area(u,v,t);
            if(opacity>1){float grow=Mathf.Min(Widest,Mathf.Sqrt(opacity));u*=grow;v*=grow;opacity=1;}
            var c=Vector3.Cross(a,b);
            // Columns of the rotation to a quaternion, the largest part first.
            float w,x,y,z,trace=a.x+b.y+c.z;
            if(trace>0){float s=.5f/Mathf.Sqrt(trace+1);w=.25f/s;x=(b.z-c.y)*s;y=(c.x-a.z)*s;z=(a.y-b.x)*s;}
            else if(a.x>b.y&&a.x>c.z){float s=2*Mathf.Sqrt(Mathf.Max(1e-12f,1+a.x-b.y-c.z));w=(b.z-c.y)/s;x=.25f*s;y=(b.x+a.y)/s;z=(c.x+a.z)/s;}
            else if(b.y>c.z){float s=2*Mathf.Sqrt(Mathf.Max(1e-12f,1+b.y-a.x-c.z));w=(c.x-a.z)/s;x=(b.x+a.y)/s;y=.25f*s;z=(c.y+b.z)/s;}
            else{float s=2*Mathf.Sqrt(Mathf.Max(1e-12f,1+c.z-a.x-b.y));w=(a.y-b.x)/s;x=(c.x+a.z)/s;y=(c.y+b.z)/s;z=.25f*s;}
            float unit=32767/Mathf.Sqrt(w*w+x*x+y*y+z*z);
            uint S(float q)=>(uint)(ushort)(short)Mathf.Clamp(Mathf.RoundToInt(q*unit),-32767,32767);
            uint H(float q)=>Mathf.FloatToHalf(q);
            uint B(float q)=>unchecked((uint)BitConverter.SingleToInt32Bits(q));
            rows[d]=B(p.x);rows[d+1]=B(p.y);rows[d+2]=B(p.z);
            rows[d+3]=S(w)|S(x)<<16;rows[d+4]=S(y)|S(z)<<16;
            rows[d+5]=H(Mathf.Log(u))|H(Mathf.Log(v))<<16;rows[d+6]=H(Mathf.Log(t))|H(opacity)<<16;
            rows[d+7]=H(color[at])|H(color[at+1])<<16;rows[d+8]=H(color[at+2]);
            for(int k=3;k<colors;k++)rows[d+((15+k)>>1)]|=H(color[at+k])<<(16*((15+k)&1));
            return 2*new Vector3(Mathf.Sqrt(Mathf.Max(0,p.xx)),Mathf.Sqrt(Mathf.Max(0,p.yy)),Mathf.Sqrt(Mathf.Max(0,p.zz)));
        }
        internal static float Widest=1.2f;
        // Eigenvectors of the covariance by Jacobi rotations, widest first.
        static void Axes(in Shape p,out Vector3 a,out Vector3 b,out Vector3 size){
            float xx=p.xx,yy=p.yy,zz=p.zz,xy=p.xy,xz=p.xz,yz=p.yz;
            var u=Vector3.right;var v=Vector3.up;var w=Vector3.forward;
            static void Turn(ref float pp,ref float qq,ref float pq,ref float pr,ref float qr,ref Vector3 p,ref Vector3 q){
                if(Math.Abs(pq)<=1e-9f*(Math.Abs(pp)+Math.Abs(qq)))return;
                float h=(qq-pp)/(2*pq),t=Math.Sign(h)/(Math.Abs(h)+Mathf.Sqrt(h*h+1));
                if(h==0)t=1;
                float c=1/Mathf.Sqrt(t*t+1),s=t*c;
                pp-=t*pq;qq+=t*pq;pq=0;
                (pr,qr)=(c*pr-s*qr,s*pr+c*qr);(p,q)=(c*p-s*q,s*p+c*q);
            }
            for(int i=0;i<5;i++){
                Turn(ref xx,ref yy,ref xy,ref xz,ref yz,ref u,ref v);
                Turn(ref xx,ref zz,ref xz,ref xy,ref yz,ref u,ref w);
                Turn(ref yy,ref zz,ref yz,ref xy,ref xz,ref v,ref w);
            }
            if(xx<yy){(xx,yy)=(yy,xx);(u,v)=(v,u);}
            if(yy<zz){(yy,zz)=(zz,yy);(v,w)=(w,v);}
            if(xx<yy){(xx,yy)=(yy,xx);(u,v)=(v,u);}
            a=u.normalized;b=(v-Vector3.Dot(v,a)*a).normalized;size=new Vector3(xx,yy,zz);
        }

        // ---- Choosing groups --------------------------------------------------------------------------------------

        int[] seen=new int[16],finer=new int[16];
        static int[] Fit(int[] list,int n)=>list.Length>=n?list:new int[Math.Max(n,2*list.Length)];
        // Spreads the order in which groups refine over the whole object.
        static uint Rank(uint g){g*=0x9e3779b1;g^=g>>15;return g*0x85ebca77;}
        // Writes one row per group (first record, kind, splats, first splat) and returns the splats. The finest groups
        // that fit the budget win. Only groups in view count.
        internal int Cut(int budget,in SplatFrustum left,in SplatFrustum right,uint[] cut,ref int at){
            int l=Top,n=0,total=0;
            seen=Fit(seen,mid[l].Length);
            for(int g=0;g<mid[l].Length;g++)if(Sees(l,g,left,right)){seen[n++]=g;total+=Size(l,g);}
            while(l>0&&n>0){
                int m=0,sum=0;
                finer=Fit(finer,2*n);
                for(int i=0;i<n;i++)for(int g=2*seen[i];g<Math.Min(2*seen[i]+2,mid[l-1].Length);g++)
                    if(Sees(l-1,g,left,right)){finer[m++]=g;sum+=Size(l-1,g);}
                if(sum>budget)break;
                (seen,finer)=(finer,seen);n=m;total=sum;l--;
            }
            int first=0;
            void Add(int level,int g,uint[] rows,ref int k){
                int size=Size(level,g);
                rows[k++]=(uint)(start[level]+64*g);rows[k++]=2;rows[k++]=(uint)size;rows[k++]=(uint)first;
                first+=size;
            }
            // Between two levels, part of the groups refine. The share follows the budget, the order is fixed.
            uint limit=0;
            if(l>0&&n>0&&budget>total)limit=(uint)(Math.Min(1,(budget-total)/(double)Math.Max(1,total))*uint.MaxValue);
            for(int i=0;i<n;i++){
                int g=seen[i];
                if(limit>0&&Rank((uint)g)<limit){
                    int add=0;
                    for(int k=2*g;k<Math.Min(2*g+2,mid[l-1].Length);k++)if(Sees(l-1,k,left,right))add+=Size(l-1,k);
                    if(total+add-Size(l,g)<=budget){
                        total+=add-Size(l,g);
                        for(int k=2*g;k<Math.Min(2*g+2,mid[l-1].Length);k++)if(Sees(l-1,k,left,right))Add(l-1,k,cut,ref at);
                        continue;
                    }
                }
                Add(l,g,cut,ref at);
            }
            return first;
        }
        int Size(int level,int g)=>Math.Min(64,count[level]-64*g);
        bool Sees(int level,int g,in SplatFrustum left,in SplatFrustum right)=>
            left.Sees(mid[level][g],half[level][g])||right.Sees(mid[level][g],half[level][g]);
    }
    // Four sides and the near plane of one view, widened by a factor.
    internal readonly struct SplatFrustum
    {
        readonly Vector4 a,b,c,d,e;
        readonly Vector3 ra,rb,rc,rd,re; // absolute normals, for the half size of a box
        public SplatFrustum(Matrix4x4 vp,float pad){
            var z=vp.GetRow(3)*pad;var x=vp.GetRow(0);var y=vp.GetRow(1);
            a=z;b=z+x;c=z-x;d=z+y;e=z-y;
            static Vector3 Size(Vector4 p)=>new Vector3(Math.Abs(p.x),Math.Abs(p.y),Math.Abs(p.z));
            ra=Size(a);rb=Size(b);rc=Size(c);rd=Size(d);re=Size(e);
        }
        static bool Hit(in Vector4 p,in Vector3 q,in Vector3 m,in Vector3 s)=>
            p.x*m.x+p.y*m.y+p.z*m.z+p.w+q.x*s.x+q.y*s.y+q.z*s.z>=0;
        public bool Sees(in Vector3 middle,in Vector3 half)=>
            Hit(a,ra,middle,half)&&Hit(b,rb,middle,half)&&Hit(c,rc,middle,half)&&Hit(d,rd,middle,half)&&Hit(e,re,middle,half);
    }
}
