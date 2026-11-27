using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using ColliderForge.Runtime;

namespace ColliderForge {
[Serializable] public sealed class RagdollValues {
    public Vector3 position,scale=Vector3.one,center,axis,swingAxis,size;
    public Quaternion rotation=Quaternion.identity;
    public ShapeKind kind;
    public float radius,height,mass,low,high,swing1,swing2;
    public int direction,layer,solverIterations=20,solverVelocityIterations=4;
    public bool enabled,trigger,kinematic=true,gravity=true,collision,rigAlwaysEnabled;
}
public sealed class RagdollOutputAdapter : IOutputAdapter {
    public const string AdapterId="character-joint-ragdoll-v1";
    public string Id=>AdapterId;
    public string Version=>"1 / Unity 6000.5";
    public Type[] OwnedComponents=>new[]{typeof(Rigidbody),typeof(CharacterJoint),typeof(Collider),typeof(CFRagdollRig)};
    public string[] OwnedProperties=>typeof(RagdollValues).GetFields().Select(f=>f.Name).ToArray();
    public string[] ReadableProperties=>new[]{"position","rotation","size","radius","height","mass","low","high","swing1","swing2","rigAlwaysEnabled","solverIterations","solverVelocityIterations"};
    public string Validate(CharacterBinding b){try{RagdollOutput.Validate(b);return null;}catch(Exception e){return e.Message;}}
    public string BuildPlan(CharacterBinding b)=>RagdollOutput.Summary(b);
    public void Apply(CharacterBinding b,Collider target){if(target&&target!=b.OutputCollider)throw new InvalidOperationException("未知输出目标。");RagdollOutput.Apply(b);}
    public object ReadBack(CharacterBinding b,Collider target)=>RagdollOutput.Read(b);
    public bool Owns(CharacterBinding b,Component c)=>RagdollOutput.Owns(b,c);
}
public static class RagdollOutput {
    public static bool Is(CharacterBinding b)=>b&&b.draft&&b.workspace&&b.workspace.sets.Count(s=>s.setId==b.draft.setId&&s.profile.purpose==OutputPurpose.Ragdoll)==1;
    public static bool HasLedger(CharacterBinding b)=>b&&b.appliedAdapter==RagdollOutputAdapter.AdapterId;
    // Unity 6000.5 returns null attachedRigidbody for disabled colliders. Enabled outputs are checked against PhysX; disabled outputs also require the exact nearest body and ledger. Write verifies enabled actual ownership before restoring the requested disabled state.
    public static Rigidbody ExpectedBody(Collider c)=>c?(c.enabled&&c.gameObject.activeInHierarchy?c.attachedRigidbody:c.GetComponentInParent<Rigidbody>()):null;
    public static CFRagdollRig Rig(CharacterBinding b)=>b&&b.Root?b.Root.GetComponent<CFRagdollRig>():null;
    public static CharacterBinding[] Bindings(CharacterBinding b)=>b.workspace.AllBindings.Where(x=>(x.targetId??"")== (b.targetId??"")&&x.rootId==b.rootId&&Is(x)).ToArray();
    static int Entry(CharacterBinding b) {var r=Rig(b);if(!r)return -1;var ids=r.bindingIds.Select((s,i)=>(s,i)).Where(x=>x.s==b.bindingId||!string.IsNullOrEmpty(b.inheritedBindingId)&&x.s==b.inheritedBindingId).ToArray();return ids.Length==1?ids[0].i:-1;}
    public static Rigidbody Body(CharacterBinding b){var r=Rig(b);int i=Entry(b);return r&&i>=0&&i<r.bodies.Length?r.bodies[i]:null;}
    public static CharacterJoint Joint(CharacterBinding b){var r=Rig(b);int i=Entry(b);return r&&i>=0&&i<r.joints.Length?r.joints[i]:null;}
    public static bool Owns(CharacterBinding b,Component c){if(!HasLedger(b)||!c)return false;try{ValidateManifest(b);return c==b.OutputCollider||c==Body(b)||c==Joint(b)||c==Rig(b);}catch{return false;}}
    public static void Validate(CharacterBinding b) {
        if(!Is(b)||!b.Root||!b.Bone)throw new InvalidOperationException("布娃娃需要有效工作集与骨骼。");
        AuthoringTargets.ValidateWrite(b);RagdollGraph.Validate(b.workspace);
        if(EditorApplication.isPlayingOrWillChangePlaymode||string.IsNullOrEmpty(b.Root.gameObject.scene.path))throw new InvalidOperationException("请退出运行模式并保存目标场景。");
        if(!string.IsNullOrEmpty(b.appliedAdapter)&&!HasLedger(b))throw new InvalidOperationException("旧用途输出仍有归属，请新增布娃娃集合。");
        WorkspaceOperations.Validate(b);CapsuleGeometry.ValidateTransform(b.Bone);
        var node=RagdollGraph.Node(b);if(node==null||!node.enabled)throw new InvalidOperationException("代理骨骼未勾选；先显式删除旧Rig再改图。");
        RagdollGraph.Axes(b,out _,out _);
        var peers=Bindings(b);var nodes=b.workspace.ragdollBones.Where(n=>n.enabled).ToArray();
        if(peers.Length!=nodes.Length||peers.Select(RagdollGraph.Node).Distinct().Count()!=nodes.Length||nodes.Any(n=>!peers.Any(x=>RagdollGraph.Node(x)==n)))throw new InvalidOperationException("每个已选骨骼必须恰好有一个 Ragdoll 代理；请生成/整理代理。");
        var rig=Rig(b);
        if(rig) {
            if(rig.authoringId!=b.workspace.workspaceId||rig.bindingIds.Length!=rig.bodies.Length||rig.bodies.Length!=rig.colliders.Length||rig.joints.Length!=rig.bodies.Length||rig.bindingIds.Distinct().Count()!=rig.bindingIds.Length)throw new InvalidOperationException("Rig 归属或列表身份无效，禁止接管。");
            for(int i=0;i<rig.bodies.Length;i++)if(!rig.bodies[i]||!rig.colliders[i]||ExpectedBody(rig.colliders[i])!=rig.bodies[i]||!peers.Any(p=>p.bindingId==rig.bindingIds[i]||p.inheritedBindingId==rig.bindingIds[i]))throw new InvalidOperationException("Rig 列表含未登记组件或实际刚体归属错误。");
            if(rig.animator!=b.Root.GetComponentInChildren<Animator>(true))throw new InvalidOperationException("Rig Animator 引用外部改变。");
        }
        var body=b.Bone.GetComponent<Rigidbody>();var joints=b.Bone.GetComponents<Joint>();
        if(!HasLedger(b)) {if(body||joints.Length>0||!string.IsNullOrEmpty(b.outputId))throw new InvalidOperationException("骨骼已有未登记 Rigidbody/Joint/输出，禁止隐式接管。");}
        else {
            ValidateManifest(b);
            int i=Entry(b);if(!rig||i<0||!b.OutputCollider||rig.colliders[i]!=b.OutputCollider||body!=Body(b)||!body||body.transform!=b.Bone||b.OutputCollider.transform.parent!=b.Bone||ExpectedBody(b.OutputCollider)!=body)throw new InvalidOperationException("骨骼/Collider/Rig 身份或实际 attachedRigidbody 归属改变。");
            var joint=Joint(b);if(joints.Length!=(joint?1:0)||joint&&joints[0]!=joint)throw new InvalidOperationException("骨骼关节外部改变，禁止接管。");
            bool root=string.IsNullOrEmpty(node.parentBoneId);if(root&&joint||!root&&!joint)throw new InvalidOperationException("根/非根关节结构改变；请显式删除Rig后重建。");
            if(joint){var parent=peers.Single(p=>RagdollGraph.Node(p)==RagdollGraph.Parent(b.workspace,node));if(joint.connectedBody!=Body(parent))throw new InvalidOperationException("关节连接对象外部改变或图父改变；请显式删除Rig后重建。");}
            if(string.IsNullOrEmpty(b.lastApplied))throw new InvalidOperationException("布娃娃缺少字段基线。");
        }
        foreach(var h in b.Root.GetComponentsInChildren<HurtRegion>(true))if(!h.target||!h.ownedRigidbody||h.target.attachedRigidbody!=h.ownedRigidbody||h.ownedRigidbody.transform!=h.transform)throw new InvalidOperationException("受击 Collider 缺少独立刚体或归属错误。");
    }
    static readonly FieldInfo[] fields=typeof(RagdollValues).GetFields();
    static bool Equal(object a,object b){if(a is float x&&b is float y)return Mathf.Abs(x-y)<1e-5f;if(a is Vector3 v&&b is Vector3 z)return (v-z).sqrMagnitude<1e-10f;if(a is Quaternion q&&b is Quaternion r)return Quaternion.Angle(q,r)<.001f;return Equals(a,b);}
    static RagdollValues Decode(string json)=>JsonUtility.FromJson<RagdollValues>(json);
    static RagdollValues Intent(CharacterBinding b,Dictionary<ResolvedRagdollBone,float> masses=null) {
        var n=RagdollGraph.Node(b);var shape=b.draft.shape;RagdollGraph.Axes(b,out var axis,out var swing);
        return new RagdollValues{position=shape.center,rotation=shape.rotation,kind=shape.kind,size=shape.size,radius=shape.radius,height=shape.height,direction=shape.kind==ShapeKind.Capsule?1:0,mass=(masses??RagdollGraph.Masses(b.workspace,Bindings(b)))[n],axis=axis,swingAxis=swing,low=n.rule.twistLow,high=n.rule.twistHigh,swing1=n.rule.swing1,swing2=n.rule.swing2,layer=ColliderForgeProjectSettings.instance.Resolve(PhysicsLayerKey.Ragdoll),enabled=b.workspace.ragdoll.alwaysEnableColliders,rigAlwaysEnabled=b.workspace.ragdoll.alwaysEnableColliders,solverIterations=b.workspace.ragdoll.solverIterations,solverVelocityIterations=b.workspace.ragdoll.solverVelocityIterations};
    }
    static RagdollValues Desired(CharacterBinding b,RagdollValues next=null) {
        next??=Intent(b);if(HasLedger(b)&&!string.IsNullOrEmpty(b.lastApplied)&&!string.IsNullOrEmpty(b.keptIntent)){var prior=Decode(b.keptIntent);var baseline=Decode(b.lastApplied);foreach(var f in fields.Where(f=>b.keptFields.Contains(f.Name)))if(Equal(f.GetValue(prior),f.GetValue(next)))f.SetValue(next,f.GetValue(baseline));}return next;
    }
    public static RagdollValues Read(CharacterBinding b)=>Read(b,Intent(b));
    static RagdollValues Read(CharacterBinding b,RagdollValues v) {
        var c=b.OutputCollider;var body=Body(b);var j=Joint(b);var s=CapsuleWriter.ReadShape(c);
        v.position=c.transform.localPosition;v.rotation=c.transform.localRotation;v.scale=c.transform.localScale;v.center=s.center;v.kind=s.kind;v.direction=c is CapsuleCollider cap?cap.direction:0;v.radius=s.radius;v.height=s.height;v.size=s.size;v.layer=c.gameObject.layer;v.trigger=c.isTrigger;v.enabled=c.enabled;v.mass=body.mass;v.kinematic=body.isKinematic;v.gravity=body.useGravity;v.rigAlwaysEnabled=Rig(b).alwaysEnableColliders;v.solverIterations=Rig(b).solverIterations;v.solverVelocityIterations=Rig(b).solverVelocityIterations;
        if(j){v.axis=j.axis;v.swingAxis=j.swingAxis;v.low=j.lowTwistLimit.limit;v.high=j.highTwistLimit.limit;v.swing1=j.swing1Limit.limit;v.swing2=j.swing2Limit.limit;v.collision=j.enableCollision;}return v;
    }
    static IEnumerable<FieldInfo> Relevant(CharacterBinding b) {var kind=b.OutputCollider?CapsuleWriter.KindOf(b.OutputCollider):b.draft.shape.kind;bool joint=!string.IsNullOrEmpty(RagdollGraph.Node(b).parentBoneId);return fields.Where(f=>!(joint&&new[]{"rigAlwaysEnabled","solverIterations","solverVelocityIterations"}.Contains(f.Name))&&!(kind==ShapeKind.Box&&(f.Name=="radius"||f.Name=="height"))&&!(kind!=ShapeKind.Box&&f.Name=="size")&&!(kind==ShapeKind.Sphere&&f.Name=="height")&&(joint||!new[]{"axis","swingAxis","low","high","swing1","swing2","collision"}.Contains(f.Name)));}
    public static List<PropertyDifference> Differences(CharacterBinding b)=>Differences(b,null);
    static List<PropertyDifference> Differences(CharacterBinding b,Dictionary<ResolvedRagdollBone,float> masses) {
        var result=new List<PropertyDifference>();if(!HasLedger(b)||!b.OutputCollider||string.IsNullOrEmpty(b.lastApplied))return result;
        using var scope=b.workspace.UseTarget(b.targetId);var old=Decode(b.lastApplied);masses??=RagdollGraph.Masses(b.workspace,Bindings(b));var current=Read(b,Intent(b,masses));var desired=Desired(b,Intent(b,masses));
        foreach(var f in Relevant(b)){var a=f.GetValue(old);var c=f.GetValue(current);var d=f.GetValue(desired);bool external=!Equal(a,c),write=!Equal(c,d);if(external||write)result.Add(new PropertyDifference{property=f.Name,baseline=a.ToString(),current=c.ToString(),desired=d.ToString(),externalChanged=external,intentChanged=!Equal(a,d),write=write,conflict=external&&write});}return result;
    }
    public static void Resolve(CharacterBinding b,string key,ConflictChoice choice) {
        using var scope=b.workspace.UseTarget(b.targetId);if(!Differences(b).Any(d=>d.property==key&&d.conflict))throw new InvalidOperationException("字段已无冲突。");
        if(new[]{"layer","trigger","kinematic","gravity"}.Contains(key)&&choice!=ConflictChoice.Overwrite)throw new InvalidOperationException("布娃娃固定物理规则只能覆盖恢复。");
        if(choice==ConflictChoice.ReadBack&&!new RagdollOutputAdapter().ReadableProperties.Contains(key))throw new InvalidOperationException("此字段不可回读。");
        AuthoringTransaction.Run(b.workspace,"解决布娃娃字段冲突",()=>{SavedCreationScope.RecordObjects(new UnityEngine.Object[]{b,b.draft,b.workspace},"布娃娃冲突");var current=Read(b);var baseline=Decode(b.lastApplied);var f=fields.Single(x=>x.Name==key);f.SetValue(baseline,f.GetValue(current));b.lastApplied=JsonUtility.ToJson(baseline);var kept=b.keptFields.ToList();kept.Remove(key);
            if(choice==ConflictChoice.KeepExternal){var intent=Intent(b);var prior=string.IsNullOrEmpty(b.keptIntent)?intent:Decode(b.keptIntent);f.SetValue(prior,f.GetValue(intent));b.keptIntent=JsonUtility.ToJson(prior);kept.Add(key);}
            if(choice==ConflictChoice.ReadBack){var s=b.draft.shape;var n=RagdollGraph.Node(b);switch(key){case "solverIterations":b.workspace.ragdoll.solverIterations=current.solverIterations;break;case "solverVelocityIterations":b.workspace.ragdoll.solverVelocityIterations=current.solverVelocityIterations;break;case "rigAlwaysEnabled":b.workspace.ragdoll.alwaysEnableColliders=current.rigAlwaysEnabled;break;case "position":s.center=current.position;break;case "rotation":s.rotation=current.rotation;break;case "size":s.size=current.size;break;case "radius":s.radius=current.radius;break;case "height":s.height=current.height;break;case "mass":n.massOverride=current.mass;break;case "low":n.rule.twistLow=current.low;break;case "high":n.rule.twistHigh=current.high;break;case "swing1":n.rule.swing1=current.swing1;break;case "swing2":n.rule.swing2=current.swing2;break;}if(!s.IsValid)throw new InvalidOperationException("回读形状无效。");b.draft.shape=s;RagdollGraph.Validate(b.workspace);RagdollGraph.Masses(b.workspace,Bindings(b));EditorUtility.SetDirty(b.draft);EditorUtility.SetDirty(b.workspace);}
            b.keptFields=kept.ToArray();EditorUtility.SetDirty(b);return true;});
    }
    public static string Summary(CharacterBinding b) {
        var peers=Bindings(b);var masses=RagdollGraph.Masses(b.workspace,peers);return "整个 Rig 原子写入；骨骼 Rigidbody / 非根 CharacterJoint / CF_Rag 子 Collider。受影响刚体：\n"+string.Join("\n",peers.Where(p=>!HasLedger(p)||Differences(p).Any(d=>d.write)).Select(p=>p.Bone.name+" → "+masses[RagdollGraph.Node(p)].ToString("F3")+" kg"));
    }
    // Read-only fallback for a plan whose derived intent cannot be validated.
    // Native values and plain draft fields remain comparable even when axes or
    // volume mass fail transform/selection validation. Never use this to write.
    static List<PropertyDifference> StatusDifferences(CharacterBinding b,List<PlanIssue> issues,out bool invalidIntent) {
        invalidIntent=false;var old=Decode(b.lastApplied);var current=Read(b,Decode(b.lastApplied));var n=RagdollGraph.Node(b);var s=b.draft.shape;
        var desired=new RagdollValues{position=s.center,rotation=s.rotation,kind=s.kind,size=s.size,radius=s.radius,height=s.height,direction=s.kind==ShapeKind.Capsule?1:0,mass=old.mass,axis=old.axis,swingAxis=old.swingAxis,low=n?.rule?.twistLow??old.low,high=n?.rule?.twistHigh??old.high,swing1=n?.rule?.swing1??old.swing1,swing2=n?.rule?.swing2??old.swing2,layer=ColliderForgeProjectSettings.instance.Resolve(PhysicsLayerKey.Ragdoll),enabled=b.workspace.ragdoll.alwaysEnableColliders,rigAlwaysEnabled=b.workspace.ragdoll.alwaysEnableColliders,solverIterations=b.workspace.ragdoll.solverIterations,solverVelocityIterations=b.workspace.ragdoll.solverVelocityIterations};
        try{RagdollGraph.Axes(b,out desired.axis,out desired.swingAxis);}catch(Exception e){var status=PlanDiagnostics.Classify(e.Message);issues.Add(new PlanIssue(status,e.Message));invalidIntent|=status!=ValidationStatus.UnsupportedTransform;}
        try{desired.mass=RagdollGraph.Masses(b.workspace,Bindings(b))[n];}catch(Exception e){var status=PlanDiagnostics.Classify(e.Message);issues.Add(new PlanIssue(status,e.Message));invalidIntent|=status!=ValidationStatus.UnsupportedTransform;}
        desired=Desired(b,desired);var result=new List<PropertyDifference>();var relevant=n!=null?Relevant(b):fields;
        foreach(var f in relevant){var a=f.GetValue(old);var c=f.GetValue(current);var d=f.GetValue(desired);bool external=!Equal(a,c),write=!Equal(c,d);if(external||write)result.Add(new PropertyDifference{property=f.Name,baseline=a.ToString(),current=c.ToString(),desired=d.ToString(),externalChanged=external,intentChanged=!Equal(a,d),write=write,conflict=external&&write});}return result;
    }
    public static WritePlan Plan(CharacterBinding b) {
        using var identities=CharacterBinding.ReadIdentityScope();
        using var scope=b.workspace.UseTarget(b.targetId);var peers=Bindings(b);var issues=ProjectPhysics.Validate(OutputPurpose.Ragdoll).ToList();var sync=SyncStatus.Draft;
        bool created=peers.Any(p=>!HasLedger(p)),changed=false,external=false,conflict=false,intentConflict=false,missing=false,replace=false;var kinds=new Dictionary<CharacterBinding,ShapeKind>();
        foreach(var p in peers) {
            if(!HasLedger(p))continue;
            if(!p.OutputCollider||!Body(p)||!Rig(p)||p.ownedOutputComponents.Any(id=>id.StartsWith(typeof(CharacterJoint).FullName+"|",StringComparison.Ordinal))&&!Joint(p)||string.IsNullOrEmpty(p.lastApplied)){missing=true;continue;}
            try{if(Decode(p.lastApplied)==null){missing=true;continue;}}catch{missing=true;continue;}
            try{kinds[p]=CapsuleWriter.KindOf(p.OutputCollider);}catch(Exception e){issues.Add(new PlanIssue(ValidationStatus.BindingInvalid,p.name+"：受控输出类型已改变，拒绝接管。"+e.Message));external=true;continue;}
            List<PropertyDifference> diffs;var targetKind=p.draft.shape.kind;
            try{diffs=Differences(p);targetKind=Desired(p).kind;}catch(Exception e){issues.Add(new PlanIssue(PlanDiagnostics.Classify(e.Message),e.Message));try{diffs=StatusDifferences(p,issues,out var invalidIntent);changed|=invalidIntent;}catch(Exception readError){issues.Add(new PlanIssue(ValidationStatus.BindingInvalid,p.name+"：无法读取受控组件，保持输出。"+readError.Message));external=true;continue;}}
            changed|=diffs.Any(d=>d.write);external|=diffs.Any(d=>d.externalChanged);conflict|=diffs.Any(d=>d.conflict);intentConflict|=diffs.Any(d=>d.conflict&&d.intentChanged);replace|=kinds[p]!=targetKind;
        }
        sync=missing?SyncStatus.Missing:intentConflict?SyncStatus.Conflict:external?SyncStatus.ExternallyModified:changed||peers.Any(p=>p.draft.needsRefit)?SyncStatus.Modified:created?SyncStatus.Draft:SyncStatus.Synced;
        if(replace&&peers.Any(p=>p.replacementReferences.Count>0))issues.Add(new PlanIssue(ValidationStatus.BindingInvalid,"先显式处理上次 Replace 的待重连引用。"));issues.AddRange(PlanDiagnostics.Collect(peers));
        foreach(var p in peers)try{Validate(p);}catch(Exception e){issues.Add(new PlanIssue(PlanDiagnostics.Classify(e.Message),p.name+": "+e.Message));}
        string summary="整个 Rig 原子写入；骨骼 Rigidbody / 非根 CharacterJoint / CF_Rag 子 Collider。";
        try {
            var masses=RagdollGraph.Masses(b.workspace,peers);
            foreach(var n in masses.Keys){if(masses[n]<b.workspace.ragdoll.minimumMass)issues.Add(new PlanIssue(ValidationStatus.Valid,n.rule.boneKey+" 质量低于最小值 "+b.workspace.ragdoll.minimumMass,false));var parent=RagdollGraph.Parent(b.workspace,n);if(parent!=null&&Mathf.Max(masses[n],masses[parent])/Mathf.Min(masses[n],masses[parent])>10)issues.Add(new PlanIssue(ValidationStatus.Valid,n.rule.boneKey+" 相邻质量比超过 1:10",false));}
            summary+="受影响刚体：\n"+string.Join("\n",peers.Where(p=>!HasLedger(p)||Differences(p,masses).Any(d=>d.write)).Select(p=>p.Bone.name+" → "+masses[RagdollGraph.Node(p)].ToString("F3")+" kg"));
        }catch(Exception e){issues.Add(new PlanIssue(PlanDiagnostics.Classify(e.Message),e.Message));}
        if(replace)foreach(var p in peers.Where(p=>kinds.TryGetValue(p,out var kind)&&kind!=p.draft.shape.kind)){var references=ReplacementReferences.Scan(p.OutputCollider,p);summary+="\nReplace "+p.name+"：\n"+string.Join("\n",references.Select(r=>r.description));var blocker=ReplacementReferences.Blocker(references,p.draft.shape.kind);if(!string.IsNullOrEmpty(blocker))issues.Add(new PlanIssue(ValidationStatus.BindingInvalid,blocker));}
        var action=issues.Any(i=>i.error)?WriteAction.Invalid:conflict?WriteAction.Conflict:replace?WriteAction.Replace:created?WriteAction.Create:changed?WriteAction.Update:WriteAction.Keep;
        return new WritePlan(action,summary+(conflict?"\n请逐代理解决外部字段冲突。":""),action==WriteAction.Invalid||action==WriteAction.Conflict?PlanAction.Skip:replace?PlanAction.Replace:created?PlanAction.Create:changed?PlanAction.Update:PlanAction.Keep,sync,issues.ToArray());
    }
    public static void Apply(CharacterBinding b) {
        using var scope=b.workspace.UseTarget(b.targetId);var plan=Plan(b);if(!plan.CanApply)throw new InvalidOperationException(plan.Details);if(plan.action==WriteAction.Keep)return;
        AuthoringTransaction.Run(b.workspace,"写入完整布娃娃",()=>{
            var peers=Bindings(b);var rig=Rig(b);if(!rig)rig=SavedCreationScope.AddComponent<CFRagdollRig>(b.Root.gameObject);
            // Snapshot all intent before creating components, then commit the shared Rig once.
            var masses=RagdollGraph.Masses(b.workspace,peers);var states=peers.ToDictionary(p=>p,p=>Desired(p,Intent(p,masses)));var bodies=new Rigidbody[peers.Length];var colliders=new Collider[peers.Length];var joints=new CharacterJoint[peers.Length];
            for(int i=0;i<peers.Length;i++){var p=peers[i];bodies[i]=Body(p);if(!bodies[i])bodies[i]=SavedCreationScope.AddComponent<Rigidbody>(p.Bone.gameObject);colliders[i]=p.OutputCollider;if(!colliders[i]){var go=new GameObject("CF_Rag_"+p.bindingId);SavedCreationScope.RegisterCreated(go,"布娃娃Collider");SavedCreationScope.SetTransformParent(go.transform,p.Bone,"绑定骨骼");colliders[i]=(Collider)SavedCreationScope.AddComponent(go,TypeOf(states[p].kind));}else if(CapsuleWriter.KindOf(colliders[i])!=states[p].kind){if(colliders[i].GetComponents<Component>().Length!=2||colliders[i].transform.childCount!=0)throw new InvalidOperationException("Collider节点有用户组件，拒绝替换。");var refs=ReplacementReferences.Scan(colliders[i],p);var go=colliders[i].gameObject;Undo.DestroyObjectImmediate(colliders[i]);colliders[i]=(Collider)SavedCreationScope.AddComponent(go,TypeOf(states[p].kind));ReplacementReferences.Record(p,refs,colliders[i]);}
                if(!string.IsNullOrEmpty(RagdollGraph.Node(p).parentBoneId)){joints[i]=Joint(p);if(!joints[i])joints[i]=SavedCreationScope.AddComponent<CharacterJoint>(p.Bone.gameObject);}
            }
            SavedCreationScope.RegisterCompleteObjectUndo(rig,"布娃娃组件清单");rig.authoringId=b.workspace.workspaceId;rig.bindingIds=peers.Select(p=>p.bindingId).ToArray();rig.bodies=bodies;rig.colliders=colliders;rig.joints=joints;rig.RecordAuthoringReferences();rig.animator=b.Root.GetComponentInChildren<Animator>(true);var rigState=states[peers.Single(p=>string.IsNullOrEmpty(RagdollGraph.Node(p).parentBoneId))];rig.alwaysEnableColliders=rigState.rigAlwaysEnabled;rig.solverIterations=rigState.solverIterations;rig.solverVelocityIterations=rigState.solverVelocityIterations;
            for(int i=0;i<peers.Length;i++){var p=peers[i];SavedCreationScope.RecordObject(p,"布娃娃身份账本");p.outputId=CharacterBinding.Id(colliders[i]);p.outputNodeToken=p.bindingId;p.appliedAdapter=RagdollOutputAdapter.AdapterId;p.CacheOutput(colliders[i]);Write(p,states[p]);CapsuleWriter.BeforeCommit?.Invoke(p,colliders[i]);p.lastApplied=JsonUtility.ToJson(Read(p));p.ragdollIdentityCache=null;RefreshManifest(p);EditorUtility.SetDirty(p);}
            PrefabUtility.RecordPrefabInstancePropertyModifications(rig);EditorSceneManager.MarkSceneDirty(b.Root.gameObject.scene);return true;
        });AuthoringEditSession.Applied(b.workspace);
    }
    static Type TypeOf(ShapeKind kind)=>kind==ShapeKind.Box?typeof(BoxCollider):kind==ShapeKind.Sphere?typeof(SphereCollider):typeof(CapsuleCollider);
    public static void ValidateManifest(CharacterBinding b) {
        if(!Rig(b)||!Rig(b).HasExactAuthoringReferences())throw new InvalidOperationException("Rig 精确序列化组件见证不符，拒绝替换或未登记组件。");
        if(b.ragdollCacheRoot!=b.Root){b.ragdollIdentityCache=null;b.ragdollCacheRoot=b.Root;}
        var components=new Component[]{b.OutputCollider,Body(b),Joint(b),Rig(b)}.Where(c=>c).ToArray();
        // Unity may recycle the same localFileId when replacing a component of
        // the same type on the same GameObject. Preserve live object identity too.
        // The serialized witness also survives Undo/Redo and domain reload.
        // A transient cache must not reject a legitimate restored component.
        var actual=components.Select(c=>c.GetType().FullName+"|"+CharacterBinding.Id(Persistent(c))).ToArray();
        if(!b.ownedOutputComponents.OrderBy(x=>x).SequenceEqual(actual.OrderBy(x=>x)))throw new InvalidOperationException("受控组件持久身份与账本不符，禁止接管替换组件。");
        b.ragdollIdentityCache=components;
    }
    static void Write(CharacterBinding b,RagdollValues v) {
        var body=Body(b);var c=b.OutputCollider;var joint=Joint(b);SavedCreationScope.RecordObjects(new UnityEngine.Object[]{body,c,c.transform,c.gameObject},"布娃娃字段");body.mass=v.mass;body.isKinematic=v.kinematic;body.useGravity=v.gravity;
        c.transform.localPosition=v.position;c.transform.localRotation=v.rotation;c.transform.localScale=v.scale;c.enabled=true;c.isTrigger=v.trigger;c.gameObject.layer=v.layer;
        if(c is CapsuleCollider cap){cap.center=v.center;cap.direction=v.direction;cap.radius=v.radius;cap.height=v.height;}if(c is BoxCollider box){box.center=v.center;box.size=v.size;}if(c is SphereCollider sphere){sphere.center=v.center;sphere.radius=v.radius;}
        if(joint){SavedCreationScope.RecordObject(joint,"关节字段");var parent=RagdollGraph.Parent(b.workspace,RagdollGraph.Node(b));joint.connectedBody=Body(Bindings(b).Single(p=>RagdollGraph.Node(p)==parent));joint.axis=v.axis;joint.swingAxis=v.swingAxis;var low=joint.lowTwistLimit;low.limit=v.low;joint.lowTwistLimit=low;var high=joint.highTwistLimit;high.limit=v.high;joint.highTwistLimit=high;var s1=joint.swing1Limit;s1.limit=v.swing1;joint.swing1Limit=s1;var s2=joint.swing2Limit;s2.limit=v.swing2;joint.swing2Limit=s2;joint.enableCollision=v.collision;PrefabUtility.RecordPrefabInstancePropertyModifications(joint);}
        Physics.SyncTransforms();if(c.attachedRigidbody!=body)throw new InvalidOperationException("实际Collider刚体归属检查失败： collider="+c.name+" enabled="+c.enabled+" body="+(body?body.name:"null")+" actual="+(c.attachedRigidbody?c.attachedRigidbody.name:"null")+" parent="+c.transform.parent.name+" active="+c.gameObject.activeInHierarchy+" nearestExact="+(c.GetComponentInParent<Rigidbody>()==body)+" bodyDetect="+body.detectCollisions+" bodyKinematic="+body.isKinematic+" scene="+c.gameObject.scene.handle+" bodyScene="+body.gameObject.scene.handle);c.enabled=v.enabled;foreach(var o in new UnityEngine.Object[]{body,c,c.transform,c.gameObject})PrefabUtility.RecordPrefabInstancePropertyModifications(o);
    }
    public static void RefreshManifest(CharacterBinding b) {
        if(b.ragdollCacheRoot!=b.Root){b.ragdollIdentityCache=null;b.ragdollCacheRoot=b.Root;}
        if(!HasLedger(b))return;var list=new Component[]{b.OutputCollider,Body(b),Joint(b),Rig(b)}.Where(c=>c).ToArray();
        if(!Rig(b)||!Rig(b).HasExactAuthoringReferences())throw new InvalidOperationException("组件已被替换，保存不能重新认领。");
        b.ragdollIdentityCache=list;b.ownedOutputComponents=list.Select(c=>c.GetType().FullName+"|"+CharacterBinding.Id(Persistent(c))).ToArray();
    }
    static Component Persistent(Component c) {
        var root=c.transform;while(root.parent)root=root.parent;var path=root.gameObject.scene.path;if(!path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))return c;var asset=AssetDatabase.LoadAssetAtPath<GameObject>(path);if(!asset)return c;
        var indices=new Stack<int>();for(var t=c.transform;t!=root;t=t.parent)indices.Push(t.GetSiblingIndex());var target=asset.transform;foreach(var i in indices){if(i>=target.childCount)return c;target=target.GetChild(i);}var values=target.GetComponents(c.GetType());int index=Array.IndexOf(c.GetComponents(c.GetType()),c);return index>=0&&index<values.Length?values[index]:c;
    }
    public static void Inherit(CharacterBinding source,CharacterBinding target,Collider output) {
        SavedCreationScope.RecordObject(target,"继承布娃娃账本");target.outputId=CharacterBinding.Id(output);target.outputNodeToken="";target.inheritedBindingId=source.bindingId;target.appliedAdapter=source.appliedAdapter;target.lastApplied=source.lastApplied;target.keptIntent=source.keptIntent;target.keptFields=(string[])source.keptFields.Clone();target.ragdollIdentityCache=null;RefreshManifest(target);EditorUtility.SetDirty(target);
    }
    public static void DeleteRig(CharacterBinding b) {
        using var scope=b.workspace.UseTarget(b.targetId);var peers=Bindings(b);var rig=Rig(b);if(!rig)return;
        foreach(var p in peers){AuthoringTargets.ValidateWrite(p);if(!HasLedger(p))throw new InvalidOperationException("Rig账本不完整。");ValidateManifest(p);if(!Body(p)||Body(p).transform!=p.Bone||!p.OutputCollider||p.OutputCollider.transform.parent!=p.Bone||ExpectedBody(p.OutputCollider)!=Body(p))throw new InvalidOperationException("旧输出身份或实际归属不符。");}
        if(EditorApplication.isPlayingOrWillChangePlaymode||rig.authoringId!=b.workspace.workspaceId)throw new InvalidOperationException("运行中或Rig归属不符，禁止删除。");
        var owned=rig.colliders.ToArray();foreach(var body in rig.bodies){if(b.Root.GetComponentsInChildren<Collider>(true).Any(c=>ExpectedBody(c)==body&&!owned.Contains(c)))throw new InvalidOperationException("刚体仍被用户Collider引用，拒绝删除。");if(Resources.FindObjectsOfTypeAll<Joint>().Any(j=>j.connectedBody==body&&!rig.joints.Contains(j)))throw new InvalidOperationException("刚体仍被用户Joint引用，拒绝删除。");}
        if(owned.Any(c=>c.transform.childCount!=0||c.GetComponents<Component>().Length!=2))throw new InvalidOperationException("输出节点有用户内容，拒绝删除。");
        AuthoringTransaction.Run(b.workspace,"显式删除受控Rig",()=>{foreach(var j in rig.joints.Where(j=>j))Undo.DestroyObjectImmediate(j);foreach(var c in owned)Undo.DestroyObjectImmediate(c.gameObject);foreach(var body in rig.bodies)Undo.DestroyObjectImmediate(body);Undo.DestroyObjectImmediate(rig);foreach(var p in peers){SavedCreationScope.RecordObject(p,"清空Rig账本");p.appliedAdapter="";p.outputId="";p.outputNodeToken="";p.inheritedBindingId="";p.lastApplied="";p.keptIntent="";p.keptFields=Array.Empty<string>();p.ownedOutputComponents=Array.Empty<string>();p.ragdollIdentityCache=null;EditorUtility.SetDirty(p);}return true;});
    }
}
}




