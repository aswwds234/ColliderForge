using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace ColliderForge {
public static class GenericTemplateBuilder {
    public static Dictionary<Transform,int> DominantCounts(IEnumerable<SkinnedMeshRenderer> skins) {
        var result=new Dictionary<Transform,int>();
        foreach(var skin in skins) {
            var mesh=MeshReadAccess.Data(skin.sharedMesh);var bones=skin.bones;var counts=mesh.GetBonesPerVertex();var weights=mesh.GetAllBoneWeights();
            try{int offset=0;foreach(int n in counts){int best=-1;float score=-1;for(int i=0;i<n;i++){var v=weights[offset++];if(v.boneIndex<0||v.boneIndex>=bones.Length)throw new InvalidOperationException("权重骨骼索引无效");if(!bones[v.boneIndex])continue;if(v.weight>score+1e-6f||Mathf.Abs(v.weight-score)<1e-6f&&CapsuleGeometry.PreferredBone(bones,v.boneIndex,best)){best=v.boneIndex;score=v.weight;}}if(best>=0&&score>0){var b=bones[best];result[b]=result.TryGetValue(b,out int old)?old+1:1;}}}
            finally{counts.Dispose();weights.Dispose();}
        }return result;
    }
    public static CharacterTemplate Build(IEnumerable<SkinnedMeshRenderer> bodySkins,int threshold=30,int mergeEvery=1) {
        if(threshold<0||mergeEvery<1)throw new ArgumentOutOfRangeException();
        var t=ScriptableObject.CreateInstance<CharacterTemplate>();t.rig=TemplateRig.Generic;t.name="Generic Auto";t.dominantVertexThreshold=threshold;t.mergeChainSegments=mergeEvery;
        var counts=DominantCounts(bodySkins);var eligible=counts.Where(x=>x.Value>threshold).Select(x=>x.Key).ToArray();
        var set=new TemplateSet{key="hurt",name="HurtBox",profile=new OutputProfile{purpose=OutputPurpose.HurtBox}};t.sets.Add(set);
        var keys=new Dictionary<Transform,string>();
        foreach(var bone in eligible){var key="bone:"+Path(bone);keys[bone]=key;t.bones.Add(new TemplateBone{key=key,pattern="^"+Regex.Escape(bone.name)+"$"});}
        var used=new HashSet<Transform>();var owner=new Dictionary<Transform,string>();
        foreach(var bone in eligible.OrderBy(b=>Depth(b)).ThenBy(Path,StringComparer.Ordinal)) {
            if(!used.Add(bone))continue;var chain=new List<Transform>{bone};var current=bone;
            while(chain.Count<mergeEvery){var children=eligible.Where(b=>b.parent==current&&!used.Contains(b)).ToArray();if(children.Length!=1)break;current=children[0];used.Add(current);chain.Add(current);}
            var key=keys[bone];var lower=bone.name.ToLowerInvariant();string tag=lower.Contains("head")?"head":lower.Contains("leg")||lower.Contains("thigh")||lower.Contains("calf")?"leg":lower.Contains("body")||lower.Contains("chest")||lower.Contains("spine")||lower.Contains("pelvis")?"chest":"";
            var r=new TemplateRegion{key=key,name=bone.name,boneKey=key,hurt=new HurtMetadata{partTag=tag,isBullseye=tag=="chest"},selectionBones=chain.Skip(1).Select(x=>keys[x]).ToList()};t.regions.Add(r);set.shapes.Add(new TemplateShape{regionKey=key,kind=ShapeKind.Capsule});
            foreach(var member in chain)owner[member]=key;
            t.ragdoll.Add(new TemplateRagdollBone{boneKey=key,regionKey=key,mergedBoneKeys=chain.Skip(1).Select(x=>keys[x]).ToList(),needsConfirmation=true});
        }
        foreach(var r in t.ragdoll){var bone=keys.First(x=>x.Value==r.boneKey).Key;for(var parent=bone.parent;parent;parent=parent.parent)if(owner.TryGetValue(parent,out var key)){r.parentKey=key;break;}r.massFraction=1f/Math.Max(1,t.ragdoll.Count);}
        t.mainRegionKey=t.regions.FirstOrDefault(r=>r.hurt.isBullseye)?.key;return t;
    }
    static int Depth(Transform t){int n=0;for(;t;t=t.parent)n++;return n;}
    static string Path(Transform t)=>t.parent?Path(t.parent)+"/"+t.name:t.name;
}
}
