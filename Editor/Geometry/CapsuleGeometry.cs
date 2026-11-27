using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace ColliderForge
{
    public static class CapsuleGeometry
    {
        static void WriteInts(BinaryWriter writer,int[] values) {
            if(!BitConverter.IsLittleEndian){foreach(int value in values)writer.Write(value);return;}
            var bytes=new byte[values.Length*4];Buffer.BlockCopy(values,0,bytes,0,bytes.Length);writer.Write(bytes);
        }
        static void WriteVectors(BinaryWriter writer,Vector3[] values) {
            var bits=new int[values.Length*3];for(int i=0;i<values.Length;i++){bits[i*3]=BitConverter.SingleToInt32Bits(values[i].x);bits[i*3+1]=BitConverter.SingleToInt32Bits(values[i].y);bits[i*3+2]=BitConverter.SingleToInt32Bits(values[i].z);}WriteInts(writer,bits);
        }
        public static string ContentSignature(Mesh mesh)
        {
            mesh=MeshReadAccess.Data(mesh);
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            void WriteVector(Vector3 p) { writer.Write(p.x); writer.Write(p.y); writer.Write(p.z); }
            WriteVectors(writer,mesh.vertices);
            var poses = mesh.bindposes; writer.Write(poses.Length);
            foreach (var pose in poses) for (int i=0;i<16;i++) writer.Write(pose[i]);
            var counts = mesh.GetBonesPerVertex(); var weights = mesh.GetAllBoneWeights();
            try
            {
                writer.Write(counts.Length); writer.Write(counts.ToArray());
                writer.Write(weights.Length); var packed=new int[weights.Length*2];for(int i=0;i<weights.Length;i++){packed[i*2]=weights[i].boneIndex;packed[i*2+1]=BitConverter.SingleToInt32Bits(weights[i].weight);} WriteInts(writer,packed);
            }
            finally { counts.Dispose(); weights.Dispose(); }
            writer.Write(mesh.blendShapeCount);
            var delta = new Vector3[mesh.vertexCount];
            for (int b=0;b<mesh.blendShapeCount;b++)
            {
                writer.Write(mesh.GetBlendShapeName(b)); writer.Write(mesh.GetBlendShapeFrameCount(b));
                for (int f=0;f<mesh.GetBlendShapeFrameCount(b);f++)
                {
                    writer.Write(mesh.GetBlendShapeFrameWeight(b,f));
                    mesh.GetBlendShapeFrameVertices(b,f,delta,null,null);
                    WriteVectors(writer,delta);
                }
            }
            writer.Flush(); using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(stream.ToArray()));
        }
        public static void ValidateTransform(Transform t)
        {
            for (var p = t; p; p = p.parent)
                if (p.localScale.x <= 0 || p.localScale.y <= 0 || p.localScale.z <= 0)
                    throw new InvalidOperationException("不支持负值或零缩放：" + p.name);
            ValidateMatrix(t.localToWorldMatrix,t.name);
        }
        public static void ValidateMatrix(Matrix4x4 m,string label) {
            Vector3 x = m.GetColumn(0), y = m.GetColumn(1), z = m.GetColumn(2);
            float s = x.magnitude;
            if (!(s > 1e-6f) || !float.IsFinite(s) || !(y.magnitude>1e-6f) || !float.IsFinite(y.magnitude) || !(z.magnitude>1e-6f) || !float.IsFinite(z.magnitude) ||
                Mathf.Abs(Vector3.Dot(x.normalized, y.normalized)) > 1e-4f ||
                Mathf.Abs(Vector3.Dot(x.normalized, z.normalized)) > 1e-4f ||
                Mathf.Abs(Vector3.Dot(y.normalized, z.normalized)) > 1e-4f ||
                Vector3.Dot(Vector3.Cross(x, y), z) <= 0)
                throw new InvalidOperationException("变换含斜切、退化或非有限缩放，禁止写入，请定位节点：" + label);
        }

        public static string Topology(Mesh mesh)
        {
            mesh=MeshReadAccess.Data(mesh);
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(mesh.vertexCount);
            writer.Write(mesh.subMeshCount);
            for (int i = 0; i < mesh.subMeshCount; i++)
            {
                if (mesh.GetTopology(i) != MeshTopology.Triangles)
                    throw new InvalidOperationException("仅支持三角面网格。");
                var indices = mesh.GetIndices(i);
                writer.Write(indices.Length);
                WriteInts(writer,indices);
            }
            writer.Flush();
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(stream.ToArray()));
        }

        public static Vector3[] Snapshot(SkinnedMeshRenderer renderer, Transform bone)
        {
            ValidateTransform(renderer.transform);
            ValidateTransform(bone);
            var baked = new Mesh();
            try
            {
                // Unity 6.5: true compensates the renderer scale. The matrix below applies it once.
                renderer.BakeMesh(baked, true);
                var points = baked.vertices;
                var matrix = bone.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                for (int i = 0; i < points.Length; i++) points[i] = matrix.MultiplyPoint3x4(points[i]);
                return points;
            }
            finally { UnityEngine.Object.DestroyImmediate(baked); }
        }

        public static int[] SelectTriangles(SkinnedMeshRenderer renderer, Transform bone, float threshold, bool descendants, Transform[] excluded = null)
        {
            var mesh = MeshReadAccess.Data(renderer.sharedMesh);
            if (!mesh || !mesh.isReadable) throw new InvalidOperationException("自动选区需要可读网格及骨骼权重。");
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            try
            {
                if (counts.Length != mesh.vertexCount || weights.Length == 0)
                    throw new InvalidOperationException("网格缺少可用骨骼权重。");
                var scores = new float[mesh.vertexCount];
                var bones = renderer.bones;
                var offsets=new int[counts.Length];
                int offset = 0;
                for (int i = 0; i < counts.Length; i++)
                {
                    offsets[i]=offset;
                    for (int j = 0; j < counts[i]; j++)
                    {
                        var weight = weights[offset++];
                        if (weight.boneIndex < 0 || weight.boneIndex >= bones.Length)
                            throw new InvalidOperationException("权重骨骼索引无效。");
                        var b = bones[weight.boneIndex];
                        if (b && (excluded==null||!Array.Exists(excluded,x=>x&&(b==x||b.IsChildOf(x)))) && (b == bone || (descendants && b.IsChildOf(bone)))) scores[i] += weight.weight;
                    }
                }
                var indices = MeshReadAccess.Data(mesh).triangles;
                var selected = new List<int>();
                for (int t = 0; t < indices.Length / 3; t++)
                {
                    float score=(scores[indices[3*t]] + scores[indices[3*t+1]] + scores[indices[3*t+2]])/3;
                    if(score<threshold)continue;
                    var totals=new float[bones.Length];for(int v=0;v<3;v++){int i=indices[t*3+v];for(int j=0;j<counts[i];j++){var weight=weights[offsets[i]+j];totals[weight.boneIndex]+=weight.weight/3;}}
                    int target=Array.IndexOf(bones,bone);bool loses=false;
                    for(int i=0;i<totals.Length;i++)if(score>=.5f&&i!=target&&bones[i]&&!(descendants&&bones[i].IsChildOf(bone))&&
                        (excluded==null||!Array.Exists(excluded,x=>x&&(bones[i]==x||bones[i].IsChildOf(x))))&&Mathf.Abs(totals[i]-score)<1e-6f&&PreferredBone(bones,i,target))loses=true;
                    if(!loses)selected.Add(t);
                }
                return selected.ToArray();
            }
            finally { counts.Dispose(); weights.Dispose(); }
        }

        public static bool PreferredBone(Transform[] bones,int candidate,int current) {
            int Depth(Transform t){int n=0;for(;t;t=t.parent)n++;return n;}
            if(current<0)return true;int a=Depth(bones[candidate]),b=Depth(bones[current]);return a>b||a==b&&candidate<current;
        }

        public static Vector3[] SelectedPoints(Mesh mesh, Vector3[] points, int[] faces)
        {
            var indices = mesh.triangles;
            var selected = new SortedSet<int>();
            foreach (int face in faces)
            {
                if (face < 0 || face >= indices.Length / 3) throw new InvalidOperationException("面索引失效。");
                for (int j = 0; j < 3; j++) selected.Add(indices[face*3+j]);
            }
            var result = new List<Vector3>();
            foreach (int index in selected) result.Add(points[index]);
            return result.ToArray();
        }

        // Conservative enclosure: segment spans axial extrema; radius covers all radial distances.
        public static CapsuleShape Fit(Vector3[] points, Vector3 axis, ShapeKind kind = ShapeKind.Capsule)
        {
            if (points.Length == 0) throw new InvalidOperationException("选区为空，不能拟合。");
            if (!Enum.IsDefined(typeof(ShapeKind), kind)) throw new InvalidOperationException("无效形状类型。");
            if (axis.sqrMagnitude < 1e-10f) axis = Vector3.up;
            var rotation = Quaternion.FromToRotation(Vector3.up, axis.normalized);
            var inverse = Quaternion.Inverse(rotation);
            var min = inverse * points[0];
            var max = min;
            foreach (var p in points) { var v = inverse * p; min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
            var center = (min + max) * .5f;
            if (kind == ShapeKind.Box)
                return new CapsuleShape { kind = kind, center = rotation * center, rotation = rotation,
                    size = Vector3.Max(max - min, Vector3.one * .002f) };
            if (kind == ShapeKind.Sphere)
            {
                var sphereCenter = rotation * center;
                float sphereRadius = .001f;
                foreach (var p in points) sphereRadius = Mathf.Max(sphereRadius, Vector3.Distance(p, sphereCenter));
                return new CapsuleShape { kind = kind, center = sphereCenter, rotation = Quaternion.identity, radius = sphereRadius, height=2*sphereRadius };
            }
            float radius = .001f;
            foreach (var p in points)
            {
                var v = inverse * p - center;
                radius = Mathf.Max(radius, new Vector2(v.x, v.z).magnitude);
            }
            if(max.y-min.y<2*radius)return Fit(points,axis,ShapeKind.Sphere);
            return new CapsuleShape { center = rotation * center, rotation = rotation, radius = radius,
                height = max.y - min.y + 2 * radius };
        }

        public static bool Contains(CapsuleShape shape, Vector3 point, float tolerance = .0001f)
        {
            if (!shape.IsValid || tolerance < 0) return false;
            var p = Quaternion.Inverse(shape.rotation) * (point - shape.center);
            if (shape.kind == ShapeKind.Sphere) return p.magnitude <= shape.radius + tolerance;
            if (shape.kind == ShapeKind.Box)
                return Mathf.Abs(p.x) <= shape.size.x*.5f+tolerance && Mathf.Abs(p.y) <= shape.size.y*.5f+tolerance && Mathf.Abs(p.z) <= shape.size.z*.5f+tolerance;
            float halfSegment = Mathf.Max(0, shape.height * .5f - shape.radius);
            p.y -= Mathf.Clamp(p.y, -halfSegment, halfSegment);
            return p.magnitude <= shape.radius + tolerance;
        }
    }
}

