using System;
namespace RigsV6.Convert
{
    // Reduces a group of neighbouring splats by joining the pairs that change the picture least.
    // A joined splat keeps the combined position, shape, coverage and average color of its parts.
    public static unsafe class SplatMerge
    {
        // Weight of color against distance, and how firmly opacity is kept. Picked on Haus and checked on Lioness.
        const float Tint=1,Solid=.6f;
        const int Reach=12;
        struct Part { public float x,y,z,mass,r,g,b; }
        struct Pair { public int a,b; }

        static Part Read(float* s){
            float area=s[7]+s[8]+s[9]-Math.Min(s[7],Math.Min(s[8],s[9]));
            return new Part{x=s[0],y=s[1],z=s[2],r=.2820948f*s[11],g=.2820948f*s[12],b=.2820948f*s[13],
                mass=Math.Max(s[10],1e-5f)*(float)Math.Exp(Math.Max(-35f,Math.Min(15f,area)))};
        }
        static float Cost(in Part a,in Part b,float near){
            float dx=a.x-b.x,dy=a.y-b.y,dz=a.z-b.z,r=a.r-b.r,g=a.g-b.g,u=a.b-b.b;
            return a.mass*b.mass/(a.mass+b.mass)*((dx*dx+dy*dy+dz*dz)*near+Tint*(r*r+g*g+u*u));
        }
        // Returns k rows of the given width, neighbours first.
        public static float[] Reduce(float[] source,int count,int k,int width){
            var rows=(float[])source.Clone();
            var order=new RigsPacker.Point[count];var part=new Part[count];
            var cost=new float[count];var pair=new Pair[count];var used=new bool[count];
            var rng=new Random(count*31+k);
            int c=count;
            fixed(float* p=rows)fixed(RigsPacker.Point* o=order){
                float lx=float.MaxValue,ly=lx,lz=lx,hx=float.MinValue,hy=hx,hz=hx;
                for(int i=0;i<count;i++){
                    var q=part[i]=Read(p+(long)i*width);o[i].id=i;
                    lx=Math.Min(lx,q.x);ly=Math.Min(ly,q.y);lz=Math.Min(lz,q.z);hx=Math.Max(hx,q.x);hy=Math.Max(hy,q.y);hz=Math.Max(hz,q.z);
                }
                // Distances are measured in target spacings, so color weighs the same at any scan scale.
                float near=k/Math.Max(1e-20f,((hx-lx)*(hx-lx)+(hy-ly)*(hy-ly)+(hz-lz)*(hz-lz))*.5f);
                while(c>k){
                    // A new random direction each round, so cell borders of the ordering move.
                    Arrange(o,c,part,rng);
                    int n=0;
                    for(int i=0;i<c-1;i++){
                        float best=float.MaxValue;int at=-1;int end=Math.Min(c-1,i+Reach);
                        for(int j=i+1;j<=end;j++){
                            float v=Cost(part[o[i].id],part[o[j].id],near);
                            if(v<best){best=v;at=j;}
                        }
                        if(at<0)at=i+1;
                        cost[n]=best;pair[n++]=new Pair{a=o[i].id,b=o[at].id};
                    }
                    Array.Sort(cost,pair,0,n);
                    int limit=Math.Min(c-k,Math.Max(1,c/4)),done=0;
                    Array.Clear(used,0,count);
                    for(int i=0;i<n&&done<limit;i++){
                        var q=pair[i];if(used[q.a]||used[q.b])continue;
                        used[q.a]=used[q.b]=true;done++;
                        Join(p+(long)q.a*width,p+(long)q.b*width,part[q.a].mass,part[q.b].mass,width);
                        part[q.a]=Read(p+(long)q.a*width);part[q.b].mass=-1;
                    }
                    int m=0;for(int i=0;i<c;i++)if(part[o[i].id].mass>=0)o[m++]=o[i];
                    c=m;
                }
                for(int i=0;i<c;i++){var q=part[o[i].id];o[i].x=q.x;o[i].y=q.y;o[i].z=q.z;}
                RigsPacker.Order(o,c);
                var result=new float[(long)k*width];
                fixed(float* r=result)for(int i=0;i<k;i++)Buffer.MemoryCopy(p+(long)o[i].id*width,r+(long)i*width,width*4,width*4);
                return result;
            }
        }
        static void Arrange(RigsPacker.Point* o,int n,Part[] part,Random rng){
            double w=rng.NextDouble()-.5,x=rng.NextDouble()-.5,y=rng.NextDouble()-.5,z=rng.NextDouble()-.5,l=1/Math.Sqrt(w*w+x*x+y*y+z*z+1e-12);
            w*=l;x*=l;y*=l;z*=l;
            float a=(float)(1-2*(y*y+z*z)),b=(float)(2*(x*y-w*z)),c=(float)(2*(x*z+w*y)),d=(float)(2*(x*y+w*z)),e=(float)(1-2*(x*x+z*z)),f=(float)(2*(y*z-w*x)),
                g=(float)(2*(x*z-w*y)),h=(float)(2*(y*z+w*x)),i=(float)(1-2*(x*x+y*y));
            for(int j=0;j<n;j++){
                var q=part[o[j].id];
                o[j].x=a*q.x+b*q.y+c*q.z;o[j].y=d*q.x+e*q.y+f*q.z;o[j].z=g*q.x+h*q.y+i*q.z;
            }
            RigsPacker.Order(o,n);
        }
        static void Spread(float* s,double f,double dx,double dy,double dz,double* m){
            double w=s[3],x=s[4],y=s[5],z=s[6];
            double* r=stackalloc double[9];
            r[0]=1-2*(y*y+z*z);r[1]=2*(x*y-w*z);r[2]=2*(x*z+w*y);r[3]=2*(x*y+w*z);r[4]=1-2*(x*x+z*z);r[5]=2*(y*z-w*x);r[6]=2*(x*z-w*y);r[7]=2*(y*z+w*x);r[8]=1-2*(x*x+y*y);
            double* v=stackalloc double[3];
            for(int k=0;k<3;k++)v[k]=Math.Exp(2.0*s[7+k]);
            double* d=stackalloc double[3];d[0]=dx;d[1]=dy;d[2]=dz;
            for(int i=0;i<3;i++)for(int j=0;j<3;j++)
                m[i*3+j]+=f*(r[i*3]*v[0]*r[j*3]+r[i*3+1]*v[1]*r[j*3+1]+r[i*3+2]*v[2]*r[j*3+2]+d[i]*d[j]);
        }
        static void Join(float* a,float* b,float ma,float mb,int width){
            double mass=(double)ma+mb,fa=ma/mass,fb=mb/mass;
            double x=fa*a[0]+fb*b[0],y=fa*a[1]+fb*b[1],z=fa*a[2]+fb*b[2];
            double* m=stackalloc double[9];for(int i=0;i<9;i++)m[i]=0;
            Spread(a,fa,a[0]-x,a[1]-y,a[2]-z,m);Spread(b,fb,b[0]-x,b[1]-y,b[2]-z,m);
            double* axes=stackalloc double[9];Axes(m,axes);
            double s0=Math.Sqrt(Math.Max(m[0],1e-24)),s1=Math.Sqrt(Math.Max(m[4],1e-24)),s2=Math.Sqrt(Math.Max(m[8],1e-24));
            double area=s0*s1*s2/Math.Min(s0,Math.Min(s1,s2)),open=mass/area,kept=fa*a[10]+fb*b[10],shrink=1;
            if(open<kept&&kept>0){
                // Spreading coverage over a larger area makes solid surfaces hazy. Give part of it back as a smaller splat.
                double alpha=Math.Pow(open,1-Solid)*Math.Pow(kept,Solid);
                shrink=Math.Sqrt(open/alpha);open=alpha;
            }
            a[0]=(float)x;a[1]=(float)y;a[2]=(float)z;Turned(axes,a+3);
            a[7]=(float)Math.Log(s0*shrink);a[8]=(float)Math.Log(s1*shrink);a[9]=(float)Math.Log(s2*shrink);
            a[10]=(float)Math.Min(1,open);
            for(int k=11;k<width;k++)a[k]=(float)(fa*a[k]+fb*b[k]);
        }
        // Jacobi rotations. Leaves the variances on the diagonal and the directions in the columns of r.
        static void Axes(double* m,double* r){
            for(int i=0;i<9;i++)r[i]=i%4==0?1:0;
            for(int sweep=0;sweep<12;sweep++){
                double off=m[1]*m[1]+m[2]*m[2]+m[5]*m[5],size=m[0]*m[0]+m[4]*m[4]+m[8]*m[8];
                if(off<=1e-22*size)break;
                for(int p=0;p<2;p++)for(int q=p+1;q<3;q++){
                    double v=m[p*3+q];if(v==0)continue;
                    double h=(m[q*4]-m[p*4])/(2*v),t=(h>=0?1:-1)/(Math.Abs(h)+Math.Sqrt(h*h+1)),c=1/Math.Sqrt(t*t+1),s=t*c;
                    for(int k=0;k<3;k++){double a=m[k*3+p],b=m[k*3+q];m[k*3+p]=c*a-s*b;m[k*3+q]=s*a+c*b;}
                    for(int k=0;k<3;k++){double a=m[p*3+k],b=m[q*3+k];m[p*3+k]=c*a-s*b;m[q*3+k]=s*a+c*b;}
                    for(int k=0;k<3;k++){double a=r[k*3+p],b=r[k*3+q];r[k*3+p]=c*a-s*b;r[k*3+q]=s*a+c*b;}
                }
            }
        }
        static void Turned(double* r,float* q){
            double t=r[0]+r[4]+r[8],w,x,y,z;
            if(t>0){double s=Math.Sqrt(t+1)*2;w=.25*s;x=(r[7]-r[5])/s;y=(r[2]-r[6])/s;z=(r[3]-r[1])/s;}
            else if(r[0]>r[4]&&r[0]>r[8]){double s=Math.Sqrt(Math.Max(1e-12,1+r[0]-r[4]-r[8]))*2;w=(r[7]-r[5])/s;x=.25*s;y=(r[1]+r[3])/s;z=(r[2]+r[6])/s;}
            else if(r[4]>r[8]){double s=Math.Sqrt(Math.Max(1e-12,1+r[4]-r[0]-r[8]))*2;w=(r[2]-r[6])/s;x=(r[1]+r[3])/s;y=.25*s;z=(r[5]+r[7])/s;}
            else{double s=Math.Sqrt(Math.Max(1e-12,1+r[8]-r[0]-r[4]))*2;w=(r[3]-r[1])/s;x=(r[2]+r[6])/s;y=(r[5]+r[7])/s;z=.25*s;}
            double l=1/Math.Sqrt(w*w+x*x+y*y+z*z);
            q[0]=(float)(w*l);q[1]=(float)(x*l);q[2]=(float)(y*l);q[3]=(float)(z*l);
        }
    }
}
