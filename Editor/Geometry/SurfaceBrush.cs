using System;
using System.Collections.Generic;
using UnityEngine;
namespace ColliderForge {
public static class SurfaceBrush {
    public static Vector3 Center(SurfaceSelection s,int f) => s.centers[f];
    public static Vector3 Normal(SurfaceSelection s,int f) => s.normals[f];
    public static int[] Faces(SurfaceSelection s,int seed,Vector3 hit,float radius,float angle,Func<int,bool> visible=null,float weldTolerance=0) {
        if(seed<0||seed>=s.indices.Length/3||radius<=0)return Array.Empty<int>();
        var adjacent=s.adjacency;
        if(adjacent==null||s.adjacencyTolerance!=weldTolerance){adjacent=new List<int>[s.indices.Length/3];var edges=new Dictionary<(int,int),List<int>>();
        var canonical=new int[s.vertices.Length];var cells=new Dictionary<Vector3Int,List<int>>();
        for(int i=0;i<canonical.Length;i++) {canonical[i]=i;if(weldTolerance<=0)continue;var p=s.vertices[i];var key=new Vector3Int(Mathf.FloorToInt(p.x/weldTolerance),Mathf.FloorToInt(p.y/weldTolerance),Mathf.FloorToInt(p.z/weldTolerance));int match=i;
            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++)if(cells.TryGetValue(key+new Vector3Int(x,y,z),out var candidates))foreach(int j in candidates)if((s.vertices[j]-p).sqrMagnitude<weldTolerance*weldTolerance)match=Math.Min(match,canonical[j]);
            canonical[i]=match;if(!cells.TryGetValue(key,out var bucket))cells[key]=bucket=new List<int>();bucket.Add(i);
        }
        for(int f=0;f<adjacent.Length;f++){adjacent[f]=new List<int>();for(int j=0;j<3;j++){
            int a=canonical[s.indices[f*3+j]],b=canonical[s.indices[f*3+(j+1)%3]];var key=(Math.Min(a,b),Math.Max(a,b));
            if(!edges.TryGetValue(key,out var faces))edges[key]=faces=new List<int>();faces.Add(f);
        }}
        foreach(var faces in edges.Values)foreach(int a in faces)foreach(int b in faces)if(a!=b)adjacent[a].Add(b);
        s.adjacency=adjacent;s.adjacencyTolerance=weldTolerance;}
        var result=new List<int>();var seen=new HashSet<int>();var queue=new Queue<int>();queue.Enqueue(seed);
        while(queue.Count>0){int f=queue.Dequeue();if(!seen.Add(f))continue;
            if(f!=seed&&Vector3.Distance(Center(s,f),hit)>radius)continue;
            if(Vector3.Angle(Normal(s,seed),Normal(s,f))>Mathf.Clamp(angle,0,180)||(visible!=null&&!visible(f)))continue;
            result.Add(f);foreach(int n in adjacent[f])queue.Enqueue(n);
        }result.Sort();return result.ToArray();
    }
    public static bool Visible(SurfaceSelection s, int face, Ray ray, System.Collections.Generic.IEnumerable<SurfaceSelection> occluders) { if(Vector3.Dot(Normal(s,face),ray.direction)>=0)return false; float depth=Vector3.Dot(Center(s,face)-ray.origin,ray.direction.normalized); foreach(var o in occluders){o.Pick(ray,out float nearest);if(nearest<depth-.001f)return false;}return depth>=0; }
    public static int[] Edit(int[] current,IEnumerable<int> faces,bool subtract) {
        var set=new SortedSet<int>(current);foreach(int f in faces){if(subtract)set.Remove(f);else set.Add(f);}var result=new int[set.Count];set.CopyTo(result);return result;
    }
}
}

