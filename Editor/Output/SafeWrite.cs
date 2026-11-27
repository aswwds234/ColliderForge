using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
namespace ColliderForge {
public enum ConflictChoice { KeepExternal, Overwrite, ReadBack }
public sealed class PropertyDifference {
    public string property, baseline, current, desired;
    public bool conflict, write, intentChanged, externalChanged;
    public override string ToString() => $"{property}: 基线 {baseline} / 当前 {current} / 期望 {desired} · {(conflict?(intentChanged?"双方修改冲突":"外部修改待确认"):write?"更新":"保留")}";
}
public static partial class CapsuleWriter {
    // Adapter hook: called inside the Undo transaction. Adapters must use Undo APIs.
    public static Action<CharacterBinding,Collider> BeforeCommit;
    static readonly string[] owned = {"position","rotation","scale","center","radius","height","direction","kind","size","parent"};
    static FieldInfo Field(string name) => typeof(State).GetField(name);
    static bool Equal(object a, object b) {
        if(a is Quaternion qa && b is Quaternion qb)return Quaternion.Angle(qa,qb)<.001f;
        if(a is Vector3 va && b is Vector3 vb)return (va-vb).sqrMagnitude<1e-12f;
        if(a is float fa && b is float fb)return Mathf.Abs(fa-fb)<1e-6f;
        return Equals(a,b);
    }
    static State Baseline(CharacterBinding b) => JsonUtility.FromJson<State>(b.lastApplied);
    static State Intent(CharacterBinding b) {
        var s=b.draft.shape;
        var result = new State { position=s.center,rotation=s.rotation,scale=Vector3.one,center=Vector3.zero,
            radius=s.radius,height=s.height,size=s.size,kind=s.kind,direction=s.kind==ShapeKind.Capsule?1:0,parent=CharacterBinding.Id(b.Bone)};
        var p=HurtOutput.Profile(b);result.layer=ColliderForgeProjectSettings.instance.Resolve(p.purpose==OutputPurpose.HurtBox?PhysicsLayerKey.EntityPrecise:p.layerKey);result.trigger=p.purpose==OutputPurpose.HurtBox?false:p.trigger;result.enabled=p.enabled;result.material=p.material?CharacterBinding.Id(p.material):"";SetMetadata(result,HurtOutput.TargetMetadata(b));return result;
    }
    static readonly string[] metaFields={"partTag","groupTags","ownerId","aimAnchorId","customData","isBullseye","isSniperTarget","isPriorityTarget","isIgnoredByFriendlyProjectiles","damageModifier"};
    static IEnumerable<string> Owned(CharacterBinding b)=>owned.Concat(HurtOutput.Profile(b).configureNative?new[]{"layer","trigger","enabled","material"}:HurtOutput.Profile(b).purpose==OutputPurpose.HurtBox?new[]{"layer","trigger"}:Array.Empty<string>()).Concat((HurtOutput.Profile(b).purpose==OutputPurpose.HurtBox||!string.IsNullOrEmpty(b.appliedAdapter))?metaFields.Where(n=>HurtOutput.OwnsMetadata(b,n)):Array.Empty<string>());
    static void SetMetadata(State s,HurtMetadata m){foreach(var n in metaFields)Field(n).SetValue(s,typeof(HurtMetadata).GetField(n).GetValue(m));}
    static HurtMetadata GetMetadata(State s){var m=new HurtMetadata();foreach(var n in metaFields)typeof(HurtMetadata).GetField(n).SetValue(m,Field(n).GetValue(s));return m;}
    static string Snapshot(CharacterBinding b,Collider c){var s=JsonUtility.FromJson<State>(StateOf(c));var m=(HurtOutput.ExistingAdapter(b)??HurtOutput.Adapter(b))?.ReadBack(b,c);if(m==null)m=string.IsNullOrEmpty(b.lastApplied)?HurtOutput.Metadata(b):GetMetadata(Baseline(b));SetMetadata(s,m);return JsonUtility.ToJson(s);}
    internal static void CaptureMigratedBaseline(CharacterBinding b){b.lastApplied=Snapshot(b,b.OutputCollider);b.keptFields=Array.Empty<string>();b.keptIntent="";HurtOutput.RefreshManifest(b);EditorUtility.SetDirty(b);}
    static bool MetadataPending(CharacterBinding b)=>HurtOutput.AdapterId(b)!=b.appliedAdapter;
    public static HurtMetadata EffectiveMetadata(CharacterBinding b)=>GetMetadata(Desired(b));
    internal static void InheritPrefabLedger(CharacterBinding source,CharacterBinding target,Collider output)
    {
        if(RagdollOutput.HasLedger(source)){RagdollOutput.Inherit(source,target,output);return;}
        string Remap(string json){if(string.IsNullOrEmpty(json))return json;var state=JsonUtility.FromJson<State>(json);state.parent=AuthoringTargets.MapPrefabReference(target,state.parent);state.ownerId=AuthoringTargets.MapPrefabReference(target,state.ownerId);state.aimAnchorId=AuthoringTargets.MapPrefabReference(target,state.aimAnchorId);return JsonUtility.ToJson(state);}
        SavedCreationScope.RecordObject(target,"绑定已验证Prefab继承输出");target.outputId=CharacterBinding.Id(output);target.outputNodeToken="";target.inheritedBindingId=source.bindingId;target.appliedAdapter=source.appliedAdapter;target.lastApplied=Remap(source.lastApplied);target.keptIntent=Remap(source.keptIntent);target.keptFields=(string[])source.keptFields.Clone();HurtOutput.RefreshManifest(target);EditorUtility.SetDirty(target);
    }
    static State Desired(CharacterBinding b) {
        var result=b.OutputCollider?JsonUtility.FromJson<State>(Snapshot(b,b.OutputCollider)):new State();
        var intent=Intent(b); var prior=string.IsNullOrEmpty(b.keptIntent)?null:JsonUtility.FromJson<State>(b.keptIntent);
        var baseline=string.IsNullOrEmpty(b.lastApplied)?null:Baseline(b);
        foreach(var name in Owned(b)) {
            var f=Field(name);
            bool fixedPhysics=HurtOutput.Profile(b).purpose==OutputPurpose.HurtBox&&(name=="layer"||name=="trigger");
            f.SetValue(result,!fixedPhysics && prior!=null && baseline!=null && b.keptFields.Contains(name) && Equal(f.GetValue(prior),f.GetValue(intent))?f.GetValue(baseline):f.GetValue(intent));
        }
        return result;
    }
    public static List<PropertyDifference> Differences(CharacterBinding b) {
        if(AttackOutput.Is(b))return AttackOutput.Differences(b); if(RagdollOutput.Is(b))return RagdollOutput.Differences(b);
        if(MovementHull.Is(b))return MovementHull.Differences(b);
        var list=new List<PropertyDifference>(); if(!b || !b.OutputCollider || string.IsNullOrEmpty(b.lastApplied))return list;
        var baseline=Baseline(b);var current=JsonUtility.FromJson<State>(Snapshot(b,b.OutputCollider));var desired=Desired(b);
        foreach(var name in Owned(b)) {
            if((name=="radius" && desired.kind==ShapeKind.Box)||(name=="height" && desired.kind!=ShapeKind.Capsule)||(name=="size" && desired.kind!=ShapeKind.Box))continue;
            var f=Field(name);var old=f.GetValue(baseline);var now=f.GetValue(current);var next=f.GetValue(desired);
            bool external=!Equal(old,now), write=!Equal(now,next);
            if(external || write)list.Add(new PropertyDifference{property=name,baseline=old?.ToString(),current=now?.ToString(),desired=next?.ToString(),conflict=external&&write,write=write,intentChanged=!Equal(old,next),externalChanged=external});
        }
        return list;
    }
    public static void Resolve(CharacterBinding b,string property,ConflictChoice choice) {
        if(AttackOutput.Is(b)){AttackOutput.Resolve(b,property,choice);return;} if(RagdollOutput.Is(b)){RagdollOutput.Resolve(b,property,choice);return;}
        if(MovementHull.Is(b)){MovementHull.Resolve(b,property,choice);return;}
        if(HurtOutput.Profile(b).purpose==OutputPurpose.HurtBox&&(property=="layer"||property=="trigger")&&choice!=ConflictChoice.Overwrite)throw new InvalidOperationException("HurtBox Layer 与非 Trigger 由项目规则固定；仅允许覆盖为项目设置。");
        if(!Differences(b).Any(d=>d.property==property&&d.conflict))throw new InvalidOperationException("该字段已无冲突，请刷新。");
        var f=Field(property);var baseline=Baseline(b);var current=JsonUtility.FromJson<State>(Snapshot(b,b.OutputCollider));var intent=Intent(b);
        if(choice==ConflictChoice.ReadBack && !new[]{"position","rotation","radius","height","size"}.Contains(property)&&!((HurtOutput.Adapter(b) as IOutputAdapter)?.ReadableProperties.Contains(property)??false))throw new InvalidOperationException("该字段无法回读到草稿；请选择保留或覆盖。");
        if(choice==ConflictChoice.ReadBack) {
            var check=b.draft.shape;
            switch(property){case "position":check.center=current.position;break;case "rotation":check.rotation=current.rotation;break;case "radius":check.radius=current.radius;break;case "height":check.height=current.height;break;case "size":check.size=current.size;break;}
            if(!check.IsValid)throw new InvalidOperationException("回读后形状不合法；请先修正尺寸或保留外部字段。");
        }
        Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();
        SavedCreationScope.RecordObjects(new UnityEngine.Object[]{b,b.draft}.Concat(b.workspace?new UnityEngine.Object[]{b.workspace}:Array.Empty<UnityEngine.Object>()).ToArray(),"解决字段冲突");
        f.SetValue(baseline,f.GetValue(current)); // Only this field is accepted; unrelated conflicts remain pending.
        b.lastApplied=JsonUtility.ToJson(baseline);
        var kept=b.keptFields.ToList();kept.Remove(property);
        if(choice==ConflictChoice.KeepExternal) {
            var saved=string.IsNullOrEmpty(b.keptIntent)?Intent(b):JsonUtility.FromJson<State>(b.keptIntent);
            f.SetValue(saved,f.GetValue(intent));b.keptIntent=JsonUtility.ToJson(saved);kept.Add(property);
        }
        if(choice==ConflictChoice.ReadBack) {
            var s=b.draft.shape;
            switch(property){case "position":s.center=current.position;break;case "rotation":s.rotation=current.rotation;break;case "radius":s.radius=current.radius;break;case "height":s.height=current.height;break;case "size":s.size=current.size;break;}
            b.draft.shape=s;EditorUtility.SetDirty(b.draft);
            if(metaFields.Contains(property)) {
                var value=f.GetValue(current);
                if(property=="aimAnchorId"&&b.workspace)value=b.workspace.ReferenceId(CharacterBinding.Resolve<Transform>((string)value));
                typeof(HurtMetadata).GetField(property).SetValue(HurtOutput.Metadata(b),value);
                if(b.workspace)EditorUtility.SetDirty(b.workspace);
            }
        }
        b.keptFields=kept.ToArray();EditorUtility.SetDirty(b);Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);Undo.IncrementCurrentGroup();
    }
    static void WriteState(Collider c,State s) {
        if(c.transform.parent!=CharacterBinding.Resolve<Transform>(s.parent))SavedCreationScope.SetTransformParent(c.transform,CharacterBinding.Resolve<Transform>(s.parent),"恢复输出父节点");
        c.transform.localPosition=s.position;c.transform.localRotation=s.rotation;c.transform.localScale=s.scale;
        if(c is CapsuleCollider capsule){capsule.center=s.center;capsule.direction=s.direction;capsule.radius=s.radius;capsule.height=s.height;}
        if(c is BoxCollider box){box.center=s.center;box.size=s.size;}
        if(c is SphereCollider sphere){sphere.center=s.center;sphere.radius=s.radius;}
    }
}
}
