using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace ColliderForge {
public static class TemplateSelection {
    // Sum the selected bone group before thresholding; independent unions lose transition faces.
    public static int[] Select(SkinnedMeshRenderer skin,Transform[] selected,float threshold,bool children,Transform[] excluded) {
        var mesh=MeshReadAccess.Data(skin.sharedMesh);var bones=skin.bones;
        var accepted=bones.Select(b=>b&&selected.Any(s=>s&&(b==s||children&&b.IsChildOf(s)))&&!excluded.Any(e=>e&&(b==e||b.IsChildOf(e)))).ToArray();
        var blocked=bones.Select(b=>!b||excluded.Any(e=>e&&(b==e||b.IsChildOf(e)))).ToArray();
        var counts=mesh.GetBonesPerVertex();var weights=mesh.GetAllBoneWeights();
        try {
            if(counts.Length!=mesh.vertexCount||weights.Length==0)throw new InvalidOperationException("网格缺少骨骼权重");
            var offsets=new int[counts.Length];int offset=0;for(int i=0;i<counts.Length;i++){offsets[i]=offset;offset+=counts[i];}
            var indices=mesh.triangles;var faces=new List<int>();
            for(int f=0;f<indices.Length/3;f++) {
                var totals=new float[bones.Length];for(int v=0;v<3;v++){int index=indices[f*3+v];for(int j=0;j<counts[index];j++){var weight=weights[offsets[index]+j];if(weight.boneIndex<0||weight.boneIndex>=bones.Length)throw new InvalidOperationException("权重骨骼索引无效");totals[weight.boneIndex]+=weight.weight/3;}}
                float score=0;int preferred=-1;for(int i=0;i<bones.Length;i++)if(accepted[i]){score+=totals[i];if(totals[i]>0&&CapsuleGeometry.PreferredBone(bones,i,preferred))preferred=i;}
                if(score<threshold)continue;bool loses=false;
                if(score>=.5f)for(int i=0;i<bones.Length;i++)if(!accepted[i]&&!blocked[i]&&Mathf.Abs(totals[i]-score)<1e-6f&&CapsuleGeometry.PreferredBone(bones,i,preferred))loses=true;
                if(!loses)faces.Add(f);
            }return faces.ToArray();
        }finally{counts.Dispose();weights.Dispose();}
    }
}
}
