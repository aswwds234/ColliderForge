using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace ColliderForge
{
    [Serializable] public struct FaceRun { public int start, count; public FaceRun(int start,int count){this.start=start;this.count=count;} }
    public static class CompactSelection
    {
        public static FaceRun[] Encode(int[] faces) {
            var result=new List<FaceRun>(); foreach(int f in (faces??Array.Empty<int>()).Distinct().OrderBy(f=>f)) {
                if(f<0)throw new ArgumentOutOfRangeException(nameof(faces));
                if(result.Count>0&&result[result.Count-1].start+result[result.Count-1].count==f){var r=result[result.Count-1];r.count++;result[result.Count-1]=r;}
                else result.Add(new FaceRun(f,1));
            } return result.ToArray();
        }
        public static int[] Decode(FaceRun[] runs) => (runs??Array.Empty<FaceRun>()).SelectMany(r=>Enumerable.Range(r.start,r.count)).ToArray();
        // Lossless floats retain the existing 1e-5 cross-process pose tolerance.
        public static byte[] Pack(Vector3[] points) {
            if(points==null||points.Length==0)return Array.Empty<byte>();
            using var output=new MemoryStream();
            using(var zip=new DeflateStream(output,System.IO.Compression.CompressionLevel.Optimal,true))using(var w=new BinaryWriter(zip)) {
                w.Write(points.Length);foreach(var p in points){w.Write(p.x);w.Write(p.y);w.Write(p.z);}
            } return output.ToArray();
        }
        public static Vector3[] Unpack(byte[] bytes) {
            if(bytes==null||bytes.Length==0)return Array.Empty<Vector3>();
            using var input=new MemoryStream(bytes);using var zip=new DeflateStream(input,CompressionMode.Decompress);using var r=new BinaryReader(zip);
            var points=new Vector3[r.ReadInt32()];for(int i=0;i<points.Length;i++)points[i]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());return points;
        }
    }
    public sealed class CompactSelectionMigration : IAuthoringTargetMigrationStep
    {
        public int FromVersion=>3; public int ToVersion=>4;
        public string Description=>"将旧面列表转换为排序区间并无损压缩姿态基线，保留选区、共享草稿与全部目标账本。";
        public static Action<CharacterWorkspace> BeforeCommit;
        public string[] TargetPaths(CharacterWorkspace w) {
            return w.AllBindings.Select(b=>b.Root).Concat(new[]{w.Root}).Distinct().Select(root=>{
                if(!root||EditorUtility.IsPersistent(root))throw new InvalidOperationException("请先加载全部迁移目标；不会猜测未加载映射。");
                var scene=root.gameObject.scene;if(scene.isDirty||string.IsNullOrEmpty(scene.path))throw new InvalidOperationException("迁移目标未保存，请先处理："+scene.path);
                var stage=UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(root.gameObject);return stage?stage.assetPath:scene.path;
            }).Distinct().ToArray();
        }
        public void SaveTargets(CharacterWorkspace w) {} // This step never changes target objects.
        public void Apply(CharacterWorkspace w) {
            foreach(var r in w.regions)foreach(var s in r.meshSelections)s.triangles=s.triangles;
            foreach(var b in w.AllBindings){b.posePoints=b.posePoints;b.draft.triangles=b.draft.triangles;EditorUtility.SetDirty(b);EditorUtility.SetDirty(b.draft);}
            BeforeCommit?.Invoke(w);
        }
    }
}
