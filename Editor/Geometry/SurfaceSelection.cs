using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace ColliderForge
{
    /// <summary>Nearest triangle picking against a single immutable posed mesh. No physics objects.</summary>
    public sealed class SurfaceSelection
    {
        public readonly Vector3[] vertices;
        public readonly int[] indices;
        internal List<int>[] adjacency;
        internal float adjacencyTolerance=-1;
        internal readonly Vector3[] centers,normals;
        sealed class Node { public Bounds bounds; public Node left,right; public int[] faces; }
        readonly Node tree;
        public static SurfaceSelection Reuse(SurfaceSelection previous,Vector3[] vertices,int[] indices) => previous!=null&&previous.vertices.SequenceEqual(vertices)&&previous.indices.SequenceEqual(indices)?previous:new SurfaceSelection(vertices,indices);
        public SurfaceSelection(Vector3[] worldVertices, int[] triangleIndices)
        {
            if (worldVertices == null || triangleIndices == null || triangleIndices.Length % 3 != 0)
                throw new ArgumentException("Invalid triangle snapshot");
            foreach (int index in triangleIndices)
                if (index < 0 || index >= worldVertices.Length) throw new ArgumentException("Invalid vertex index");
            vertices = (Vector3[])worldVertices.Clone(); indices = (int[])triangleIndices.Clone();
            centers=new Vector3[indices.Length/3];normals=new Vector3[centers.Length];
            for(int f=0;f<centers.Length;f++){var a=vertices[indices[f*3]];var b=vertices[indices[f*3+1]];var c=vertices[indices[f*3+2]];centers[f]=(a+b+c)/3;normals[f]=Vector3.Cross(b-a,c-a).normalized;}
            var faces=new int[indices.Length/3];for(int i=0;i<faces.Length;i++)faces[i]=i;
            tree=Build(faces);
        }
        Node Build(int[] faces) {
            var n=new Node(); if(faces.Length==0){n.faces=faces;return n;}
            n.bounds=new Bounds(vertices[indices[faces[0]*3]],Vector3.zero);
            foreach(int f in faces)for(int j=0;j<3;j++)n.bounds.Encapsulate(vertices[indices[f*3+j]]);
            n.bounds.Expand(.00001f);
            if(faces.Length<=16){n.faces=faces;return n;}
            int axis=n.bounds.size.x>n.bounds.size.y?0:1;if(n.bounds.size.z>n.bounds.size[axis])axis=2;
            Array.Sort(faces,(a,b)=>centers[a][axis].CompareTo(centers[b][axis]));
            int half=faces.Length/2;var l=new int[half];var r=new int[faces.Length-half];Array.Copy(faces,l,half);Array.Copy(faces,half,r,0,r.Length);
            n.left=Build(l);n.right=Build(r);return n;
        }

        public int Pick(Ray ray, out float distance)
        {
            distance = float.PositiveInfinity;
            int nearest = -1;
            var direction = ray.direction.normalized;
            var stack=new Stack<Node>();stack.Push(tree);
            while(stack.Count>0)
            {
                var node=stack.Pop();if(!node.bounds.IntersectRay(ray,out float entry)||entry>distance)continue;
                if(node.faces==null){stack.Push(node.left);stack.Push(node.right);continue;}
                foreach(int face in node.faces) {
                var a = vertices[indices[face*3]];
                var edge1 = vertices[indices[face*3+1]] - a;
                var edge2 = vertices[indices[face*3+2]] - a;
                var cross = Vector3.Cross(direction, edge2);
                float det = Vector3.Dot(edge1, cross);
                if (Mathf.Abs(det) <= 1e-8f * Mathf.Max(1e-12f, edge1.magnitude * edge2.magnitude)) continue;
                float inv = 1 / det;
                var offset = ray.origin - a;
                float u = Vector3.Dot(offset, cross) * inv;
                if (u < 0 || u > 1) continue;
                var q = Vector3.Cross(offset, edge1);
                float v = Vector3.Dot(direction, q) * inv;
                if (v < 0 || u + v > 1) continue;
                float hit = Vector3.Dot(edge2, q) * inv;
                if (hit >= 0 && hit < distance) { distance = hit; nearest = face; }
                }
            }
            return nearest;
        }

        public static int[] Edit(int[] current, int face, bool subtract)
        {
            if (face < 0) return current;
            var set = new SortedSet<int>(current);
            bool changed = subtract ? set.Remove(face) : set.Add(face);
            if (!changed) return current;
            var result = new int[set.Count]; set.CopyTo(result); return result;
        }
    }
}

