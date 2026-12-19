using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace RigsV6.Convert
{
    // A shared table of harmonics for one archive ("zlib-quant-2"). Every splat stores the number of its closest
    // entry instead of its own harmonics, which is most of what a scan with harmonics weighs.
    //
    // The entries hang in a tree, so finding the closest one takes a few hundred comparisons instead of 65,536:
    // Train splits the samples into 16 groups, hands each group a share of the entries by its spread, and repeats
    // inside every group until a share is 32 entries or fewer. Nearest walks down the same way.
    // The player needs only the entries. They are stored with one byte per value and a range per coefficient.
    // Same steps as web/convert/palette.mjs.
    internal sealed unsafe class SplatPalette
    {
        internal const int Entries=65536,Samples=8*Entries;
        const int Branch=16,Leaf=32,Rounds=5,Deepest=12,Beam=4,Polish=1;
        internal int rest,count;
        internal float[] low,step,values,centres;
        internal byte[] bytes;
        internal int[] first,size;
        internal bool[] leaf;

        // Entries for a scan of this many stored splats: one for every 16, so a small scan keeps its detail.
        internal static int EntriesFor(int splats)=>Math.Max(1,Math.Min(Entries,(splats+15)/16));

        sealed class Node{internal float[] centre,values;internal List<Node> kids;}

        // Groups the samples listed in ids around k centres. Empty groups keep their centre and a count of zero.
        static void Cluster(float[] S,int rest,int[] ids,int k,out float[] centres,out int[] own,out int[] counts,out double[] spread){
            int n=ids.Length;centres=new float[k*rest];own=new int[n];counts=new int[k];spread=new double[k];
            var sums=new double[k*rest];
            for(int j=0;j<k;j++)Array.Copy(S,(long)ids[(int)((j+.5)*n/k)]*rest,centres,j*rest,rest);
            fixed(float* samples=S,middle=centres)for(int round=0;;round++){
                for(int i=0;i<n;i++){
                    float* s=samples+(long)ids[i]*rest;int best=0;double least=double.PositiveInfinity;
                    for(int j=0;j<k;j++){
                        float* c=middle+j*rest;double sum=0;
                        for(int d=0;d<rest&&sum<least;d++){double x=s[d]-c[d];sum+=x*x;}
                        if(sum<least){least=sum;best=j;}
                    }
                    own[i]=best;if(round==Rounds)spread[best]+=least;
                }
                Array.Clear(counts,0,k);
                for(int i=0;i<n;i++)counts[own[i]]++;
                if(round==Rounds)return;
                Array.Clear(sums,0,sums.Length);
                for(int i=0;i<n;i++){float* s=samples+(long)ids[i]*rest;int c=own[i]*rest;for(int d=0;d<rest;d++)sums[c+d]+=s[d];}
                for(int j=0;j<k;j++)if(counts[j]>0)for(int d=0;d<rest;d++)middle[j*rest+d]=(float)(sums[j*rest+d]/counts[j]);
            }
        }

        // samples holds count rows of rest values. Values that are not finite count as zero.
        internal static SplatPalette Train(float[] samples,int count,int rest,int entries,Action<float> report,CancellationToken stop){
            for(long i=0,end=(long)count*rest;i<end;i++)if(float.IsNaN(samples[i])||float.IsInfinity(samples[i]))samples[i]=0;
            long done=0;
            Node Grow(int[] ids,int budget,int depth){
                stop.ThrowIfCancellationRequested();
                budget=Math.Min(budget,ids.Length);
                bool last=budget<=Leaf||depth>=Deepest;int k=last?Math.Min(budget,depth>=Deepest?256:Leaf):Branch;
                Cluster(samples,rest,ids,k,out var centres,out var own,out var counts,out var spread);
                int groups=0;for(int j=0;j<k;j++)if(counts[j]>0)groups++;
                if(last||groups==1){
                    var values=new float[groups*rest];
                    for(int j=0,g=0;j<k;j++)if(counts[j]>0)Array.Copy(centres,j*rest,values,g++*rest,rest);
                    done+=ids.Length;report(done/(float)count);
                    return new Node{values=values};
                }
                // Shares by how far the samples of a group lie from its centre: at least one entry each, the rest to
                // the largest remainders. Sharing by the number of samples leaves the rare, strong highlights too coarse.
                var share=new int[k];var left=new List<(double part,int j)>();
                double whole=0;for(int j=0;j<k;j++)if(counts[j]>0)whole+=spread[j]+1e-30;
                int used=0;
                for(int j=0;j<k;j++)if(counts[j]>0){
                    double exact=budget*(spread[j]+1e-30)/whole;
                    share[j]=Math.Max(1,Math.Min(counts[j],(int)Math.Floor(exact)));used+=share[j];left.Add((exact-Math.Floor(exact),j));
                }
                left.Sort((a,b)=>a.part!=b.part?b.part.CompareTo(a.part):a.j.CompareTo(b.j));
                for(int turn=0;used<budget&&turn<4;turn++)foreach(var (_,j) in left)if(used<budget&&share[j]<counts[j]){share[j]++;used++;}
                for(int j=k-1;used>budget&&j>=0;j--)while(used>budget&&share[j]>1){share[j]--;used--;}
                var lists=new int[k][];var fill=new int[k];
                for(int j=0;j<k;j++)lists[j]=new int[counts[j]];
                for(int i=0;i<ids.Length;i++)lists[own[i]][fill[own[i]]++]=ids[i];
                var kids=new List<Node>();
                for(int j=0;j<k;j++)if(counts[j]>0){
                    var kid=Grow(lists[j],share[j],depth+1);
                    kid.centre=new float[rest];Array.Copy(centres,j*rest,kid.centre,0,rest);kids.Add(kid);
                }
                return new Node{kids=kids};
            }
            var all=new int[count];for(int i=0;i<count;i++)all[i]=i;
            var root=count>0?Grow(all,entries,0):new Node{values=new float[rest]};

            // Flatten breadth first: the children of a node sit side by side, and so do the entries of a leaf.
            var nodes=new List<Node>{root};var first=new List<int>();var size=new List<int>();var leaf=new List<bool>();
            var found=new List<(float[] values,int at)>();
            for(int at=0;at<nodes.Count;at++){
                var node=nodes[at];
                if(node.kids!=null){first.Add(nodes.Count);size.Add(node.kids.Count);leaf.Add(false);nodes.AddRange(node.kids);}
                else{
                    first.Add(found.Count);size.Add(node.values.Length/rest);leaf.Add(true);
                    for(int e=0;e<node.values.Length;e+=rest)found.Add((node.values,e));
                }
            }
            int total=found.Count;
            var p=new SplatPalette{rest=rest,count=total,low=new float[rest],step=new float[rest],bytes=new byte[total*rest],values=new float[total*rest],
                centres=new float[nodes.Count*rest],first=first.ToArray(),size=size.ToArray(),leaf=leaf.ToArray()};
            for(int i=0;i<nodes.Count;i++)if(nodes[i].centre!=null)Array.Copy(nodes[i].centre,0,p.centres,i*rest,rest);
            for(int e=0;e<total;e++)Array.Copy(found[e].values,found[e].at,p.values,e*rest,rest);
            // The entries were fitted inside their own leaf. Splats find entries across leaves, so fit them once more
            // to the samples that pick them. Further rounds change little.
            for(int round=0;round<Polish;round++){
                var sums=new double[(long)total*rest];var counts=new int[total];
                fixed(float* s=samples)for(int i=0;i<count;i++){
                    stop.ThrowIfCancellationRequested();
                    float* row=s+(long)i*rest;int e=p.Nearest(row);counts[e]++;
                    for(int d=0;d<rest;d++)sums[(long)e*rest+d]+=row[d];
                }
                for(int e=0;e<total;e++)if(counts[e]>0)for(int d=0;d<rest;d++)p.values[e*rest+d]=(float)(sums[(long)e*rest+d]/counts[e]);
            }
            var exact=(float[])p.values.Clone();
            for(int d=0;d<rest;d++){
                float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
                for(int e=0;e<total;e++){float v=exact[e*rest+d];if(v<lo)lo=v;if(v>hi)hi=v;}
                p.low[d]=lo;p.step[d]=(hi-lo)/255;if(!(p.step[d]>0))p.step[d]=1;
                for(int e=0;e<total;e++){
                    int t=(int)Math.Max(0,Math.Min(255,Math.Floor(((double)exact[e*rest+d]-p.low[d])/p.step[d]+.5)));
                    p.bytes[d*total+e]=(byte)t;p.values[e*rest+d]=p.low[d]+t*p.step[d];
                }
            }
            return p;
        }

        // The number of the entry closest to the rest values at row. The walk down the tree keeps the Beam closest
        // groups of every level, because the closest entry is often in a neighbouring group. Safe on any thread.
        internal int Nearest(float* row){
            float* v=stackalloc float[rest];
            for(int d=0;d<rest;d++)v[d]=float.IsNaN(row[d])||float.IsInfinity(row[d])?0:row[d];
            int* front=stackalloc int[Beam];int* next=stackalloc int[Beam];double* far=stackalloc double[Beam];
            int open=1,best=0;double least=double.PositiveInfinity;front[0]=0;
            fixed(float* entries=values,middle=centres)while(open>0){
                int kept=0;
                for(int f=0;f<open;f++){
                    int node=front[f],from=first[node],to=from+size[node];
                    if(leaf[node]){
                        for(int j=from;j<to;j++){
                            float* c=entries+(long)j*rest;double sum=0;
                            for(int d=0;d<rest&&sum<least;d++){double x=v[d]-c[d];sum+=x*x;}
                            if(sum<least){least=sum;best=j;}
                        }
                        continue;
                    }
                    for(int j=from;j<to;j++){
                        double limit=kept<Beam?double.PositiveInfinity:far[kept-1];
                        float* c=middle+(long)j*rest;double sum=0;
                        for(int d=0;d<rest&&sum<limit;d++){double x=v[d]-c[d];sum+=x*x;}
                        if(sum>=limit)continue;
                        // Insert in order of distance.
                        int at=kept<Beam?kept++:kept-1;
                        for(;at>0&&far[at-1]>sum;at--){far[at]=far[at-1];next[at]=next[at-1];}
                        far[at]=sum;next[at]=j;
                    }
                }
                int* swap=front;front=next;next=swap;open=kept;
            }
            return best;
        }

        // The header field. data is the zlib stream of the entries, one plane per coefficient, in base64.
        internal string Field(Func<byte[],byte[]> zip){
            string List(float[] v)=>string.Join(",",Array.ConvertAll(v,x=>x.ToString("R",CultureInfo.InvariantCulture)));
            return new StringBuilder("\"palette\":{\"count\":").Append(count).Append(",\"low\":[").Append(List(low)).Append("],\"step\":[").Append(List(step))
                .Append("],\"data\":\"").Append(System.Convert.ToBase64String(zip(bytes))).Append("\"},").ToString();
        }
    }
}
