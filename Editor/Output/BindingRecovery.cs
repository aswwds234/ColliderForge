using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace ColliderForge {
public static class BindingRecovery {
    public static void RecoverWorkspaceRoot(CharacterWorkspace w,Transform root) {
        if(!w||!root||!root.gameObject.scene.IsValid())throw new InvalidOperationException("指定场景或Prefab内容中的角色根节点。");
        if(w.copiedFromRoots.Contains(CharacterBinding.Id(root)))throw new InvalidOperationException("复制工作集必须指定新角色，不能重新指向原角色。");
        if(w.targets.Count>0) { var target=w.CurrentTarget;if(target==null)throw new InvalidOperationException("请先选择需要恢复的目标。");SavedCreationScope.RecordObject(w,"显式恢复目标根");target.rootId=CharacterBinding.Id(root);foreach(var b in w.AllBindings.Where(b=>b.targetId==target.targetId)){SavedCreationScope.RecordObject(b,"恢复目标根");b.rootId=target.rootId;EditorUtility.SetDirty(b);}EditorUtility.SetDirty(w);return; }
        SavedCreationScope.RecordObject(w,"恢复工作集根节点");w.rootId=CharacterBinding.Id(root);
        foreach(var b in w.sets.SelectMany(s=>s.proxies)){SavedCreationScope.RecordObjects(new UnityEngine.Object[]{b,b.draft},"恢复根节点依赖");b.rootId=w.rootId;b.draft.needsRefit=true;EditorUtility.SetDirty(b);EditorUtility.SetDirty(b.draft);}
        EditorUtility.SetDirty(w);
    }
    public static void NewWorkspaceIdentity(CharacterWorkspace w) {
        if(!w)throw new InvalidOperationException("请选择工作集。");
        var bindings=w.AllBindings.ToArray();
        bool copied=AssetDatabase.FindAssets("t:CharacterWorkspace").Select(g=>AssetDatabase.LoadAssetAtPath<CharacterWorkspace>(AssetDatabase.GUIDToAssetPath(g))).Any(other=>other&&other!=w&&other.workspaceId==w.workspaceId);
        string path=AssetDatabase.GetAssetPath(w);
        if(bindings.Any(b=>AssetDatabase.GetAssetPath(b)!=path||AssetDatabase.GetAssetPath(b.draft)!=path))throw new InvalidOperationException("工作集含外部共享草稿；请先复制为完整资产。");
        if(w.sources.Select(s=>s.sourceId).Distinct().Count()!=w.sources.Count || w.regions.Select(r=>r.regionId).Distinct().Count()!=w.regions.Count)throw new InvalidOperationException("内部ID存在歧义，无法确定选区映射；请先移除重复记录。");
        Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();
        SavedCreationScope.RecordObjects(new UnityEngine.Object[]{w}.Concat(bindings).Concat(bindings.Select(b=>b.draft)).ToArray(),"重建完整工作集身份");
        w.workspaceId=Guid.NewGuid().ToString("N");
        if(copied)w.copiedFromRoots=bindings.Select(b=>b.rootId).Concat(new[]{w.rootId}).Distinct().ToArray();
        if(copied)w.prefabGuid=""; // The copy must not compete with the original prefab registration.
        foreach(var target in w.targets){var old=target.targetId;target.targetId=Guid.NewGuid().ToString("N");if(w.activeTargetId==old)w.activeTargetId=target.targetId;foreach(var ledger in bindings.Where(b=>b.targetId==old))ledger.targetId=target.targetId;}
        var sources=w.sources.ToDictionary(s=>s.sourceId,s=>Guid.NewGuid().ToString("N"));
        foreach(var source in w.sources)source.sourceId=sources[source.sourceId];
        var regions=w.regions.ToDictionary(r=>r.regionId,r=>Guid.NewGuid().ToString("N"));
        if(w.mirror!=null){w.mirror.overrides.RemoveAll(o=>!regions.ContainsKey(o.regionId));foreach(var pair in w.mirror.overrides)pair.regionId=regions[pair.regionId];}
        foreach(var region in w.regions){region.regionId=regions[region.regionId];foreach(var selection in region.meshSelections)selection.sourceId=sources[selection.sourceId];}
        foreach(var set in w.sets){set.setId=Guid.NewGuid().ToString("N");foreach(var b in set.proxies){b.bindingId=Guid.NewGuid().ToString("N");b.draft.proxyId=Guid.NewGuid().ToString("N");b.draft.regionId=regions[b.draft.regionId];b.draft.setId=set.setId;b.draft.needsRefit=true;b.outputId="";b.ownedOutputComponents=Array.Empty<string>();b.outputNodeToken="";b.lastApplied="";b.keptFields=Array.Empty<string>();b.keptIntent="";b.orphanIds=Array.Empty<string>();EditorUtility.SetDirty(b);EditorUtility.SetDirty(b.draft);}}
        foreach(var b in bindings){b.workspace=w;b.requiresRetarget=copied||w.copiedFromRoots.Contains(b.rootId);b.bindingId=Guid.NewGuid().ToString("N");b.outputId="";b.ownedOutputComponents=Array.Empty<string>();b.outputNodeToken="";b.lastApplied="";b.appliedAdapter="";b.inheritedBindingId="";b.keptFields=Array.Empty<string>();b.keptIntent="";b.orphanIds=Array.Empty<string>();b.instanceWriteConfirmed=false;b.variantWriteConfirmed=false;EditorUtility.SetDirty(b);}
        foreach(var set in w.sets){set.profile.profileId=Guid.NewGuid().ToString("N");if(!string.IsNullOrEmpty(set.profile.mainRegionId)&&regions.TryGetValue(set.profile.mainRegionId,out var mapped))set.profile.mainRegionId=mapped;}
        EditorUtility.SetDirty(w);Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);Undo.IncrementCurrentGroup();
    }
    public static void RecoverSource(CharacterWorkspace w,MeshSource source,Renderer candidate) {
        if(!w.sources.Contains(source)||!candidate||!candidate.transform.IsChildOf(w.Root))throw new InvalidOperationException("请指定工作集角色内的 Renderer。");
        var mesh=candidate is SkinnedMeshRenderer sk?sk.sharedMesh:candidate.GetComponent<MeshFilter>()?.sharedMesh;
        if(!mesh)throw new InvalidOperationException("没有可用网格。");
        SavedCreationScope.RecordObject(w,"恢复网格来源");if(w.CurrentTarget!=null) {w.CurrentTarget.references.RemoveAll(x=>x.key==source.rendererId);w.CurrentTarget.references.Add(new TargetReference{key=source.rendererId,objectId=CharacterBinding.Id(candidate)});}else source.rendererId=CharacterBinding.Id(candidate);
        foreach(var region in w.regions.Where(r=>r.meshSelections.Any(s=>s.sourceId==source.sourceId))){region.revision++;foreach(var b in w.sets.SelectMany(s=>s.proxies).Where(p=>p.draft.regionId==region.regionId)){SavedCreationScope.RecordObject(b.draft,"网格依赖过期");b.draft.needsRefit=true;EditorUtility.SetDirty(b.draft);}}
        EditorUtility.SetDirty(w);
    }
    static CharacterBinding[] Ledgers() => AssetDatabase.FindAssets("t:CharacterBinding").Concat(AssetDatabase.FindAssets("t:CharacterWorkspace")).Distinct().SelectMany(g=>AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(g))).OfType<CharacterBinding>().ToArray();
    public static void RecoverOutput(CharacterBinding b,Collider candidate) {
        if(RagdollOutput.HasLedger(b))throw new InvalidOperationException("Rig身份必须整体一致，请恢复原Rig组件或撤销外部改动。");
        if(!b || !candidate || !b.Bone || candidate.transform.parent!=b.Bone)throw new InvalidOperationException("候选必须是目标骨骼的直接子节点 Collider。");
        if(b.OutputCollider && b.OutputCollider!=candidate)throw new InvalidOperationException("请先保留并解除旧输出。");
        if(Ledgers().Any(x=>x!=b && (x.outputId==CharacterBinding.Id(candidate)||x.bindingId==b.bindingId)))throw new InvalidOperationException("重复身份或候选已被其他绑定认领；先创建独立副本身份。");
        CapsuleWriter.KindOf(candidate);
        // A missing baseline is deliberately not silently accepted.
        if(string.IsNullOrEmpty(b.lastApplied))throw new InvalidOperationException("没有旧基线，禁止认领未知组件；请解除后新建输出。");
        SavedCreationScope.RecordObject(b,"显式恢复输出绑定");b.outputId=CharacterBinding.Id(candidate);
        EditorUtility.SetDirty(b);
    }
    public static void Detach(CharacterBinding b) {
        if(RagdollOutput.HasLedger(b))throw new InvalidOperationException("Rig 包含共享骨骼组件；请显式使用整个 Rig 的解除入口。");
        if(AttackOutput.HasLedger(b)){OutputOwnership.DetachGroup(b);return;}
        OutputOwnership.ValidateOperation(b);
        if(b.replacementReferences.Count>0)throw new InvalidOperationException("先处理待重连引用，再解除输出。");
        SavedCreationScope.RecordObject(b,"保留并解除输出");
        // KCC manages properties only and has no orphan node needing the former
        // adapter for deletion. Releasing it must also release its purpose guard.
        if(b.appliedAdapter==KccOutputAdapter.AdapterId)b.appliedAdapter="";
        if(!string.IsNullOrEmpty(b.outputId)){var id=b.outputId;if(id=="GlobalObjectId_V1-0-00000000000000000000000000000000-0-0"){if(string.IsNullOrEmpty(b.outputNodeToken))throw new InvalidOperationException("用户组件尚无持久身份，请先保存目标。");id="pending-collider:"+b.outputNodeToken;}b.orphanIds=b.orphanIds.Concat(new[]{id}).Distinct().ToArray();}
        b.outputId="";b.ownedOutputComponents=Array.Empty<string>();b.outputNodeToken="";b.inheritedBindingId="";b.lastApplied="";b.keptIntent="";b.keptFields=Array.Empty<string>();EditorUtility.SetDirty(b);AuthoringEditSession.Applied(b.workspace);
    }
    public static WritePlan PlanCleanOrphan(CharacterBinding b,string id) {
      try {
        OutputOwnership.ValidateOperation(b,true);
        if(!b||!b.orphanIds.Contains(id))throw new InvalidOperationException("未登记的孤立输出不可清理。");
        var c=Orphan(b,id);
        if(!c)throw new InvalidOperationException("输出未加载或已丢失，保留记录。");
        if(EditorUtility.IsPersistent(c)||c.transform.parent!=b.Bone||!c.transform.IsChildOf(b.Root))throw new InvalidOperationException("孤立节点的精确角色/骨骼归属已改变，拒绝清理。");
        if(Ledgers().Any(x=>x.OutputCollider==c))throw new InvalidOperationException("输出仍被绑定认领。");
        if(c.transform.childCount!=0 || c.GetComponents<Component>().Any(x=>!x || (!(x is Transform)&&x!=c&&!HurtOutput.Controlled(b,x))))throw new InvalidOperationException("存在子节点或未知组件，拒绝删除。");
        return new WritePlan(WriteAction.Delete,"显式删除已登记孤立节点："+c.name,PlanAction.Delete,SyncStatus.Modified);
      }catch(Exception e){return new WritePlan(WriteAction.Invalid,e.Message,PlanAction.Skip,SyncStatus.Missing,new[]{new PlanIssue(ValidationStatus.BindingInvalid,e.Message)});}
    }
    public static void CleanOrphan(CharacterBinding b,string id) {
        var plan=PlanCleanOrphan(b,id);if(!plan.CanApply)throw new InvalidOperationException(plan.Details);
        var c=Orphan(b,id);
        Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();
        try {HurtOutput.RemoveFromGroup(c);Undo.DestroyObjectImmediate(c.gameObject);SavedCreationScope.RecordObject(b,"清理孤立输出账本");b.orphanIds=b.orphanIds.Where(x=>x!=id).ToArray();EditorUtility.SetDirty(b);Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);Undo.IncrementCurrentGroup();}
        catch{Undo.FlushUndoRecordObjects();Undo.RevertAllDownToGroup(group);throw;}AuthoringEditSession.Applied(b.workspace);
    }
    public static Collider Orphan(CharacterBinding b,string id) {
        if(!id.StartsWith("pending-collider:",StringComparison.Ordinal)){var direct=CharacterBinding.Resolve<Collider>(id);if(direct&&!EditorUtility.IsPersistent(direct))return direct;return b.orphanCache!=null&&b.orphanCache.TryGetValue(id,out var cached)&&cached&&cached.transform.parent==b.Bone?cached:direct;}
        if(!b.Bone)return null;var token=id.Substring("pending-collider:".Length);var values=b.Bone.Cast<Transform>().Where(t=>t.name=="CF_"+token||t.name=="CF_Hurt_"+token).SelectMany(t=>t.GetComponents<Collider>()).ToArray();
        return values.Length==1&&CharacterBinding.Id(values[0])=="GlobalObjectId_V1-0-00000000000000000000000000000000-0-0"?values[0]:null;
    }
    public static void NewIdentity(CharacterBinding b) {
        if(!b||!b.draft)throw new InvalidOperationException("请选择绑定。");
        if(b.workspace&&b.workspace.targets.Count>0)throw new InvalidOperationException("共享工作集请使用“重建全部身份”，不可拆断共享代理。");
        var clone=UnityEngine.Object.Instantiate(b.draft);clone.name=b.draft.name+" 独立副本";clone.proxyId=Guid.NewGuid().ToString("N");
        var path=AssetDatabase.GetAssetPath(b);if(string.IsNullOrEmpty(path))throw new InvalidOperationException("请先保存绑定资产。");
        Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();
        AssetDatabase.AddObjectToAsset(clone,b);Undo.RegisterCreatedObjectUndo(clone,"复制独立草稿");SavedCreationScope.RecordObject(b,"重建绑定身份");
        b.bindingId=Guid.NewGuid().ToString("N");b.draft=clone;b.appliedAdapter="";b.inheritedBindingId="";b.outputId="";b.ownedOutputComponents=Array.Empty<string>();b.outputNodeToken="";b.lastApplied="";b.orphanIds=Array.Empty<string>();b.keptIntent="";b.keptFields=Array.Empty<string>();EditorUtility.SetDirty(b);
        Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);Undo.IncrementCurrentGroup();
    }
    public static void RecoverTargets(CharacterBinding b,Transform root,Transform bone,SkinnedMeshRenderer renderer) {
        if(!root||!bone||!bone.IsChildOf(root))throw new InvalidOperationException("骨骼必须属于指定角色。");
        if(b.workspace&&b.workspace.copiedFromRoots.Contains(CharacterBinding.Id(root)))throw new InvalidOperationException("复制工作集必须明确绑定新角色。");
        if(b.workspace&&b.workspace.targets.Count>0) {
            var w=b.workspace;var context=w.targets.Single(t=>t.targetId==b.targetId);if(context.rootId!=CharacterBinding.Id(root))throw new InvalidOperationException("先显式恢复此目标的根节点。");
            var region=w.regions.Single(r=>r.regionId==b.draft.regionId);SavedCreationScope.RecordObject(w,"恢复目标区域映射");context.references.RemoveAll(x=>x.key==region.boneId);context.references.Add(new TargetReference{key=region.boneId,objectId=CharacterBinding.Id(bone)});
            foreach(var peer in w.AllBindings.Where(p=>p.targetId==b.targetId&&p.draft.regionId==region.regionId)){SavedCreationScope.RecordObjects(new UnityEngine.Object[]{peer,peer.draft},"恢复目标骨骼");peer.boneId=CharacterBinding.Id(bone);peer.requiresRetarget=false;peer.draft.needsRefit=true;EditorUtility.SetDirty(peer);EditorUtility.SetDirty(peer.draft);}EditorUtility.SetDirty(w);return;
        }
        if(b.workspace && b.workspace.rootId!=CharacterBinding.Id(root))throw new InvalidOperationException("工作集根节点不同；请在该角色创建独立工作集并登记网格。");
        if(!b.workspace&&(!renderer||!renderer.transform.IsChildOf(root)))throw new InvalidOperationException("网格必须属于角色。");
        SavedCreationScope.RecordObjects(new UnityEngine.Object[]{b,b.draft},"恢复目标绑定");b.rootId=CharacterBinding.Id(root);b.boneId=CharacterBinding.Id(bone);if(renderer)b.rendererId=CharacterBinding.Id(renderer);
                if(b.workspace){
            SavedCreationScope.RecordObject(b.workspace,"恢复区域骨骼");var region=b.workspace.regions.Single(r=>r.regionId==b.draft.regionId);region.boneId=b.boneId;region.revision++;
            foreach(var proxy in b.workspace.sets.SelectMany(s=>s.proxies).Where(p=>p.draft.regionId==region.regionId)){
                SavedCreationScope.RecordObjects(new UnityEngine.Object[]{proxy,proxy.draft},"恢复区域依赖");proxy.boneId=b.boneId;proxy.draft.needsRefit=true;EditorUtility.SetDirty(proxy);EditorUtility.SetDirty(proxy.draft);
            }
            EditorUtility.SetDirty(b.workspace);
        }
        b.draft.needsRefit=true;EditorUtility.SetDirty(b);EditorUtility.SetDirty(b.draft);
    }
}
}

