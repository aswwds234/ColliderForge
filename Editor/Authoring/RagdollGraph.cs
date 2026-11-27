using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ColliderForge {
public enum RagdollMassMode { [UnityEngine.InspectorName("人体比例")] BodyProportions, [UnityEngine.InspectorName("按体积")] Volume }
[Serializable] public sealed class RagdollSettings {
    public float totalMass=70,minimumMass=.5f,maxSpeed=50;
    public RagdollMassMode massMode;
    public bool alwaysEnableColliders;
    public int solverIterations=20,solverVelocityIterations=4;
}
public static class RagdollGraph {
    public static Transform Bone(CharacterWorkspace w,ResolvedRagdollBone n)=>w.ResolveReference<Transform>(n.boneId);
    public static ResolvedRagdollBone Node(CharacterBinding b)=>b.workspace.ragdollBones.SingleOrDefault(n=>Bone(b.workspace,n)==b.Bone);
    public static ResolvedRagdollBone Parent(CharacterWorkspace w,ResolvedRagdollBone n)=>w.ragdollBones.SingleOrDefault(x=>x.enabled&&x.boneId==n.parentBoneId);
    public static void SetParent(CharacterWorkspace w,ResolvedRagdollBone n,Transform parent,bool confirmCrossBranch=false) {
        if(!w.ragdollBones.Contains(n))throw new InvalidOperationException("未知骨骼图节点。");
        var bone=Bone(w,n);var p=w.ragdollBones.SingleOrDefault(x=>x.enabled&&Bone(w,x)==parent);
        if(parent&&(p==null||parent==bone))throw new InvalidOperationException("连接对象必须是不同的已选骨骼。");
        if(parent&&!bone.IsChildOf(parent)&&!confirmCrossBranch)throw new InvalidOperationException("跨分支连接需要明确确认。");
        var seen=new HashSet<ResolvedRagdollBone>{n};for(var c=p;c!=null;c=Parent(w,c))if(!seen.Add(c))throw new InvalidOperationException("连接形成循环。");
        WorkspaceOperations.Edit(w,"连接物理骨骼");n.parentBoneId=parent?w.ReferenceId(parent):"";n.crossBranchConfirmed=parent&&!bone.IsChildOf(parent)&&confirmCrossBranch;
    }
    public static void SetEnabled(CharacterWorkspace w,ResolvedRagdollBone n,bool value) {
        WorkspaceOperations.Edit(w,"勾选物理骨骼");n.enabled=value;
        foreach(var node in w.ragdollBones.Where(x=>x.enabled)) {
            if(!string.IsNullOrEmpty(node.parentBoneId)&&Parent(w,node)!=null)continue;
            var bone=Bone(w,node);ResolvedRagdollBone parent=null;
            for(var p=bone?bone.parent:null;p&&p.IsChildOf(w.Root);p=p.parent){parent=w.ragdollBones.FirstOrDefault(x=>x.enabled&&Bone(w,x)==p);if(parent!=null)break;}
            node.parentBoneId=parent?.boneId??"";node.crossBranchConfirmed=false;
        }
    }
    public static void SetRoot(CharacterWorkspace w,ResolvedRagdollBone n) {
        if(n==null||!n.enabled)throw new InvalidOperationException("根必须是已选骨骼。");
        // Reverse the current path. Every new cross-branch edge remains unconfirmed.
        var path=new List<ResolvedRagdollBone>();var seen=new HashSet<ResolvedRagdollBone>();
        for(var p=n;p!=null;p=Parent(w,p)){if(!seen.Add(p))throw new InvalidOperationException("骨骼图有循环。");path.Add(p);}
        WorkspaceOperations.Edit(w,"指定布娃娃根");n.parentBoneId="";
        for(int i=1;i<path.Count;i++){path[i].parentBoneId=path[i-1].boneId;path[i].crossBranchConfirmed=false;}
    }
    public static void Validate(CharacterWorkspace w) {
        var nodes=w.ragdollBones.Where(n=>n.enabled).ToArray();if(nodes.Length==0)throw new InvalidOperationException("请勾选物理骨骼。");
        if(nodes.Any(n=>n.rule==null||string.IsNullOrEmpty(n.boneId)||!Bone(w,n)||!Bone(w,n).IsChildOf(w.Root))||nodes.Select(n=>n.boneId).Distinct().Count()!=nodes.Length||nodes.Select(n=>Bone(w,n)).Distinct().Count()!=nodes.Length)throw new InvalidOperationException("物理骨骼身份丢失、重复或不属于角色。");
        if(nodes.Count(n=>string.IsNullOrEmpty(n.parentBoneId))!=1)throw new InvalidOperationException("物理骨骼图必须恰好有一个根，默认 Hips。");
        foreach(var n in nodes){if(n.rule.needsConfirmation&&!n.confirmed)throw new InvalidOperationException(n.rule.boneKey+"：Generic 关节初值需确认。");var p=Parent(w,n);if(!string.IsNullOrEmpty(n.parentBoneId)&&p==null)throw new InvalidOperationException("连接对象未选中。");if(p!=null&&!Bone(w,n).IsChildOf(Bone(w,p))&&!n.crossBranchConfirmed)throw new InvalidOperationException("跨分支连接需明确确认："+n.rule.boneKey);var seen=new HashSet<ResolvedRagdollBone>();for(var c=n;c!=null;c=Parent(w,c))if(!seen.Add(c))throw new InvalidOperationException("物理骨骼图有循环。");
            var r=n.rule;if(!Finite(r.twistLow,r.twistHigh,r.swing1,r.swing2,n.massOverride,r.massFraction)||n.massOverride<0||r.massFraction<0||r.twistLow < -177||r.twistHigh>177||r.twistLow>r.twistHigh||r.swing1<0||r.swing1>177||r.swing2<0||r.swing2>177)throw new InvalidOperationException("关节限制无效。");}
        if(!Finite(w.ragdoll.totalMass,w.ragdoll.minimumMass,w.ragdoll.maxSpeed)||w.ragdoll.totalMass<=0||w.ragdoll.minimumMass<=0||w.ragdoll.maxSpeed<=0)throw new InvalidOperationException("质量与速度阈值必须为有限正数。");
        if(w.ragdoll.solverIterations<1||w.ragdoll.solverIterations>255||w.ragdoll.solverVelocityIterations<1||w.ragdoll.solverVelocityIterations>255)throw new InvalidOperationException("求解迭代须在1–255之间。");
    }
    static bool Finite(params float[] values)=>values.All(float.IsFinite);
    public static Dictionary<ResolvedRagdollBone,float> Masses(CharacterWorkspace w,IEnumerable<CharacterBinding> bindings) {
        var nodes=w.ragdollBones.Where(n=>n.enabled).ToArray();var weights=new Dictionary<ResolvedRagdollBone,float>();
        var byNode=bindings.Select(b=>(binding:b,node:Node(b))).Where(x=>x.node!=null).ToDictionary(x=>x.node,x=>x.binding);
        foreach(var n in nodes){byNode.TryGetValue(n,out var b);float v=n.rule.massFraction;if(w.ragdoll.massMode==RagdollMassMode.Volume){if(!b)throw new InvalidOperationException("按体积需要每骨一个代理。");var s=NativeShapeGeometry.World(b.Bone,b.draft.shape);v=s.kind==ShapeKind.Box?s.size.x*s.size.y*s.size.z:s.kind==ShapeKind.Sphere?4f/3*Mathf.PI*s.radius*s.radius*s.radius:Mathf.PI*s.radius*s.radius*Mathf.Max(0,s.height-2*s.radius)+4f/3*Mathf.PI*s.radius*s.radius*s.radius;}weights[n]=Mathf.Max(.000001f,v);}
        float remaining=w.ragdoll.totalMass-nodes.Where(n=>n.massOverride>0).Sum(n=>n.massOverride),sum=nodes.Where(n=>n.massOverride<=0).Sum(n=>weights[n]);
        if(remaining<0||(sum>0&&remaining<=0))throw new InvalidOperationException("质量覆盖超过总质量。");
        if(sum==0&&Mathf.Abs(remaining)>.001f)throw new InvalidOperationException("全部骨骼覆盖质量之和必须等于总质量。"); return nodes.ToDictionary(n=>n,n=>n.massOverride>0?n.massOverride:remaining*weights[n]/sum);
    }
    public static void Axes(CharacterBinding b,out Vector3 twist,out Vector3 swing) {
        var n=Node(b);var w=b.workspace;var bone=b.Bone;
        var mapped=w.templateBones.FirstOrDefault(x=>x.boneId==n.boneId);bool human=mapped!=null&&mapped.rule.humanBone!=HumanBodyBones.LastBone;
        var child=string.IsNullOrEmpty(b.draft.referenceChildId)?null:w.ResolveReference<Transform>(b.draft.referenceChildId);if(!string.IsNullOrEmpty(b.draft.referenceChildId)&&(!child||child.parent!=bone))throw new InvalidOperationException("参考子骨骼失效。");
        if(!child&&human){
            HumanBodyBones next=HumanBodyBones.LastBone;
            switch(mapped.rule.humanBone){case HumanBodyBones.Hips:next=HumanBodyBones.Spine;break;case HumanBodyBones.Spine:next=HumanBodyBones.Chest;break;case HumanBodyBones.Chest:next=HumanBodyBones.Neck;break;case HumanBodyBones.LeftUpperArm:next=HumanBodyBones.LeftLowerArm;break;case HumanBodyBones.RightUpperArm:next=HumanBodyBones.RightLowerArm;break;case HumanBodyBones.LeftLowerArm:next=HumanBodyBones.LeftHand;break;case HumanBodyBones.RightLowerArm:next=HumanBodyBones.RightHand;break;case HumanBodyBones.LeftUpperLeg:next=HumanBodyBones.LeftLowerLeg;break;case HumanBodyBones.RightUpperLeg:next=HumanBodyBones.RightLowerLeg;break;case HumanBodyBones.LeftLowerLeg:next=HumanBodyBones.LeftFoot;break;case HumanBodyBones.RightLowerLeg:next=HumanBodyBones.RightFoot;break;}
            child=w.templateBones.Where(m=>m.rule.humanBone==next&&next!=HumanBodyBones.LastBone).Select(m=>w.ResolveReference<Transform>(m.boneId)).FirstOrDefault(t=>t&&t!=bone&&t.IsChildOf(bone));if(child)while(child.parent!=bone)child=child.parent;
            if(!child&&mapped.rule.humanBone==HumanBodyBones.Head){
                // Humanoid has no HeadEnd semantic key. Accept only one direct
                // endpoint aligned with anatomical up; facial/accessory branches
                // cannot silently become the head twist reference.
                var ends=bone.Cast<Transform>().Where(t=>!t.name.StartsWith("CF_")&&!t.GetComponent<Renderer>()&&!t.GetComponent<Collider>()&&(t.position-bone.position).sqrMagnitude>1e-10f&&Vector3.Dot((t.position-bone.position).normalized,w.Root.up)>.95f).ToArray();
                if(ends.Length==1)child=ends[0];else if(ends.Length>1)throw new InvalidOperationException("头顶参考子骨骼有歧义，请显式指定。");
            }
        }
        if(!child&&!human){
            var candidates=bone.Cast<Transform>().Where(t=>!t.GetComponent<Renderer>()&&!t.GetComponent<Collider>()&&!t.name.StartsWith("CF_")&&t.localPosition.sqrMagnitude>1e-10f).ToArray();
            var recognized=w.templateBones.Select(t=>w.ResolveReference<Transform>(t.boneId)).Concat(w.sources.Where(s=>s.Renderer is SkinnedMeshRenderer).SelectMany(s=>((SkinnedMeshRenderer)s.Renderer).bones)).Where(t=>t).Distinct().ToArray();
            var skeleton=candidates.Where(recognized.Contains).ToArray();if(skeleton.Length>0)candidates=skeleton;
            var central=candidates.Where(t=>w.templateBones.Any(m=>w.ResolveReference<Transform>(m.boneId)==t&&new[]{HumanBodyBones.Spine,HumanBodyBones.Chest,HumanBodyBones.UpperChest,HumanBodyBones.Neck,HumanBodyBones.Head}.Contains(m.rule.humanBone))).ToArray();
            if(central.Length==1)child=central[0];else if(candidates.Length==1)child=candidates[0];else if(candidates.Length>1)throw new InvalidOperationException(bone.name+" 多个候选子骨骼：请显式指定关节参考子骨骼。");
        }
        twist=child?bone.InverseTransformPoint(child.position).normalized:human&&mapped.rule.humanBone==HumanBodyBones.Head?bone.InverseTransformDirection(w.Root.up):b.draft.shape.rotation*Vector3.up;
        Vector3 preferred;
        if(human){var key=n.rule.boneKey.ToLowerInvariant();preferred=bone.InverseTransformDirection(key.Contains("arm")?w.Root.forward:w.Root.right);}
        else{var points=WorkspaceOperations.Points(w,w.regions.Single(r=>r.regionId==b.draft.regionId));var principal=FitAxes.Principal(points);var mean=points.Aggregate(Vector3.zero,(a,p)=>a+p)/points.Length;preferred=FitAxes.Principal(points.Select(p=>Vector3.ProjectOnPlane(p-mean,principal)).ToArray());}
        swing=Vector3.ProjectOnPlane(preferred,twist).normalized;if(swing.sqrMagnitude<.5f)swing=Vector3.Cross(twist,Mathf.Abs(twist.y)<.9f?Vector3.up:Vector3.right).normalized;
        // User-approved F11.3 clarification (2026-11-25): CharacterJoint swing
        // limits are symmetric. Elbows/knees use the transverse flexion axis for
        // the appendix-B asymmetric twist limits, not the longitudinal bone axis.
        if(human&&new[]{HumanBodyBones.LeftLowerArm,HumanBodyBones.RightLowerArm,HumanBodyBones.LeftLowerLeg,HumanBodyBones.RightLowerLeg}.Contains(mapped.rule.humanBone)){
            bool leg=mapped.rule.humanBone==HumanBodyBones.LeftLowerLeg||mapped.rule.humanBone==HumanBodyBones.RightLowerLeg;
            var length=twist;var bend=bone.InverseTransformDirection(leg?-w.Root.forward:w.Root.forward);
            twist=Vector3.Cross(length,bend).normalized;if(twist.sqrMagnitude<.5f)throw new InvalidOperationException("屈伸轴退化，请调整参考子骨骼或参考姿态。");swing=length;
        }
        if(n.flipAxis){twist=-twist;swing=-swing;}
    }
    public static ShapeSet Generate(CharacterWorkspace w) {
        if(w.ragdollBones.Count==0)throw new InvalidOperationException("先映射模板骨骼或添加物理骨骼。");
        return AuthoringTransaction.Run(w,"生成布娃娃代理",()=>{
            var set=w.sets.SingleOrDefault(s=>s.profile.purpose==OutputPurpose.Ragdoll)??WorkspaceOperations.AddSet(w);set.name="Ragdoll";set.profile.purpose=OutputPurpose.Ragdoll;set.templateKey="ragdoll";set.defaultCoverage=CoveragePolicy.TightQuantile;set.defaultQuantile=.85f;
            foreach(var p in set.proxies.ToArray())if(!w.ragdollBones.Any(n=>n.enabled&&Bone(w,n)==w.ForTarget(p).Bone))WorkspaceOperations.RemoveProxy(w,set,p);
            foreach(var node in w.ragdollBones.Where(n=>n.enabled)) {
                var bone=Bone(w,node);if(!bone)throw new InvalidOperationException("骨骼映射丢失。");
                var region=w.regions.FirstOrDefault(r=>r.templateKey=="rag:"+node.rule.boneKey);
                if(region==null){region=WorkspaceOperations.AddRegion(w,bone);region.name="Rag "+node.rule.boneKey;region.templateKey="rag:"+node.rule.boneKey;var source=w.regions.FirstOrDefault(r=>r.templateKey==node.rule.regionKey);region.weightThreshold=source?.weightThreshold??.5f;region.templateSelectionBoneIds=new[]{node.boneId}.Concat(node.mergedBoneIds).ToList();
                    foreach(var s in w.sources.Where(s=>!s.referenceOnly&&s.Renderer is SkinnedMeshRenderer))WorkspaceOperations.SetSelection(w,region,s,TemplateSelection.Select((SkinnedMeshRenderer)s.Renderer,region.templateSelectionBoneIds.Select(w.ResolveReference<Transform>).ToArray(),region.weightThreshold,false,Array.Empty<Transform>()));
                }
                if(set.proxies.Any(p=>p.draft.regionId==region.regionId))continue;
                var b=WorkspaceOperations.AddProxy(w,set,region,node.rule.shape);WorkspaceOperations.Refit(b);
            }
            return set;
        });
    }
}
}

