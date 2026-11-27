using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using ColliderForge.Runtime;
namespace ColliderForge {
// One generated data component per set/target. All peer ledgers and array entries
// are committed in one Undo transaction; existing user components are never adopted.
public static class AttackOutput {
    public const string AdapterId="attack-data-v1";
    [Serializable] sealed class State {
        public string attachment,attackGroupId;
        public ShapeKind kind;public Vector3 center,size;public Quaternion rotation;public float radius,height;
    }
    static readonly string[] Fields={"attachment","attackGroupId","kind","center","rotation","size","radius","height"};
    public static bool Is(CharacterBinding b)=>b&&b.draft&&(b.workspace?b.workspace.sets.Count(s=>s.setId==b.draft.setId&&s.profile!=null&&s.profile.purpose==OutputPurpose.AttackHitBox)==1:b.profile!=null&&b.profile.purpose==OutputPurpose.AttackHitBox);
    public static bool HasLedger(CharacterBinding b)=>b&&b.appliedAdapter==AdapterId;
    public static CharacterBinding[] Peers(CharacterBinding b)=>b.workspace.AllBindings.Where(x=>x.targetId==b.targetId&&x.rootId==b.rootId&&x.draft.setId==b.draft.setId).ToArray();
    static string Key(CharacterBinding b)=>b.workspace.workspaceId+"/"+b.draft.setId;
    public static CFHitBoxGroup Output(CharacterBinding b) {
        if(!b||!b.Root||string.IsNullOrEmpty(b.outputId))return null;
        var direct=CharacterBinding.Resolve<CFHitBoxGroup>(b.outputId);
        if(direct&&!EditorUtility.IsPersistent(direct)&&direct.transform.IsChildOf(b.Root))return direct;
        // Only a newly generated unsaved Prefab component can require token lookup.
        if(string.IsNullOrEmpty(b.outputNodeToken)||!b.Root.gameObject.scene.path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))return null;
        var found=b.Root.GetComponentsInChildren<CFHitBoxGroup>(true).Where(x=>x.transform.parent==b.Root&&x.name=="CF_Attack_"+b.outputNodeToken&&x.authoringKey==Key(b)).ToArray();return found.Length==1?found[0]:null;
    }
    static State Intent(CharacterBinding b)=>new State{attachment=CharacterBinding.Id(b.Bone),attackGroupId=b.draft.attackGroupId,kind=b.draft.shape.kind,center=b.draft.shape.center,rotation=b.draft.shape.rotation,size=b.draft.shape.size,radius=b.draft.shape.radius,height=b.draft.shape.height};
    static State Read(CharacterBinding b) {
        var group=Output(b);var shape=group?group.shapes.SingleOrDefault(x=>x!=null&&x.shapeId==b.draft.proxyId):null;
        if(shape==null)throw new InvalidOperationException("攻击形状数据丢失或重复；禁止自动认领/重建。");
        return new State{attachment=CharacterBinding.Id(shape.attachment),attackGroupId=shape.attackGroupId,kind=(ShapeKind)shape.kind,center=shape.localPosition,rotation=shape.localRotation,size=shape.size,radius=shape.radius,height=shape.height};
    }
    static State Decode(string json)=>JsonUtility.FromJson<State>(json);
    static FieldInfo Field(string key)=>typeof(State).GetField(key);
    static bool Equal(object a,object b)=>a is Quaternion qa&&b is Quaternion qb?Quaternion.Angle(qa,qb)<.001f:a is Vector3 va&&b is Vector3 vb?(va-vb).sqrMagnitude<1e-12f:a is float fa&&b is float fb?Mathf.Abs(fa-fb)<1e-6f:Equals(a,b);
    static State Desired(CharacterBinding b) {
        var s=Intent(b);if(HasLedger(b)&&!string.IsNullOrEmpty(b.keptIntent)){var prior=Decode(b.keptIntent);var baseline=Decode(b.lastApplied);foreach(var key in b.keptFields.Where(Fields.Contains)){var f=Field(key);if(Equal(f.GetValue(prior),f.GetValue(s)))f.SetValue(s,f.GetValue(baseline));}}return s;
    }
    public static List<PropertyDifference> Differences(CharacterBinding b) {
        var list=new List<PropertyDifference>();if(!HasLedger(b)||string.IsNullOrEmpty(b.lastApplied))return list;
        var old=Decode(b.lastApplied);var now=Read(b);var next=Desired(b);
        foreach(var key in Fields) {
            if(key=="size"&&next.kind!=ShapeKind.Box||key=="radius"&&next.kind==ShapeKind.Box||key=="height"&&next.kind!=ShapeKind.Capsule)continue;
            var f=Field(key);var a=f.GetValue(old);var c=f.GetValue(now);var d=f.GetValue(next);bool external=!Equal(a,c),write=!Equal(c,d);
            if(external||write)list.Add(new PropertyDifference{property=key,baseline=a?.ToString(),current=c?.ToString(),desired=d?.ToString(),externalChanged=external,intentChanged=!Equal(a,d),write=write,conflict=external&&write});
        }return list;
    }
    static CapsuleShape Shape(State s)=>new CapsuleShape{kind=s.kind,center=s.center,rotation=s.rotation,size=s.size,radius=s.radius,height=s.height};
    static void ValidateState(CharacterBinding b,State s) {
        var attachment=CharacterBinding.Resolve<Transform>(s.attachment);
        if(!attachment||!attachment.IsChildOf(b.Root))throw new InvalidOperationException("挂点丢失或不属于目标角色。");
        if(string.IsNullOrWhiteSpace(s.attackGroupId))throw new InvalidOperationException("attackGroupId 不能为空。");
        if(!Shape(s).IsValid)throw new InvalidOperationException("攻击形状尺寸或局部位姿无效。");
        CapsuleGeometry.ValidateTransform(attachment);NativeShapeGeometry.Scale(attachment,Shape(s));
    }
    static void Validate(CharacterBinding b) {
        if(!Is(b)||!b.workspace||!b.Root||!b.Bone)throw new InvalidOperationException("需要工作集、角色和骨骼/武器挂点。");
        AuthoringTargets.ValidateWrite(b);WorkspaceOperations.Validate(b);if(b.draft.fitted.IsValid)throw new InvalidOperationException("攻击数据不能沿用网格拟合基线；请在攻击输出集中新建手摆代理。");
        if(EditorApplication.isPlayingOrWillChangePlaymode||!b.Root.gameObject.scene.IsValid()||string.IsNullOrEmpty(b.Root.gameObject.scene.path)||EditorUtility.IsPersistent(b.Root))throw new InvalidOperationException("请退出运行模式并打开已保存目标。");
        if(!string.IsNullOrEmpty(b.appliedAdapter)&&!HasLedger(b)||!string.IsNullOrEmpty(b.outputId)&&!HasLedger(b))throw new InvalidOperationException("旧用途账本未解除，请新增攻击输出集。");
        ValidateState(b,Intent(b));ValidateState(b,Desired(b));
        var group=Output(b);
        if(HasLedger(b)&&(!group||string.IsNullOrEmpty(b.lastApplied)))throw new InvalidOperationException("已管理攻击组丢失或缺少基线，禁止自动重建。");
        if(group) {
            if(group.authoringKey!=Key(b)||group.transform.parent!=b.Root||group.transform.localPosition!=Vector3.zero||group.transform.localRotation!=Quaternion.identity||group.transform.localScale!=Vector3.one)throw new InvalidOperationException("攻击组归属或节点结构已改变。");
            var peers=Peers(b);var ids=group.shapes.Select(x=>x?.shapeId).ToArray();
            if(ids.Any(string.IsNullOrEmpty)||ids.Distinct().Count()!=ids.Length||ids.Any(id=>!peers.Any(p=>p.draft.proxyId==id)))throw new InvalidOperationException("攻击组有未知、重复或空形状，禁止覆盖。");
            Read(b);
        }
        foreach(var candidate in AssetDatabase.FindAssets("t:CharacterWorkspace").Concat(AssetDatabase.FindAssets("t:CharacterBinding")).Distinct().SelectMany(g=>AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(g))).OfType<CharacterBinding>()) {
            if(candidate==b)continue;
            if(candidate.bindingId==b.bindingId||CharacterBinding.SameOutput(candidate,b)&&(candidate.workspace!=b.workspace||candidate.targetId!=b.targetId||candidate.draft.setId!=b.draft.setId||candidate.draft.proxyId==b.draft.proxyId))throw new InvalidOperationException("攻击输出或绑定身份重复，禁止认领。");
        }
    }
    public static WritePlan Plan(CharacterBinding b) {
        var sync=SyncStatus.Draft;var issues=new List<PlanIssue>();bool create=false,write=false,external=false,conflict=false,intentConflict=false,missing=false;
        try {
            if(!b||!b.workspace)throw new InvalidOperationException("需要有效攻击工作集。");
            using var scope=b.workspace.UseTarget(b.targetId);var peers=Peers(b);
            if(!peers.Contains(b))throw new InvalidOperationException("攻击绑定不属于此目标输出集。");
            foreach(var peer in peers) {
                if(!HasLedger(peer)){create=true;continue;}
                if(!Output(peer)||string.IsNullOrEmpty(peer.lastApplied)){missing=true;continue;}
                try{var diffs=Differences(peer);write|=diffs.Any(x=>x.write);external|=diffs.Any(x=>x.externalChanged);conflict|=diffs.Any(x=>x.conflict);intentConflict|=diffs.Any(x=>x.conflict&&x.intentChanged);}catch{missing=true;}
            }
            sync=missing?SyncStatus.Missing:intentConflict?SyncStatus.Conflict:external?SyncStatus.ExternallyModified:write?SyncStatus.Modified:create?SyncStatus.Draft:SyncStatus.Synced;
            issues.AddRange(PlanDiagnostics.Collect(peers));
            foreach(var peer in peers)try{Validate(peer);}catch(Exception e){issues.Add(new PlanIssue(PlanDiagnostics.Classify(e.Message),peer.name+": "+e.Message));}
            if(peers.Where(HasLedger).Select(Output).Where(x=>x).Distinct().Count()>1)issues.Add(new PlanIssue(ValidationStatus.BindingInvalid,"同一攻击输出集指向多个组，禁止写入。"));
            var action=issues.Any(i=>i.error)?WriteAction.Invalid:conflict?WriteAction.Conflict:create?WriteAction.Create:write?WriteAction.Update:WriteAction.Keep;
            var planned=action==WriteAction.Invalid||action==WriteAction.Conflict?PlanAction.Skip:create?PlanAction.Create:write?PlanAction.Update:PlanAction.Keep;
            return new WritePlan(action,$"攻击纯数据：{peers.Length} 个手摆形状；{peers.Select(x=>x.draft.attackGroupId).Distinct().Count()} 个 attackGroupId。覆盖 N/A；不生成 Collider / Layer。"+(conflict?"\n存在外部字段修改，请逐字段解决。":""),planned,sync,issues.ToArray());
        }catch(Exception e){issues.Add(new PlanIssue(PlanDiagnostics.Classify(e.Message),e.Message));return new WritePlan(WriteAction.Invalid,e.Message,PlanAction.Skip,sync,issues.ToArray());}
    }
    public static void Apply(CharacterBinding b) {
        using var scope=b.workspace.UseTarget(b.targetId);var plan=Plan(b);if(!plan.CanApply)throw new InvalidOperationException(plan.Details);if(plan.action==WriteAction.Keep){AuthoringEditSession.Applied(b.workspace);return;}
        Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int undo=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("写入攻击形状数据组");
        try {
            var peers=Peers(b);var group=peers.Select(Output).FirstOrDefault(x=>x);string token=peers.Select(x=>x.outputNodeToken).FirstOrDefault(x=>!string.IsNullOrEmpty(x))??Guid.NewGuid().ToString("N");
            if(!group){var go=new GameObject("CF_Attack_"+token);SavedCreationScope.RegisterCreated(go,"创建攻击数据节点");SavedCreationScope.SetTransformParent(go.transform,b.Root,"攻击组归属");go.transform.localPosition=Vector3.zero;go.transform.localRotation=Quaternion.identity;go.transform.localScale=Vector3.one;group=SavedCreationScope.AddComponent<CFHitBoxGroup>(go);}
            SavedCreationScope.RecordObject(group,"攻击形状数组");group.authoringKey=Key(b);
            group.shapes=peers.Select(p=>{var s=Desired(p);return new CFHitBox{shapeId=p.draft.proxyId,attackGroupId=s.attackGroupId,attachment=CharacterBinding.Resolve<Transform>(s.attachment),kind=(CFHitBoxKind)s.kind,localPosition=s.center,localRotation=s.rotation,size=s.size,radius=s.radius,height=s.height};}).ToArray();
            PrefabUtility.RecordPrefabInstancePropertyModifications(group);
            foreach(var peer in peers){CapsuleWriter.BeforeCommit?.Invoke(peer,null);SavedCreationScope.RecordObject(peer,"攻击数据账本");peer.outputId=CharacterBinding.Id(group);peer.outputNodeToken=token;peer.appliedAdapter=AdapterId;peer.lastApplied=JsonUtility.ToJson(Read(peer));EditorUtility.SetDirty(peer);}
            EditorUtility.SetDirty(group);EditorSceneManager.MarkSceneDirty(b.Root.gameObject.scene);Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(undo);AuthoringEditSession.Applied(b.workspace);
        }catch{Undo.FlushUndoRecordObjects();Undo.RevertAllDownToGroup(undo);throw;}finally{Undo.IncrementCurrentGroup();}
    }
    public static void Resolve(CharacterBinding b,string key,ConflictChoice choice) {
        if(!Differences(b).Any(x=>x.property==key&&x.conflict))throw new InvalidOperationException("该攻击字段已无冲突。");
        if(choice==ConflictChoice.ReadBack&&key=="attachment")throw new InvalidOperationException("挂点请通过精确区域绑定恢复；此处允许保留或覆盖。");
        var f=Field(key);var baseline=Decode(b.lastApplied);var current=Read(b);var intent=Intent(b);var next=Intent(b);f.SetValue(next,f.GetValue(current));if(choice==ConflictChoice.ReadBack)ValidateState(b,next);
        SavedCreationScope.RecordObjects(new UnityEngine.Object[]{b,b.draft},"解决攻击字段冲突");f.SetValue(baseline,f.GetValue(current));b.lastApplied=JsonUtility.ToJson(baseline);var kept=b.keptFields.ToList();kept.Remove(key);
        if(choice==ConflictChoice.KeepExternal){var prior=string.IsNullOrEmpty(b.keptIntent)?Intent(b):Decode(b.keptIntent);f.SetValue(prior,f.GetValue(intent));b.keptIntent=JsonUtility.ToJson(prior);kept.Add(key);}
        if(choice==ConflictChoice.ReadBack){b.draft.shape=Shape(next);b.draft.attackGroupId=next.attackGroupId;EditorUtility.SetDirty(b.draft);}b.keptFields=kept.ToArray();EditorUtility.SetDirty(b);
    }
    internal static void Inherit(CharacterBinding source,CharacterBinding target,CFHitBoxGroup group) {
        string Remap(string json){if(string.IsNullOrEmpty(json))return json;var s=Decode(json);s.attachment=AuthoringTargets.MapPrefabReference(target,s.attachment);return JsonUtility.ToJson(s);}
        SavedCreationScope.RecordObject(target,"继承已验证攻击数据账本");target.outputId=CharacterBinding.Id(group);target.outputNodeToken="";target.inheritedBindingId=source.bindingId;target.appliedAdapter=AdapterId;target.lastApplied=Remap(source.lastApplied);target.keptIntent=Remap(source.keptIntent);target.keptFields=(string[])source.keptFields.Clone();EditorUtility.SetDirty(target);
    }
    public static void ChangeKind(CharacterBinding b,ShapeKind kind) {SavedCreationScope.RecordObject(b.draft,"攻击形状类型");var s=b.draft.shape;s.kind=kind;if(s.size.x<=0||s.size.y<=0||s.size.z<=0)s.size=Vector3.one;if(s.radius<=0)s.radius=.25f;s.height=Mathf.Max(s.height,2*s.radius);s.rotation=s.rotation==default?Quaternion.identity:s.rotation;b.draft.shape=s;b.draft.needsRefit=false;EditorUtility.SetDirty(b.draft);}
}
}
