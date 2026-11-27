using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ColliderForge {
// Only the three Motor properties are owned. The existing Motor, capsule and root
// are never registered as generated objects, replaced, detached or deleted.
[Serializable] public sealed class MovementHullValues {
    public string motorId;
    public float CapsuleRadius, CapsuleHeight, CapsuleYOffset;
    public float Get(string key)=>(float)GetType().GetField(key).GetValue(this);
    public void Set(string key,float value)=>GetType().GetField(key).SetValue(this,value);
    public CapsuleShape Shape => new CapsuleShape{kind=ShapeKind.Capsule,rotation=Quaternion.identity,center=new Vector3(0,CapsuleYOffset,0),radius=CapsuleRadius,height=CapsuleHeight};
    public static MovementHullValues From(CapsuleShape s)=>new MovementHullValues{CapsuleRadius=s.radius,CapsuleHeight=s.height,CapsuleYOffset=s.center.y};
}
public sealed class KccOutputAdapter : IOutputAdapter {
    public const string AdapterId="kcc-three-dimensions-v1";
    public const string MotorTypeName="KinematicCharacterController.KinematicCharacterMotor";
    public static readonly string[] Fields={"CapsuleRadius","CapsuleHeight","CapsuleYOffset"};
    public string Id=>AdapterId;
    public string Version=>"serialized-three-floats+public-ValidateData/1";
    public Type[] OwnedComponents=>Array.Empty<Type>();
    public string[] OwnedProperties=>(string[])Fields.Clone();
    public string[] ReadableProperties=>(string[])Fields.Clone();
    public static Component Motor(Transform root)=>root?root.GetComponents<Component>().SingleOrDefault(c=>c&&c.GetType().FullName==MotorTypeName):null;
    public static string ContractError(Component motor) {
        if(!motor||motor.GetType().FullName!=MotorTypeName)return "KCC 版本不匹配：完整类型名不符合约定。";
        return SerializedContractError(motor);
    }
    // This structural check is separate so incompatible serialized contracts can
    // be tested without shipping a second KCC type into the user's assemblies.
    public static string SerializedContractError(Component motor) {
        if(!motor)return "KCC 版本不匹配：组件丢失。";
        using var so=new SerializedObject(motor);
        foreach(var key in Fields){var p=so.FindProperty(key);if(p==null||p.propertyType!=SerializedPropertyType.Float)return "KCC 版本不匹配：缺少 float 序列化属性 "+key;}
        var method=motor.GetType().GetMethod("ValidateData",BindingFlags.Public|BindingFlags.Instance,null,Type.EmptyTypes,null);
        if(method==null||method.ReturnType!=typeof(void))return "KCC 版本不匹配：缺少公开 ValidateData()。";
        if(!motor.GetComponent<CapsuleCollider>())return "KCC 版本不匹配：缺少已有 CapsuleCollider。";
        return null;
    }
    public string Validate(CharacterBinding b) {
        try{MovementHull.ValidateWriteInvariants(b);var motor=Motor(b.Root);return motor?ContractError(motor):null;}catch(Exception e){return e.Message;}
    }
    public string BuildPlan(CharacterBinding b)=>Motor(b.Root)?"KCC：写三个尺寸属性并调用 ValidateData；不改根 Layer 或 CollidableLayers。":"未找到 KCC：只保存主胶囊数据，不新增组件。";
    public object ReadBack(CharacterBinding b,Collider ignored) {
        var motor=Motor(b.Root);if(!motor)return null;var error=ContractError(motor);if(error!=null)throw new InvalidOperationException(error);
        using var so=new SerializedObject(motor);var values=new MovementHullValues{motorId=CharacterBinding.Id(motor)};foreach(var key in Fields)values.Set(key,so.FindProperty(key).floatValue);return values;
    }
    public bool Owns(CharacterBinding b,Component component)=>false;
    public void Apply(CharacterBinding b,Collider ignored) {
        var validation=Validate(b);if(validation!=null)throw new InvalidOperationException(validation);
        if(MovementHull.Differences(b).Any(d=>d.conflict))throw new InvalidOperationException("主胶囊字段有外部冲突，请先保留、覆盖或回读。");
        var motor=Motor(b.Root);if(!motor)return;
        var error=ContractError(motor);if(error!=null)throw new InvalidOperationException(error);
        var objects=new UnityEngine.Object[]{motor,motor.GetComponent<CapsuleCollider>(),b.Root};
        SavedCreationScope.RegisterCompleteObjectUndo(objects,"KCC 三对象写入");
        var desired=MovementHull.Desired(b);
        using(var so=new SerializedObject(motor)){foreach(var key in Fields)so.FindProperty(key).floatValue=desired.Get(key);so.ApplyModifiedPropertiesWithoutUndo();}
        motor.GetType().GetMethod("ValidateData",BindingFlags.Public|BindingFlags.Instance).Invoke(motor,null);
        foreach(var obj in objects){EditorUtility.SetDirty(obj);PrefabUtility.RecordPrefabInstancePropertyModifications(obj);}
    }
}
public static class MovementHull {
    public static bool Is(CharacterBinding b) {
        if(!b||!b.draft)return false;
        if(!b.workspace)return b.profile!=null&&b.profile.purpose==OutputPurpose.MovementHull;
        var sets=b.workspace.sets.Where(s=>s!=null&&s.setId==b.draft.setId).ToArray();
        return sets.Length==1&&sets[0].profile!=null&&sets[0].profile.purpose==OutputPurpose.MovementHull;
    }
    public static bool HasLedger(CharacterBinding b)=>b&&b.appliedAdapter==KccOutputAdapter.AdapterId&&!string.IsNullOrEmpty(b.lastApplied);
    static KccOutputAdapter Adapter=>(KccOutputAdapter)OutputAdapters.Get(KccOutputAdapter.AdapterId);
    public static Transform InvalidScale(Transform root){for(var t=root;t;t=t.parent)if(t.localScale.x!=1f||t.localScale.y!=1f||t.localScale.z!=1f)return t;return null;}
    public static CapsuleShape Constrain(float radius,float height,float offset,out bool raised) {
        if(float.IsNaN(radius)||float.IsNaN(height)||float.IsNaN(offset)||float.IsInfinity(radius)||float.IsInfinity(height)||float.IsInfinity(offset))throw new InvalidOperationException("主胶囊参数必须是有限数。");
        radius=Mathf.Max(.001f,radius);raised=height<2*radius+.01f;height=Mathf.Max(height,2*radius+.01f);
        return new MovementHullValues{CapsuleRadius=radius,CapsuleHeight=height,CapsuleYOffset=offset}.Shape;
    }
    public static CapsuleShape Fit(Vector3[] body,Vector3[] torso) {
        if(body.Length==0||torso.Length==0)throw new InvalidOperationException("身体网格和躯干选区不能为空。");
        float min=body.Min(p=>p.y),max=body.Max(p=>p.y);var radii=torso.Select(p=>new Vector2(p.x,p.z).magnitude).OrderBy(v=>v).ToArray();
        return Constrain(radii[Mathf.Clamp(Mathf.CeilToInt(.9f*radii.Length)-1,0,radii.Length-1)],max-min,(max+min)*.5f,out _);
    }
    // Explicit animation envelope: full enclosure is separate from the default F12 torso quantile.
    // X/Z and orientation stay fixed at the character root; only the three Motor dimensions vary.
    public static CapsuleShape FitEnvelope(Vector3[] rootPoints) {
        if(rootPoints.Length==0)throw new InvalidOperationException("主胶囊包络点为空。");
        float center=(rootPoints.Min(p=>p.y)+rootPoints.Max(p=>p.y))*.5f;
        float radius=Mathf.Max(.001f,rootPoints.Max(p=>new Vector2(p.x,p.z).magnitude))+1e-6f;
        float halfSegment=rootPoints.Max(p=>Mathf.Abs(p.y-center)-Mathf.Sqrt(Mathf.Max(0,radius*radius-p.x*p.x-p.z*p.z)));
        return Constrain(radius,2*(radius+Mathf.Max(0,halfSegment))+2e-6f,center,out _);
    }
    static (Vector3[] body,Vector3[] torso) Points(CharacterBinding b) {
        var w=b.workspace;if(!w)throw new InvalidOperationException("MovementHull 请使用工作集：添加身体网格并选择躯干区域。");
        var r=w.regions.Single(x=>x.regionId==b.draft.regionId);
        var body=w.sources.Where(s=>!s.referenceOnly).SelectMany(s=>WorkspaceOperations.Snapshot(s,b.Root)).ToArray();
        var map=b.Root.worldToLocalMatrix*r.Bone.localToWorldMatrix;
        return (body,WorkspaceOperations.Points(w,r).Select(map.MultiplyPoint3x4).ToArray());
    }
    static string Signature(CharacterWorkspace w)=>string.Join("|",w.sources.Where(s=>!s.referenceOnly).Select(s=>s.sourceId+":"+CapsuleGeometry.ContentSignature(s.Mesh)));
    public static Vector3[] ReferencePoints(CharacterBinding b) {using var context=b.workspace.UseTarget(b.targetId);var p=Points(b);return p.body.Concat(p.torso).ToArray();}
    public static string ReferenceSignature(CharacterBinding b) {using var context=b.workspace.UseTarget(b.targetId);return Signature(b.workspace);}
    internal static void RecordReferenceBaseline(CharacterBinding b,Vector3[] baseline) {
        var r=b.workspace.regions.Single(x=>x.regionId==b.draft.regionId);
        foreach(var peer in b.workspace.AllBindings.Where(x=>x.draft==b.draft)){SavedCreationScope.RecordObject(peer,"主胶囊拟合基线");peer.posePoints=baseline;peer.regionRevision=r.revision;EditorUtility.SetDirty(peer);}
    }
    public static void Refit(CharacterBinding b,bool preserve=false) {
        using var context=b.workspace.UseTarget(b.targetId);var points=Points(b);var fitted=Fit(points.body,points.torso);
        var shape=ShapeEditing.Refitted(b.draft.fitted,b.draft.shape,fitted,preserve);shape=Constrain(shape.radius,shape.height,shape.center.y,out _);
        SavedCreationScope.RecordObject(b.draft,"拟合根空间主胶囊");b.draft.fitted=fitted;b.draft.shape=shape;b.draft.contentSignature=Signature(b.workspace);b.draft.needsRefit=false;b.draft.selectionPending=false;b.draft.sampledAt=DateTime.Now.ToString("s");EditorUtility.SetDirty(b.draft);
        RecordReferenceBaseline(b,points.body.Concat(points.torso).ToArray());
    }
    public static void Edit(CharacterBinding b,float radius,float height,float offset,out bool raised) {
        var shape=Constrain(radius,height,offset,out raised);SavedCreationScope.RecordObject(b.draft,"主胶囊三参数");b.draft.shape=shape;EditorUtility.SetDirty(b.draft);
    }
    static MovementHullValues Intent(CharacterBinding b)=>MovementHullValues.From(b.draft.shape);
    static MovementHullValues Read(CharacterBinding b)=>(MovementHullValues)Adapter.ReadBack(b,null)??Intent(b);
    static MovementHullValues Decode(string json)=>JsonUtility.FromJson<MovementHullValues>(json);
    static bool Equal(float a,float b)=>Mathf.Abs(a-b)<.000001f;
    internal static MovementHullValues Desired(CharacterBinding b) {
        var desired=Intent(b);if(HasLedger(b)&&!string.IsNullOrEmpty(b.keptIntent)){var prior=Decode(b.keptIntent);var baseline=Decode(b.lastApplied);foreach(var key in b.keptFields)if(KccOutputAdapter.Fields.Contains(key)&&Equal(prior.Get(key),desired.Get(key)))desired.Set(key,baseline.Get(key));}return desired;
    }
    public static List<PropertyDifference> Differences(CharacterBinding b) {
        var result=new List<PropertyDifference>();if(!HasLedger(b))return result;var baseline=Decode(b.lastApplied);var current=KccOutputAdapter.Motor(b.Root)?Read(b):baseline;var desired=Desired(b);
        foreach(var key in KccOutputAdapter.Fields){float old=baseline.Get(key),now=current.Get(key),next=desired.Get(key);bool external=!Equal(old,now),write=!Equal(now,next);if(external||write)result.Add(new PropertyDifference{property=key,baseline=old.ToString(),current=now.ToString(),desired=next.ToString(),externalChanged=external,intentChanged=!Equal(old,next),write=write,conflict=external&&write});}return result;
    }
    public static void Resolve(CharacterBinding b,string key,ConflictChoice choice) {
        if(!Differences(b).Any(d=>d.property==key&&d.conflict))throw new InvalidOperationException("该主胶囊字段已无冲突。");
        var current=Read(b);var baseline=Decode(b.lastApplied);var intent=Intent(b);
        var shape=Intent(b);if(choice==ConflictChoice.ReadBack){shape.Set(key,current.Get(key));ValidateShape(shape.Shape);}
        Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();SavedCreationScope.RegisterCompleteObjectUndo(new UnityEngine.Object[]{b,b.draft},"解决主胶囊字段冲突");
        baseline.Set(key,current.Get(key));b.lastApplied=JsonUtility.ToJson(baseline);var kept=b.keptFields.ToList();kept.Remove(key);
        if(choice==ConflictChoice.KeepExternal){var prior=string.IsNullOrEmpty(b.keptIntent)?Intent(b):Decode(b.keptIntent);prior.Set(key,intent.Get(key));b.keptIntent=JsonUtility.ToJson(prior);kept.Add(key);}
        if(choice==ConflictChoice.ReadBack){b.draft.shape=shape.Shape;EditorUtility.SetDirty(b.draft);}b.keptFields=kept.ToArray();EditorUtility.SetDirty(b);Undo.CollapseUndoOperations(group);Undo.IncrementCurrentGroup();
    }
    static void ValidateShape(CapsuleShape s){if(!s.IsValid||s.kind!=ShapeKind.Capsule||s.center.x!=0||s.center.z!=0||Quaternion.Angle(s.rotation,Quaternion.identity)>.0001f||s.height+1e-6f<2*s.radius+.01f)throw new InvalidOperationException("主胶囊仅允许半径、高度、Y 偏移；高度至少 2r + 0.01。请重新拟合或调整三参数。");}
    public static void ValidateWriteInvariants(CharacterBinding b) {
        if(!Is(b)||!b.Root)throw new InvalidOperationException("需要有效 MovementHull 草稿与目标。");
        using var context=b.workspace?b.workspace.UseTarget(b.targetId):null;
        AuthoringTargets.ValidateWrite(b);if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("请退出运行模式。");
        if(!b.Root.gameObject.scene.IsValid()||string.IsNullOrEmpty(b.Root.gameObject.scene.path))throw new InvalidOperationException("请先保存目标场景或打开真实 Prefab Stage。");
        var bad=InvalidScale(b.Root);if(bad)throw new InvalidOperationException("KCC 缩放必须逐级为 (1,1,1)："+AnimationUtility.CalculateTransformPath(bad,null));
        ValidateShape(b.draft.shape);ValidateShape(Desired(b).Shape);
        if(!string.IsNullOrEmpty(b.outputId)||(!string.IsNullOrEmpty(b.appliedAdapter)&&b.appliedAdapter!=KccOutputAdapter.AdapterId))throw new InvalidOperationException("旧用途输出仍有归属，请新增专用集合。");
        if(HasLedger(b)){var prior=Decode(b.lastApplied);var motor=KccOutputAdapter.Motor(b.Root);if(!string.IsNullOrEmpty(prior.motorId)&&(!motor||prior.motorId!=CharacterBinding.Id(motor)))throw new InvalidOperationException("原 KCC 组件丢失或身份改变；请显式解除三参数管理后重新确认。");}
        var points=Points(b);var baseline=b.posePoints;var current=points.body.Concat(points.torso).ToArray();var r=b.workspace.regions.Single(x=>x.regionId==b.draft.regionId);
        if(b.Root!=b.workspace.Root||b.Bone!=r.Bone||!b.workspace.AllBindings.Contains(b))throw new InvalidOperationException("主胶囊工作集目标或区域绑定不一致。");
        if(b.draft.needsRefit||b.draft.selectionPending||b.regionRevision!=r.revision||b.draft.contentSignature!=Signature(b.workspace)||baseline.Length!=current.Length||!baseline.Zip(current,(a,c)=>(a-c).sqrMagnitude<=1e-10f).All(v=>v))throw new InvalidOperationException("身体或躯干参考姿态已改变，请重新拟合主胶囊。");
        if(b.workspace.ActiveBindings.Any(x=>x!=b&&Is(x)))throw new InvalidOperationException("同一角色只允许一个 MovementHull 主胶囊，请移除重复代理。");
    }
    public static WritePlan Plan(CharacterBinding b) {
        var sync=SyncStatus.Missing;var issues=new List<PlanIssue>();
        try{
            if(!b||!b.draft||!b.Root)throw new InvalidOperationException("主胶囊目标或草稿丢失。");
            using var context=b.workspace?b.workspace.UseTarget(b.targetId):null;
            var diffs=Differences(b);bool conflict=diffs.Any(d=>d.conflict),changed=diffs.Any(d=>d.write);
            var prior=HasLedger(b)?Decode(b.lastApplied):null;var motor=KccOutputAdapter.Motor(b.Root);bool missing=prior!=null&&!string.IsNullOrEmpty(prior.motorId)&&(!motor||prior.motorId!=CharacterBinding.Id(motor));
            sync=missing?SyncStatus.Missing:diffs.Any(d=>d.conflict&&d.intentChanged)?SyncStatus.Conflict:!HasLedger(b)?SyncStatus.Draft:diffs.Any(d=>d.externalChanged)?SyncStatus.ExternallyModified:changed||b.draft.needsRefit?SyncStatus.Modified:SyncStatus.Synced;
            issues.AddRange(PlanDiagnostics.Collect(new[]{b}));var error=Adapter.Validate(b);if(error!=null)issues.Add(new PlanIssue(PlanDiagnostics.Classify(error),error));
            var action=issues.Any(i=>i.error)?WriteAction.Invalid:conflict?WriteAction.Conflict:!HasLedger(b)||changed?WriteAction.Update:WriteAction.Keep;
            return new WritePlan(action,(error!=null?error+"\n":"")+Adapter.BuildPlan(b)+(conflict?"\n"+string.Join("\n",diffs):""),action==WriteAction.Invalid||conflict?PlanAction.Skip:action==WriteAction.Keep?PlanAction.Keep:PlanAction.Update,sync,issues.ToArray());
        }catch(Exception e){issues.Add(new PlanIssue(PlanDiagnostics.Classify(e.Message),e.Message));return new WritePlan(WriteAction.Invalid,e.Message,PlanAction.Skip,sync,issues.ToArray());}
    }
    public static void Apply(CharacterBinding b) {
        using var context=b.workspace?b.workspace.UseTarget(b.targetId):null;var plan=Plan(b);if(!plan.CanApply)throw new InvalidOperationException(plan.Details);
        if(plan.action==WriteAction.Keep){AuthoringEditSession.Applied(b.workspace);return;}
        Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("应用主胶囊");
        try {OutputAdapters.Apply(KccOutputAdapter.AdapterId,b,null);CapsuleWriter.BeforeCommit?.Invoke(b,KccOutputAdapter.Motor(b.Root)?.GetComponent<CapsuleCollider>());SavedCreationScope.RegisterCompleteObjectUndo(b,"主胶囊尺寸账本");b.lastApplied=JsonUtility.ToJson(Read(b));b.appliedAdapter=KccOutputAdapter.AdapterId;EditorUtility.SetDirty(b);Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);AuthoringEditSession.Applied(b.workspace);}
        catch{Undo.FlushUndoRecordObjects();Undo.RevertAllDownToGroup(group);throw;}finally{Undo.IncrementCurrentGroup();}
    }
}
}
