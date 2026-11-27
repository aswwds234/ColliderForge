using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using ColliderForge.Runtime;
namespace ColliderForge {
public static partial class HurtOutput {
    public static void RefreshManifest(CharacterBinding b) {
        if(RagdollOutput.HasLedger(b)){RagdollOutput.RefreshManifest(b);return;}
        var c=b.OutputCollider;if(!c){b.ownedOutputComponents=Array.Empty<string>();return;}
        var h=c.GetComponent<HurtRegion>();var objects=new List<Component>{c};
        if(h&&(ExistingAdapter(b)??Adapter(b))?.Owns(b,h)==true){objects.Add(h);if(h.ownedRigidbody)objects.Add(h.ownedRigidbody);if(h.group)objects.Add(h.group);}
        Component Persistent(Component component) {
            var root=b.Root;if(!root||!root.gameObject.scene.path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))return component;
            while(root.parent)root=root.parent;
            var saved=AssetDatabase.LoadAssetAtPath<GameObject>(root.gameObject.scene.path);if(!saved)return component;
            var indices=new Stack<int>();var t=component.transform;while(t&&t!=root){indices.Push(t.GetSiblingIndex());t=t.parent;}if(t!=root)return component;
            var dest=saved.transform;foreach(var i in indices){if(i>=dest.childCount)return component;dest=dest.GetChild(i);}
            int index=Array.IndexOf(component.GetComponents(component.GetType()),component);var values=dest.GetComponents(component.GetType());return index>=0&&index<values.Length?values[index]:component;
        }
        b.ownedOutputComponents=objects.Select(x=>x.GetType().FullName+"|"+CharacterBinding.Id(Persistent(x))).ToArray();
    }
    public static string AdapterId(CharacterBinding b)=>Profile(b).purpose==OutputPurpose.HurtBox&&string.IsNullOrEmpty(Profile(b).adapterId)?"generic-region-v1":Profile(b).adapterId;
    internal static string Authority(CharacterBinding b)=>b.workspace?b.workspace.workspaceId:b.rootId;
    static HurtMetadata Effective(CharacterBinding b)=>b.OutputCollider?CapsuleWriter.EffectiveMetadata(b):TargetMetadata(b);
    static GameObject Owner(CharacterBinding b)=>CharacterBinding.Resolve<GameObject>(Effective(b).ownerId);
    internal static CharacterBinding[] Peers(CharacterBinding b) {
        var owner=Owner(b);
        var all=b.workspace?b.workspace.AllBindings:Resources.FindObjectsOfTypeAll<CharacterBinding>();
        var peers=all.Where(x=>x&&x.draft&&x.rootId==b.rootId&&(x.targetId==b.targetId||string.IsNullOrEmpty(x.targetId)&&string.IsNullOrEmpty(b.targetId))&&Profile(x).purpose==OutputPurpose.HurtBox&&Owner(x)==owner);
        if(b.workspace)peers=peers.OrderBy(x=>b.workspace.regions.FindIndex(r=>r.regionId==x.draft.regionId)).ThenBy(x=>b.workspace.sets.FindIndex(s=>s.setId==x.draft.setId));
        else peers=peers.OrderBy(x=>x.bindingId,StringComparer.Ordinal);
        return peers.ToArray();
    }
    static string Selected(CharacterBinding b) {
        var selections=Peers(b).Select(x=>Profile(x).mainRegionId).Where(x=>!string.IsNullOrEmpty(x)).Distinct().ToArray();
        if(selections.Length>1)throw new InvalidOperationException("同一 owner 的输出集选择了不同主区域。");
        return selections.FirstOrDefault();
    }
    static CharacterBinding MainBinding(CharacterBinding b) {
        var peers=Peers(b);var selected=Selected(b);
        if(!string.IsNullOrEmpty(selected))return peers.FirstOrDefault(x=>x.draft.regionId==selected)??throw new InvalidOperationException("mainRegion 不在本角色 regions 中。");
        return peers.FirstOrDefault(x=>Effective(x).isBullseye&&Effective(x).partTag=="chest")??peers.FirstOrDefault(x=>Effective(x).isBullseye);
    }
    public static string MainSummary(CharacterBinding b) {var main=MainBinding(b);return main?main.draft.regionId+(string.IsNullOrEmpty(Selected(b))?"（自动）":"（指定）"):"空（无可瞄准区域）";}
    public static bool OwnsBody(CharacterBinding b,Component component) {
        if(!(component is Rigidbody body))return false;
        var h=body.GetComponent<HurtRegion>();return h&&h.ownedRigidbody==body&&(ExistingAdapter(b)??Adapter(b)).Owns(b,h);
    }
    public static string ValidateStructure(CharacterBinding b) {
        var owner=Owner(b);if(!owner)return "HurtBox owner 为空。";
        if(!owner.transform.IsChildOf(b.Root))return "HurtBox owner 必须属于当前角色。";
        MainBinding(b);
        var h=b.OutputCollider?b.OutputCollider.GetComponent<HurtRegion>():null;
        var body=b.OutputCollider?b.OutputCollider.GetComponent<Rigidbody>():null;
        if(body&&(!h||h.ownedRigidbody!=body))return "受击节点已有未登记 Rigidbody，禁止接管。";
        if(h&&h.ownedRigidbody&&!body)return "已登记的受击 Rigidbody 丢失。";
        var group=owner.GetComponent<HurtRegionGroup>();
        if(group) {
            if(group.authoringId!=Authority(b))return "owner 上已有未知 HurtRegionGroup，禁止接管。";
            if(group.regions==null||group.regions.Any(x=>!x)||group.regions.Distinct().Count()!=group.regions.Length)return "regions 有空元素或重复元素。";
            if(group.mainRegion&&!group.regions.Contains(group.mainRegion))return "mainRegion 不在 regions 中。";
            foreach(var region in group.regions) {
                if(!region.owner||region.group!=group)return "regions 的 owner 或 group 引用不一致。";
                if(!Resources.FindObjectsOfTypeAll<CharacterBinding>().Any(x=>x&&x.draft&&(x.OutputCollider==region.target||x.orphanIds.Any(id=>BindingRecovery.Orphan(x,id)==region.target))&&(x.bindingId==region.bindingId||x.inheritedBindingId==region.bindingId)))return "regions 含未登记用户区域，禁止移除或接管。";
            }
        }
        if(h&&h.group&&(h.group.authoringId!=Authority(b)||!h.group.regions.Contains(h)))return "受击分组归属外部改变。";
        return null;
    }
    static HurtRegion[] OutputRegions(CharacterBinding b,Collider pending=null) {
        return Peers(b).Select(x=>x==b&&pending?pending:x.OutputCollider).Where(x=>x).Select(x=>x.GetComponent<HurtRegion>()).Where(x=>x).Distinct().ToArray();
    }
    static HurtRegion DesiredMain(CharacterBinding b,HurtRegion[] regions) {
        var selected=Selected(b);
        if(!string.IsNullOrEmpty(selected))return regions.FirstOrDefault(x=>x.regionId==selected);
        return regions.FirstOrDefault(x=>x.isBullseye&&x.partTag=="chest")??regions.FirstOrDefault(x=>x.isBullseye);
    }
    public static bool StructurePending(CharacterBinding b) {
        if(Profile(b).purpose!=OutputPurpose.HurtBox||!b.OutputCollider)return false;
        var h=b.OutputCollider.GetComponent<HurtRegion>();var body=b.OutputCollider.GetComponent<Rigidbody>();var group=Owner(b)?.GetComponent<HurtRegionGroup>();
        if(!h||!body||!body.isKinematic||body.useGravity||!group||h.group!=group||b.OutputCollider.attachedRigidbody!=body)return true;
        var regions=OutputRegions(b);
        return !group.regions.SequenceEqual(regions)||group.mainRegion!=DesiredMain(b,regions)||regions.Where((r,i)=>r.indexInGroup!=i).Any();
    }
    internal static void EnsureGroup(CharacterBinding b,Collider pending) {
        var owner=Owner(b);var group=owner.GetComponent<HurtRegionGroup>();
        var region=pending.GetComponent<HurtRegion>();var old=region.group;
        if(old&&old!=group) {
            SavedCreationScope.RecordObject(old,"转移受击分组");old.regions=old.regions.Where(x=>x!=region).ToArray();
            if(old.mainRegion==region)old.mainRegion=old.regions.FirstOrDefault(x=>x.isBullseye&&x.partTag=="chest")??old.regions.FirstOrDefault(x=>x.isBullseye);
            for(int i=0;i<old.regions.Length;i++){SavedCreationScope.RecordObject(old.regions[i],"转移索引");old.regions[i].indexInGroup=i;}
            PrefabUtility.RecordPrefabInstancePropertyModifications(old);
        }
        if(!group)group=SavedCreationScope.AddComponent<HurtRegionGroup>(owner);
        var regions=OutputRegions(b,pending);var main=DesiredMain(b,regions);
        if(group.authoringId==Authority(b)&&group.regions.SequenceEqual(regions)&&group.mainRegion==main&&regions.Select((h,i)=>h.group==group&&h.indexInGroup==i).All(x=>x))return;
        SavedCreationScope.RegisterCompleteObjectUndo(group,"维护受击分组");group.authoringId=Authority(b);
        group.regions=regions;group.mainRegion=main;
        for(int i=0;i<group.regions.Length;i++){var h=group.regions[i];if(h.group==group&&h.indexInGroup==i)continue;SavedCreationScope.RecordObject(h,"维护受击索引");h.group=group;h.indexInGroup=i;PrefabUtility.RecordPrefabInstancePropertyModifications(h);}
        PrefabUtility.RecordPrefabInstancePropertyModifications(group);
    }
    public static IEnumerable<PlanIssue> Issues(CharacterBinding b) {
        if(Profile(b).purpose!=OutputPurpose.HurtBox)yield break;
        var error=ValidateStructure(b);if(error!=null)yield return new PlanIssue(ValidationStatus.GroupInvalid,error);
        if(!Peers(b).Any(x=>Effective(x).isBullseye))yield return new PlanIssue(ValidationStatus.GroupInvalid,"角色没有任何 isBullseye 区域。",false);
        var tag=Effective(b).partTag;
        if(!string.IsNullOrEmpty(tag)&&!ColliderForgeProjectSettings.instance.partTags.Contains(tag))yield return new PlanIssue(ValidationStatus.GroupInvalid,"未知 partTag："+tag,false);
    }
    public static IEnumerable<PlanIssue> ValidateSet(CharacterWorkspace w,ShapeSet set) {
        if(set.profile.purpose==OutputPurpose.HurtBox&&set.proxies.Count==0)yield return new PlanIssue(ValidationStatus.GroupInvalid,"HurtBox 输出集为空，角色无法被受击查询命中。",false);
    }
    internal static void RemoveFromGroup(Collider collider) {
        var h=collider.GetComponent<HurtRegion>();var group=h?h.group:null;if(!group)return;
        SavedCreationScope.RecordObject(group,"清理受击分组成员");group.regions=group.regions.Where(x=>x!=h).ToArray();
        if(group.mainRegion==h)group.mainRegion=group.regions.FirstOrDefault(x=>x.isBullseye&&x.partTag=="chest")??group.regions.FirstOrDefault(x=>x.isBullseye);
        for(int i=0;i<group.regions.Length;i++){SavedCreationScope.RecordObject(group.regions[i],"清理受击索引");group.regions[i].indexInGroup=i;PrefabUtility.RecordPrefabInstancePropertyModifications(group.regions[i]);}
        PrefabUtility.RecordPrefabInstancePropertyModifications(group);
    }
    public static void RemoveOutput(CharacterBinding b) {
        var c=b.OutputCollider;if(!c)return;
        if(c.transform.childCount>0||c.GetComponents<Component>().Any(x=>!x||(!(x is Transform)&&x!=c&&!Controlled(b,x))))throw new InvalidOperationException("受击输出含未知组件或子节点，禁止删除。");
        var h=c.GetComponent<HurtRegion>();var group=h?h.group:null;
        Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int undo=Undo.GetCurrentGroup();
        try {
            if(group){SavedCreationScope.RecordObject(group,"移除受击区域");group.regions=group.regions.Where(x=>x!=h).ToArray();if(group.mainRegion==h)group.mainRegion=group.regions.FirstOrDefault(x=>x.isBullseye&&x.partTag=="chest")??group.regions.FirstOrDefault(x=>x.isBullseye);for(int i=0;i<group.regions.Length;i++){SavedCreationScope.RecordObject(group.regions[i],"更新受击索引");group.regions[i].indexInGroup=i;PrefabUtility.RecordPrefabInstancePropertyModifications(group.regions[i]);}PrefabUtility.RecordPrefabInstancePropertyModifications(group);}
            Undo.DestroyObjectImmediate(c.gameObject);SavedCreationScope.RecordObject(b,"移除输出账本");b.outputId="";b.outputNodeToken="";b.lastApplied="";b.appliedAdapter="";b.ownedOutputComponents=Array.Empty<string>();b.keptIntent="";b.keptFields=Array.Empty<string>();b.CacheOutput(null);EditorUtility.SetDirty(b);
            Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(undo);
        }catch{Undo.FlushUndoRecordObjects();Undo.RevertAllDownToGroup(undo);throw;}finally{Undo.IncrementCurrentGroup();}
    }
}
}
