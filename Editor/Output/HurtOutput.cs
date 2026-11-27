using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine.Serialization;
using UnityEngine;
using ColliderForge.Runtime;
namespace ColliderForge {
public enum OutputPurpose { [UnityEngine.InspectorName("通用碰撞")] Generic, [UnityEngine.InspectorName("受击区域")] HurtBox, [UnityEngine.InspectorName("布娃娃")] Ragdoll, [UnityEngine.InspectorName("移动胶囊")] MovementHull, [UnityEngine.InspectorName("攻击形状")] AttackHitBox }
public enum HurtStrategy { ProjectSettings, Query, TriggerEvents }
[Serializable] public sealed class HurtMetadata {
    public string partTag="", groupTags="", ownerId="", aimAnchorId="", customData="";
    [FormerlySerializedAs("mainTarget")] public bool isBullseye;
    public bool isSniperTarget, isPriorityTarget, isIgnoredByFriendlyProjectiles;
    public HurtRegion.DamageModifier damageModifier;
}
[Serializable] public sealed class OutputProfile {
    public string profileId=Guid.NewGuid().ToString("N");
    public OutputPurpose purpose;
    public string adapterId="";
    public string mainRegionId="";
    public HurtStrategy strategy;
    // v0.8 fields retained solely for serialized compatibility and explicit migration review.
    public string queryLayer="";
    public PhysicsLayerKey layerKey=PhysicsLayerKey.World;
    public bool layerKeyConfirmed;
    public QueryTriggerInteraction queryTriggers=QueryTriggerInteraction.Collide;
    public bool configureNative;
    public string layerName="";
    public bool trigger, enabled=true;
    public PhysicsMaterial material;
}
public interface IHurtOutputAdapter {
    string Id {get;}
    string Version {get;}
    Type ComponentType {get;}
    string[] OwnedProperties {get;}
    string Validate(CharacterBinding binding);
    string BuildPlan(CharacterBinding binding);
    void Apply(CharacterBinding binding, Collider target);
    HurtMetadata ReadBack(CharacterBinding binding, Collider target);
    bool Owns(CharacterBinding binding, Component component);
}
public static partial class HurtOutput {
    static readonly Dictionary<string,IHurtOutputAdapter> adapters=new Dictionary<string,IHurtOutputAdapter>{{"generic-region-v1",new GenericRegionAdapter()}};
    public static void Register(IHurtOutputAdapter adapter)=>adapters[adapter.Id]=adapter;
    public static OutputProfile Profile(CharacterBinding b)=>b.workspace?b.workspace.sets.Single(s=>s.setId==b.draft.setId).profile:b.profile;
    public static HurtMetadata Metadata(CharacterBinding b)=>b.workspace?b.workspace.regions.Single(r=>r.regionId==b.draft.regionId).hurt:b.hurt;
    public static HurtMetadata TargetMetadata(CharacterBinding b) {
        var m=JsonUtility.FromJson<HurtMetadata>(JsonUtility.ToJson(Metadata(b)));
        if(!b.workspace||b.workspace.targets.Count==0)return m;
        using var scope=b.workspace.UseTarget(b.targetId);
        string Map(string key) {if(string.IsNullOrEmpty(key))return key;var reference=b.workspace.references.Any(r=>r.key==key);var value=reference?b.workspace.ResolveReference<UnityEngine.Object>(key):CharacterBinding.Resolve<UnityEngine.Object>(key);return value?CharacterBinding.Id(value):"missing:"+key;}
        m.ownerId=Map(m.ownerId);m.aimAnchorId=Map(m.aimAnchorId);return m;
    }
    public static IHurtOutputAdapter Adapter(CharacterBinding b) {var id=AdapterId(b);return string.IsNullOrEmpty(id)?null:adapters.TryGetValue(id,out var a)?a:throw new InvalidOperationException("未注册适配器："+id);}
    public static void Validate(CharacterBinding b) {
        var p=Profile(b);var m=TargetMetadata(b);
        if(p.purpose==OutputPurpose.MovementHull||p.purpose==OutputPurpose.AttackHitBox)throw new InvalidOperationException("该用途使用专用数据/控制器写入器，不生成通用 Collider；待对应阶段接入。");
        if(p.purpose==OutputPurpose.Ragdoll)throw new InvalidOperationException("Ragdoll 写入器尚未实现；本阶段仅提供项目层与矩阵校验。");
        if(p.purpose!=OutputPurpose.HurtBox&&!string.IsNullOrEmpty(b.appliedAdapter))throw new InvalidOperationException("现有受击输出不能隐式改用途；请先显式删除受控输出，再切换用途。");
        if(p.purpose==OutputPurpose.Generic && p.configureNative) {
            if(!p.layerKeyConfirmed)throw new InvalidOperationException("Layer 逻辑键尚未确认；请选择项目逻辑键（旧名称仅供迁移核对）。");
            if(ColliderForgeProjectSettings.instance.Resolve(p.layerKey)<0)throw new InvalidOperationException("Layer 逻辑键未配置："+p.layerKey);
        }
        if(b.OutputCollider && !string.IsNullOrEmpty(b.appliedAdapter) && b.appliedAdapter!=AdapterId(b) && !string.IsNullOrEmpty(AdapterId(b)))throw new InvalidOperationException("已生成适配组件不能隐式移除或换归属；请解除绑定并显式处理旧输出。");
        if(p.purpose!=OutputPurpose.HurtBox && !string.IsNullOrEmpty(p.adapterId))throw new InvalidOperationException("HurtBox 适配器需要 HurtBox 用途。");
        if(p.purpose==OutputPurpose.HurtBox) {
            if(!CharacterBinding.Resolve<GameObject>(m.ownerId))throw new InvalidOperationException("HurtBox 必须明确指定 owner。");
            if(!string.IsNullOrEmpty(m.aimAnchorId)&&!CharacterBinding.Resolve<Transform>(m.aimAnchorId))throw new InvalidOperationException("瞄准锚点丢失。");
            if(p.strategy==HurtStrategy.TriggerEvents)throw new InvalidOperationException("旧 Trigger 策略与 v1.1 非 Trigger 受击规则不兼容，请改用项目设置或查询策略。");
        }
        var a=ExistingAdapter(b)??Adapter(b);if(a!=null){
            if(string.IsNullOrEmpty(a.Version)||a.ComponentType==null||!typeof(Component).IsAssignableFrom(a.ComponentType))throw new InvalidOperationException("适配器缺少版本或组件声明。");
            var allowed=new[]{"regionId","partTag","groupTags","owner","aimAnchor","isBullseye","isSniperTarget","isPriorityTarget","isIgnoredByFriendlyProjectiles","damageModifier","customData","target","bindingId","group","indexInGroup","ownedRigidbody","Rigidbody.isKinematic","Rigidbody.useGravity","HurtRegionGroup.regions","HurtRegionGroup.mainRegion"};
            if(a.OwnedProperties==null||a.OwnedProperties.Any(n=>!allowed.Contains(n)))throw new InvalidOperationException("适配器声明了不受支持或与原生写入器重叠的字段。");
            var error=a.Validate(b);if(!string.IsNullOrEmpty(error))throw new InvalidOperationException(error);
            if(string.IsNullOrEmpty(a.BuildPlan(b)))throw new InvalidOperationException("适配器必须返回可审查计划。");
        }
    }
    public static IHurtOutputAdapter ExistingAdapter(CharacterBinding b)=>!string.IsNullOrEmpty(b.appliedAdapter)&&adapters.TryGetValue(b.appliedAdapter,out var a)?a:null;
    public static bool Controlled(CharacterBinding b,Component c){var a=ExistingAdapter(b)??Adapter(b);return a!=null&&c&&((c.GetType()==a.ComponentType&&a.Owns(b,c))||OwnsBody(b,c));}
    public static bool OwnsMetadata(CharacterBinding b,string field){var a=ExistingAdapter(b)??Adapter(b);if(a==null)return true;var mapped=field=="ownerId"?"owner":field=="aimAnchorId"?"aimAnchor":field;return a.OwnedProperties.Contains(mapped);}
    public static string PlanSummary(CharacterBinding b)=>Adapter(b)?.BuildPlan(b)??"编辑器侧元数据清单";
    public static void Apply(CharacterBinding b,Collider c) {
        var p=Profile(b);
        // Geometry writer applies configured native fields through the same three-way property plan.
        Adapter(b)?.Apply(b,c);

    }
    public static CharacterBinding FindManifest(Collider c)=>Resources.FindObjectsOfTypeAll<CharacterBinding>().SingleOrDefault(b=>b.OutputCollider==c);
}
public sealed class GenericRegionAdapter : IHurtOutputAdapter, IOutputAdapter {
    public string Id=>"generic-region-v1";
    public string Version=>"2 / Unity 6000.5";
    public Type[] OwnedComponents=>new[]{typeof(HurtRegion),typeof(Rigidbody),typeof(HurtRegionGroup)};
    public string[] ReadableProperties=>new[]{"partTag","groupTags","isBullseye","isSniperTarget","isPriorityTarget","isIgnoredByFriendlyProjectiles","damageModifier","aimAnchorId","customData"};
    object IOutputAdapter.ReadBack(CharacterBinding b,Collider c)=>ReadBack(b,c);
    bool IOutputAdapter.Owns(CharacterBinding b,Component c)=>Owns(b,c)||HurtOutput.OwnsBody(b,c)||(c is HurtRegionGroup g&&g.authoringId==HurtOutput.Authority(b)&&b.OutputCollider&&b.OutputCollider.GetComponent<HurtRegion>()?.group==g);
    public Type ComponentType=>typeof(HurtRegion);
    public string[] OwnedProperties=>new[]{"regionId","partTag","groupTags","owner","aimAnchor","isBullseye","isSniperTarget","isPriorityTarget","isIgnoredByFriendlyProjectiles","damageModifier","customData","target","bindingId","group","indexInGroup","ownedRigidbody","Rigidbody.isKinematic","Rigidbody.useGravity","HurtRegionGroup.regions","HurtRegionGroup.mainRegion"};
    public bool Owns(CharacterBinding b,Component c)=>c is HurtRegion h && (h.bindingId==b.bindingId||(h.bindingId==b.inheritedBindingId&&AuthoringTargets.OwnsInheritedComponent(b,c))) && b.appliedAdapter==Id;
    public string Validate(CharacterBinding b) {
        var h=b.OutputCollider?b.OutputCollider.GetComponent<HurtRegion>():null;
        if(!h && b.appliedAdapter==Id)return "受控 HurtRegion 丢失，请撤销外部删除或显式恢复。";
        if(h&&(!Owns(b,h)||h.target!=b.OutputCollider||h.regionId!=b.draft.regionId))return "HurtRegion 归属、区域或目标引用外部改变，禁止接管。";
        return HurtOutput.ValidateStructure(b);
    }
    public string BuildPlan(CharacterBinding b)=>"HurtRegion + 独立 Rigidbody（kinematic / no gravity）+ owner HurtRegionGroup；主区域："+HurtOutput.MainSummary(b);
    public HurtMetadata ReadBack(CharacterBinding b,Collider c) {
        var h=c.GetComponent<HurtRegion>();if(!h)return null;
        return new HurtMetadata{partTag=h.partTag,groupTags=string.Join(",",h.groupTags),ownerId=CharacterBinding.Id(h.owner),aimAnchorId=h.aimAnchor?CharacterBinding.Id(h.aimAnchor):"",isBullseye=h.isBullseye,isSniperTarget=h.isSniperTarget,isPriorityTarget=h.isPriorityTarget,isIgnoredByFriendlyProjectiles=h.isIgnoredByFriendlyProjectiles,damageModifier=h.damageModifier,customData=h.customData};
    }
    public void Apply(CharacterBinding b,Collider c) {
        var body=c.GetComponent<Rigidbody>();if(!body)body=SavedCreationScope.AddComponent<Rigidbody>(c.gameObject);
        SavedCreationScope.RecordObject(body,"独立受击刚体");body.isKinematic=true;body.useGravity=false;
        var h=c.GetComponent<HurtRegion>();if(!h)h=SavedCreationScope.AddComponent<HurtRegion>(c.gameObject);
        SavedCreationScope.RegisterCompleteObjectUndo(h,"写入受击元数据");
        var m=CapsuleWriter.EffectiveMetadata(b);
        h.bindingId=b.bindingId;h.target=c;h.ownedRigidbody=body;h.regionId=b.draft.regionId;h.partTag=m.partTag;h.groupTags=m.groupTags.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);h.owner=CharacterBinding.Resolve<GameObject>(m.ownerId);h.aimAnchor=CharacterBinding.Resolve<Transform>(m.aimAnchorId);h.isBullseye=m.isBullseye;h.isSniperTarget=m.isSniperTarget;h.isPriorityTarget=m.isPriorityTarget;h.isIgnoredByFriendlyProjectiles=m.isIgnoredByFriendlyProjectiles;h.damageModifier=m.damageModifier;h.customData=m.customData;
        PrefabUtility.RecordPrefabInstancePropertyModifications(h);PrefabUtility.RecordPrefabInstancePropertyModifications(body);HurtOutput.EnsureGroup(b,c);
    }
}
}
