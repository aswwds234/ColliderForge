using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace ColliderForge {
public enum GenerationStatus { Success, UnmappedBone, EmptySelection, LowCoverage }
public sealed class TemplateMapping { public TemplateBone rule; public Transform bone; public string message; }
public sealed class GenerationEntry { public string key, boneKey, regionId, message; public GenerationStatus status; public float coverage; }
public sealed class GenerationReport { public List<GenerationEntry> entries=new List<GenerationEntry>();public int sourcesAdded; }
public static class TemplateOperations {
    static T Copy<T>(T value)=>JsonUtility.FromJson<T>(JsonUtility.ToJson(value));
    static Regex Pattern(string value)=>new Regex(value??"(?!)",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    public static SkinnedMeshRenderer[] BodySkins(CharacterWorkspace w,CharacterTemplate t) {
        var excluded=new HashSet<Renderer>();var lod0=new HashSet<Renderer>();
        foreach(var group in w.Root.GetComponentsInChildren<LODGroup>(true)){var lods=group.GetLODs();if(lods.Length>0)foreach(var r in lods[0].renderers)lod0.Add(r);foreach(var lod in lods.Skip(1))foreach(var r in lod.renderers)excluded.Add(r);}excluded.ExceptWith(lod0);
        var reference=Pattern(t.referencePattern);var body=Pattern(t.bodyPattern);
        var candidates=w.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(s=>!excluded.Contains(s)&&!reference.IsMatch(s.name)).ToArray();
        return candidates.Where(s=>{var known=w.sources.FirstOrDefault(x=>x.Renderer==s);return known!=null?!known.referenceOnly:body.IsMatch(s.name)||candidates.Length==1;}).ToArray();
    }
    public static List<TemplateMapping> Map(CharacterTemplate t,Transform root,IDictionary<string,Transform> overrides=null) {
        if(!t||!root)throw new InvalidOperationException("模板或角色根丢失。");
        var animators=root.GetComponentsInChildren<Animator>(true).Where(a=>a.avatar&&a.avatar.isHuman&&a.avatar.isValid).ToArray();
        var animator=animators.Length==1?animators[0]:null;
        var transforms=root.GetComponentsInChildren<Transform>(true);
        return t.bones.Select(rule=>{
            var row=new TemplateMapping{rule=rule};
            if(overrides!=null&&overrides.TryGetValue(rule.key,out var manual)){if(manual&&!manual.IsChildOf(root))throw new InvalidOperationException("手动骨骼不属于当前角色："+rule.key);row.bone=manual;row.message=manual?"手动":"手动清空";return row;}
            if(t.rig==TemplateRig.Humanoid) {
                if(!animator){row.message="需要唯一有效 Humanoid Avatar (isHuman/isValid)";return row;}
                foreach(var h in new[]{rule.humanBone}.Concat(rule.alternatives))if(h!=HumanBodyBones.LastBone){row.bone=animator.GetBoneTransform(h);if(row.bone)break;}
            }else {
                var regex=Pattern(rule.pattern);var matches=transforms.Where(x=>regex.IsMatch(x.name)).ToArray();
                if(matches.Length==1)row.bone=matches[0];else row.message=matches.Length==0?"名称规则未匹配":"名称规则歧义，请手动指定";
            }
            row.message=row.bone?"已映射":row.message??(rule.optional?"可选骨骼缺失":"骨骼未映射");return row;
        }).ToList();
    }
    static void Validate(CharacterTemplate t) {
        void Unique(IEnumerable<string> keys){var a=keys.ToArray();if(a.Any(string.IsNullOrWhiteSpace)||a.Distinct().Count()!=a.Length)throw new InvalidOperationException("模板语义键为空或重复。");}
        Unique(t.bones.Select(x=>x.key));Unique(t.regions.Select(x=>x.key));Unique(t.sets.Select(x=>x.key));
        Pattern(t.bodyPattern);Pattern(t.referencePattern);
        foreach(var r in t.regions)if(!t.bones.Any(b=>b.key==r.boneKey)||r.selectionBones.Concat(r.excludedBones).Any(k=>!t.bones.Any(b=>b.key==k)))throw new InvalidOperationException("区域引用未知骨骼键："+r.key);
        if(!string.IsNullOrEmpty(t.mainRegionKey)&&!t.regions.Any(r=>r.key==t.mainRegionKey&&r.enabled))throw new InvalidOperationException("主区域必须为一个启用区域或为空。");
        foreach(var s in t.sets){Unique(s.shapes.Select(x=>x.regionKey));if(s.shapes.Any(x=>!t.regions.Any(r=>r.key==x.regionKey)))throw new InvalidOperationException("输出集引用未知区域。");}
    }
    // A failed operation reverts this group only; successful report failures are explicit per region.
    public static GenerationReport Generate(CharacterWorkspace w,CharacterTemplate t,bool overwriteAll=false,IDictionary<string,Transform> overrides=null,Action<Renderer> prepare=null) {
        if(!w||!w.Root||string.IsNullOrEmpty(AssetDatabase.GetAssetPath(w)))throw new InvalidOperationException("请先保存有效工作集。");
        Validate(t);var mapping=Map(t,w.Root,overrides).ToDictionary(x=>x.rule.key);
        Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("ColliderForge 一键生成");
        var report=new GenerationReport();
        try {
            Undo.RegisterCompleteObjectUndo(w,"模板生成");
            var previous=new HashSet<MeshSource>(w.sources);var body=Pattern(t.bodyPattern);var reference=Pattern(t.referencePattern);
            report.sourcesAdded=WorkspaceOperations.AutoSources(w,out _,prepare);
            var candidates=w.sources.Where(s=>s.Renderer is SkinnedMeshRenderer&&!reference.IsMatch(s.Renderer.name)).ToArray();
            bool unambiguous=candidates.Length==1;
            foreach(var s in w.sources.Where(s=>!previous.Contains(s)))s.referenceOnly=reference.IsMatch(s.Renderer.name)||!(body.IsMatch(s.Renderer.name)||unambiguous&&candidates.Contains(s));
            // These immutable mesh hashes live only in this synchronous call, after prepare callbacks.
            var meshTopologies=new Dictionary<Mesh,string>();
            string TopologyFor(Mesh mesh){if(!meshTopologies.TryGetValue(mesh,out var value))meshTopologies[mesh]=value=CapsuleGeometry.Topology(mesh);return value;}
            var meshSignatures=new Dictionary<Mesh,string>();
            string SignatureFor(Mesh mesh){if(!meshSignatures.TryGetValue(mesh,out var value))meshSignatures[mesh]=value=CapsuleGeometry.ContentSignature(mesh);return value;}
            var sets=new Dictionary<string,ShapeSet>();
            foreach(var rule in t.sets.Where(s=>s.generate)) {
                var set=w.sets.SingleOrDefault(s=>s.templateKey==rule.key);
                if(set==null){set=WorkspaceOperations.AddSet(w);set.templateKey=rule.key;SetDefaults(set,rule);}
                else if(overwriteAll)SetDefaults(set,rule);
                sets[rule.key]=set;
            }
            var existingBindings=new HashSet<CharacterBinding>(w.AllBindings);
            var prepared=new List<(TemplateRegion rule,RegionSelection region,bool preserve,GenerationEntry entry,bool geometryRequired,Vector3[] points,string signature)>();
            foreach(var rule in t.regions.Where(r=>r.enabled)) {
                var entry=new GenerationEntry{key=rule.key,boneKey=rule.boneKey};report.entries.Add(entry);
                var region=w.regions.SingleOrDefault(r=>r.templateKey==rule.key);
                entry.regionId=region?.regionId;
                bool preserve=region!=null&&!overwriteAll;
                var row=mapping[rule.boneKey];
                if(!preserve&&!row.bone||preserve&&!region.Bone){entry.status=GenerationStatus.UnmappedBone;entry.message=row.message;continue;}
                if(!preserve){
                if(region==null)region=WorkspaceOperations.AddRegion(w,row.bone);
                region.boneId=w.ReferenceId(row.bone);region.templateKey=rule.key;region.templateRule=Copy(rule);region.name=rule.name;region.weightThreshold=rule.weightThreshold;region.includeChildren=rule.includeChildren;
                region.excludedBoneIds=rule.excludedBones.Select(k=>mapping[k].bone).Where(b=>b).Select(w.ReferenceId).ToList();
                region.hurt=Copy(rule.hurt);region.hurt.ownerId=w.ReferenceId(w.Root.gameObject);region.hurt.aimAnchorId="";entry.regionId=region.regionId;
                region.meshSelections.Clear();region.revision++;
                var chosen=new[]{row.bone}.Concat(rule.selectionBones.Select(k=>mapping[k].bone).Where(b=>b)).Distinct().ToArray();
                region.templateSelectionBoneIds=chosen.Skip(1).Select(w.ReferenceId).ToList();
                foreach(var s in w.sources.Where(s=>!s.referenceOnly)) {
                    if(!(s.Renderer is SkinnedMeshRenderer skin))continue;
                    var faces=TemplateSelection.Select(skin,chosen,rule.weightThreshold,rule.includeChildren,region.excludedBoneIds.Select(w.ResolveReference<Transform>).ToArray());
                    WorkspaceOperations.SetSelectionPrepared(w,region,s,faces,TopologyFor(s.Mesh));
                }
                foreach(var peer in w.AllBindings.Where(b=>b.draft.regionId==region.regionId)){Undo.RecordObject(peer,"更新映射绑定");using var scope=w.UseTarget(peer.targetId);peer.boneId=CharacterBinding.Id(region.Bone);EditorUtility.SetDirty(peer);}
                }
                bool geometryRequired=t.sets.Any(s=>s.generate&&s.profile.purpose!=OutputPurpose.AttackHitBox&&s.shapes.Any(x=>x.regionKey==rule.key)); if(geometryRequired&&!region.meshSelections.Any(s=>s.triangles.Length>0)){entry.status=GenerationStatus.EmptySelection;entry.message="身体来源选区为空；检查身体规则/权重阈值";continue;}
                var points=geometryRequired?WorkspaceOperations.PointsPrepared(w,region,TopologyFor):Array.Empty<Vector3>();
                prepared.Add((rule,region,preserve,entry,geometryRequired,points,geometryRequired?string.Join("|",region.meshSelections.Where(s=>s.triangles.Length>0&&!w.sources.Single(m=>m.sourceId==s.sourceId).referenceOnly).Select(s=>s.sourceId+":"+SignatureFor(s.mesh))):""));
            }
            // Register every new subasset before fitting. Created records flush pending
            // Undo, so interleaving them with growing pose baselines is quadratic.
            foreach(var row in prepared)foreach(var setRule in t.sets.Where(s=>s.generate))foreach(var shape in setRule.shapes.Where(s=>s.regionKey==row.rule.key)){var set=sets[setRule.key];if(!set.proxies.Any(p=>p.draft.regionId==row.region.regionId))WorkspaceOperations.AddProxy(w,set,row.region,shape.kind);}
            foreach(var row in prepared) {
                var rule=row.rule;var region=row.region;var preserve=row.preserve;var entry=row.entry;var geometryRequired=row.geometryRequired;var points=row.points;float coverage=1;
                foreach(var setRule in t.sets.Where(s=>s.generate))foreach(var shape in setRule.shapes.Where(s=>s.regionKey==rule.key)) {
                    var set=sets[setRule.key];var b=set.proxies.FirstOrDefault(p=>p.draft.regionId==region.regionId);bool preserveProxy=preserve&&b&&existingBindings.Contains(b);b=b?w.ForTarget(b):WorkspaceOperations.AddProxy(w,set,region,shape.kind);
                    if(AttackOutput.Is(b))continue; // Manual data never derives its geometry from a template mesh fit.
                    if(!preserveProxy){
                    Undo.RecordObject(b.draft,"模板拟合规则");var d=b.draft;d.shape.kind=shape.kind;d.axisSource=shape.axis;d.manualAxis=shape.manualAxis;d.axisPointA=shape.pointA;d.axisPointB=shape.pointB;
                    d.referenceChildId=string.IsNullOrEmpty(shape.referenceChildKey)?"":w.ReferenceId(mapping[shape.referenceChildKey].bone);
                    d.coveragePolicy=shape.overrideCoverage?shape.coverage:set.defaultCoverage;d.fitQuantile=shape.overrideCoverage?shape.quantile:set.defaultQuantile;
                    if(MovementHull.Is(b))WorkspaceOperations.Refit(b);else WorkspaceOperations.RefitPrepared(b,region,points,row.signature);}
                    coverage=Mathf.Min(coverage,Coverage(b,points));
                }
                entry.coverage=coverage;entry.status=coverage+1e-5f<t.minimumCoverage?GenerationStatus.LowCoverage:GenerationStatus.Success;
                entry.message=(geometryRequired?$"覆盖 {coverage:P1}":"覆盖 N/A：攻击形状为手摆初始值")+(preserve?" · 保留已有手调，补齐缺少代理":"");
            }
            foreach(var set in sets.Values.Where(s=>s.profile.purpose==OutputPurpose.HurtBox))if(overwriteAll||string.IsNullOrEmpty(set.profile.mainRegionId))set.profile.mainRegionId=string.IsNullOrEmpty(t.mainRegionKey)?"":w.regions.FirstOrDefault(r=>r.templateKey==t.mainRegionKey)?.regionId??"";
            if(w.ragdollBones.Count==0||overwriteAll){w.ragdoll.totalMass=t.totalMass;w.ragdoll.minimumMass=t.minimumMass;w.ragdoll.solverIterations=t.solverIterations;w.ragdoll.solverVelocityIterations=t.solverVelocityIterations;}
            foreach(var rule in t.ragdoll) {
                if(!mapping[rule.boneKey].bone)continue;
                var old=w.ragdollBones.FirstOrDefault(b=>b.rule.boneKey==rule.boneKey);if(old!=null&&!overwriteAll)continue;if(old!=null)w.ragdollBones.Remove(old);
                w.ragdollBones.Add(new ResolvedRagdollBone{rule=Copy(rule),boneId=w.ReferenceId(mapping[rule.boneKey].bone),parentBoneId=string.IsNullOrEmpty(rule.parentKey)?"":w.ReferenceId(mapping[rule.parentKey].bone),mergedBoneIds=rule.mergedBoneKeys.Select(k=>mapping[k].bone).Where(b=>b).Select(w.ReferenceId).ToList()});
            }
            w.templateRulesJson=JsonUtility.ToJson(t);
            foreach(var row in mapping.Values){var old=w.templateBones.FirstOrDefault(b=>b.rule.key==row.rule.key);if(old!=null&&!overwriteAll)continue;if(old!=null)w.templateBones.Remove(old);w.templateBones.Add(new ResolvedTemplateBone{rule=Copy(row.rule),boneId=w.ReferenceId(row.bone)});}
            EditorUtility.SetDirty(w);Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);return report;
        }catch{Undo.RevertAllDownToGroup(group);w.AttachReferences();throw;}
        finally{Undo.IncrementCurrentGroup();}
    }
    public static float Coverage(CharacterBinding b,Vector3[] points) {
        var bone=b.Bone;var world=NativeShapeGeometry.World(bone,b.draft.shape);
        return points.Length==0?0:(float)points.Count(p=>CapsuleGeometry.Contains(world,bone.TransformPoint(p),.0001f))/points.Length;
    }
    static void SetDefaults(ShapeSet set,TemplateSet rule){set.name=rule.name;set.defaultCoverage=rule.coverage;set.defaultQuantile=rule.quantile;set.color=rule.color;var id=set.profile.profileId;set.profile=Copy(rule.profile);set.profile.profileId=id;set.profile.mainRegionId="";}

    public static CharacterTemplate FromWorkspace(CharacterWorkspace w,TemplateRig rig=TemplateRig.Generic) {
        var t=ScriptableObject.CreateInstance<CharacterTemplate>();t.name=w.name+" Template";t.rig=rig;
        CharacterTemplate original=null;if(!string.IsNullOrEmpty(w.templateRulesJson)){original=ScriptableObject.CreateInstance<CharacterTemplate>();JsonUtility.FromJsonOverwrite(w.templateRulesJson,original);t.bodyPattern=original.bodyPattern;t.referencePattern=original.referencePattern;t.minimumCoverage=original.minimumCoverage;t.totalMass=original.totalMass;t.minimumMass=original.minimumMass;t.dominantVertexThreshold=original.dominantVertexThreshold;t.mergeChainSegments=original.mergeChainSegments;t.bones=original.bones.Select(Copy).ToList();}
        t.totalMass=w.ragdoll.totalMass;t.minimumMass=w.ragdoll.minimumMass;t.solverIterations=w.ragdoll.solverIterations;t.solverVelocityIterations=w.ragdoll.solverVelocityIterations;
        var anim=w.Root.GetComponentsInChildren<Animator>(true).FirstOrDefault(a=>a.avatar&&a.avatar.isHuman&&a.avatar.isValid);
        var boneKeys=new Dictionary<Transform,string>();foreach(var b in w.templateBones){var bone=w.ResolveReference<Transform>(b.boneId);if(bone&&!boneKeys.ContainsKey(bone)&&t.bones.Any(x=>x.key==b.rule.key))boneKeys[bone]=b.rule.key;}
        string Key(Transform bone){if(!bone)return null;if(boneKeys.TryGetValue(bone,out var existing))return existing;var key="bone"+t.bones.Count;while(t.bones.Any(b=>b.key==key))key+="_";var h=HumanBodyBones.LastBone;if(anim)for(int i=0;i<(int)HumanBodyBones.LastBone;i++)if(anim.GetBoneTransform((HumanBodyBones)i)==bone){h=(HumanBodyBones)i;break;}t.bones.Add(new TemplateBone{key=key,pattern="^"+Regex.Escape(bone.name)+"$",humanBone=h});boneKeys[bone]=key;return key;}
        var regionKeys=new Dictionary<string,string>();
        foreach(var r in w.regions){var key=string.IsNullOrEmpty(r.templateKey)?"region"+t.regions.Count:r.templateKey;regionKeys[r.regionId]=key;var rr=new TemplateRegion{key=key,name=r.name,boneKey=Key(r.Bone),weightThreshold=r.weightThreshold,includeChildren=r.includeChildren,hurt=Copy(r.hurt)};rr.hurt.ownerId=rr.hurt.aimAnchorId="";rr.excludedBones=r.excludedBoneIds.Select(w.ResolveReference<Transform>).Where(b=>b).Select(Key).ToList();
            // Save additional selection bones as rules rather than inferring them from face indices.
            rr.selectionBones=r.templateSelectionBoneIds.Select(w.ResolveReference<Transform>).Where(b=>b).Select(Key).ToList();
            t.regions.Add(rr);
        }
        foreach(var s in w.sets){var ss=new TemplateSet{key=string.IsNullOrEmpty(s.templateKey)?"set"+t.sets.Count:s.templateKey,name=s.name,color=s.color,coverage=s.defaultCoverage,quantile=s.defaultQuantile,profile=Copy(s.profile)};if(!string.IsNullOrEmpty(s.profile.mainRegionId))t.mainRegionKey=regionKeys[s.profile.mainRegionId];ss.profile.mainRegionId="";
            foreach(var p in s.proxies){var d=p.draft;ss.shapes.Add(new TemplateShape{regionKey=regionKeys[d.regionId],kind=d.fitted.IsValid?d.fitted.kind:d.shape.kind,axis=d.axisSource,manualAxis=d.manualAxis,pointA=d.axisPointA,pointB=d.axisPointB,referenceChildKey=Key(w.ResolveReference<Transform>(d.referenceChildId)),overrideCoverage=d.coveragePolicy!=s.defaultCoverage||d.fitQuantile!=s.defaultQuantile,coverage=d.coveragePolicy,quantile=d.fitQuantile});}t.sets.Add(ss);}
        foreach(var b in w.ragdollBones){var rule=Copy(b.rule);rule.boneKey=Key(w.ResolveReference<Transform>(b.boneId));rule.parentKey=Key(w.ResolveReference<Transform>(b.parentBoneId));rule.mergedBoneKeys=b.mergedBoneIds.Select(w.ResolveReference<Transform>).Where(x=>x).Select(Key).ToList();t.ragdoll.Add(rule);}
        if(original){foreach(var r in original.regions.Where(r=>!t.regions.Any(x=>x.key==r.key)))t.regions.Add(Copy(r));foreach(var s in original.sets.Where(s=>!t.sets.Any(x=>x.key==s.key)))t.sets.Add(Copy(s));foreach(var r in original.ragdoll.Where(r=>!t.ragdoll.Any(x=>x.regionKey==r.regionKey)))t.ragdoll.Add(Copy(r));UnityEngine.Object.DestroyImmediate(original);}
        return t;
    }
}
}



