using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using ColliderForge.Runtime;
namespace ColliderForge {
public static class OutputOwnership {
    internal static void ValidateOperation(CharacterBinding b,bool detached=false) {
        if(!b||!b.Root||!b.Bone||!b.Bone.IsChildOf(b.Root)||EditorUtility.IsPersistent(b.Root)||!b.Root.gameObject.scene.IsValid()||string.IsNullOrEmpty(b.Root.gameObject.scene.path))throw new InvalidOperationException("需要已保存、已打开的精确角色/骨骼目标，骨骼必须属于角色。");
        if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("请退出运行模式再变更输出归属或引用。");
        AuthoringTargets.ValidateWrite(b,detached);
    }
    internal static Component DetachedGroup(CharacterBinding b) {
        if(string.IsNullOrEmpty(b.detachedGroupId))return null;
        if(!b.detachedGroupId.StartsWith("pending-group:",StringComparison.Ordinal)){var direct=CharacterBinding.Resolve<Component>(b.detachedGroupId);if(direct&&!EditorUtility.IsPersistent(direct))return direct;return b.detachedCacheId==b.detachedGroupId&&b.detachedCache?.Length>0&&b.detachedCache[0]&&b.detachedCache[0].transform.IsChildOf(b.Root)?b.detachedCache[0]:direct;}
        if(!b.Root)return null;
        Component group=b.detachedGroupAdapter==RagdollOutputAdapter.AdapterId?(Component)b.Root.GetComponent<CFRagdollRig>():b.Root.GetComponentsInChildren<CFHitBoxGroup>(true).SingleOrDefault(g=>g.transform.parent==b.Root&&g.name=="CF_Attack_"+b.detachedGroupToken&&g.authoringKey==b.workspace.workspaceId+"/"+b.draft.setId);
        return group&&CharacterBinding.Id(group)=="GlobalObjectId_V1-0-00000000000000000000000000000000-0-0"?group:null;
    }
    internal static Component[] DetachedComponents(CharacterBinding b) {
        if(!b.detachedGroupId.StartsWith("pending-group:",StringComparison.Ordinal)){if(b.detachedCacheId==b.detachedGroupId&&b.detachedCache!=null&&b.detachedCache.All(c=>c&&c.transform.IsChildOf(b.Root)))return b.detachedCache;return b.detachedComponents.Select(CharacterBinding.Resolve<Component>).ToArray();}
        var group=DetachedGroup(b);if(group is CFRagdollRig rig)return new Component[]{rig}.Concat(rig.colliders).Concat(rig.bodies).Concat(rig.joints.Where(j=>j)).ToArray();return new[]{group};
    }
    static CharacterBinding[] Ledgers()=>Resources.FindObjectsOfTypeAll<CharacterBinding>().Concat(AssetDatabase.FindAssets("t:CharacterWorkspace").Concat(AssetDatabase.FindAssets("t:CharacterBinding")).Distinct().SelectMany(g=>AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(g))).OfType<CharacterBinding>()).Distinct().ToArray();
    internal static void Clear(CharacterBinding b) {
        SavedCreationScope.RecordObject(b,"解除输出归属");b.outputId="";b.outputNodeToken="";b.appliedAdapter="";b.lastApplied="";b.inheritedBindingId="";b.keptIntent="";b.keptFields=Array.Empty<string>();b.ownedOutputComponents=Array.Empty<string>();b.ragdollIdentityCache=null;b.CacheOutput(null);EditorUtility.SetDirty(b);
    }
    static void Candidate(CharacterBinding b,Collider collider) {
        ValidateOperation(b);
        if(!b.Bone||!collider||EditorUtility.IsPersistent(collider)||collider.transform.parent!=b.Bone||collider.GetComponents<Collider>().Length!=1)throw new InvalidOperationException("请明确指定目标骨骼直接子节点的唯一 Collider。");
        if(!string.IsNullOrEmpty(b.outputId)||!string.IsNullOrEmpty(b.appliedAdapter)||!string.IsNullOrEmpty(b.detachedGroupId))throw new InvalidOperationException("先处理现有输出与孤立组账本。");
        if(Ledgers().Any(x=>x!=b&&(x.bindingId==b.bindingId||x.outputId==CharacterBinding.Id(collider)||x.orphanIds.Contains(CharacterBinding.Id(collider))||x.detachedComponents.Contains(CharacterBinding.Id(collider)))))throw new InvalidOperationException("候选或身份已被其他账本登记。");
        CapsuleWriter.KindOf(collider);CapsuleGeometry.ValidateTransform(collider.transform);
        if(CharacterBinding.Id(collider)=="GlobalObjectId_V1-0-00000000000000000000000000000000-0-0")throw new InvalidOperationException("请先保存待接管用户组件，建立明确持久身份。");
    }
    public static void AdoptCollider(CharacterBinding b,Collider collider,bool confirmed,bool includeRigidbody=false) {
        if(!confirmed)throw new InvalidOperationException("必须明确勾选接管。");
        if(AttackOutput.Is(b)||MovementHull.Is(b)||RagdollOutput.Is(b))throw new InvalidOperationException("此用途需要专用组/参数管理入口。");
        Candidate(b,collider);
        if(collider.GetComponent<Joint>())throw new InvalidOperationException("普通/受击节点的用户 Joint 不属于本写入器；保持原状。");
        var body=collider.GetComponent<Rigidbody>();var hurt=HurtOutput.Profile(b).purpose==OutputPurpose.HurtBox;
        if(collider.GetComponent<HurtRegion>())throw new InvalidOperationException("已有 HurtRegion 须先处理原归属，不能隐式接管。");
        if(hurt&&body&&!includeRigidbody)throw new InvalidOperationException("受击独立 Rigidbody 也必须明确勾选接管。");
        if(hurt){HurtOutput.Validate(b);var errors=ProjectPhysics.Validate(OutputPurpose.HurtBox).Where(i=>i.error).ToArray();if(errors.Length>0)throw new InvalidOperationException(string.Join("\n",errors.Select(i=>i.message)));}
        AuthoringTransaction.Run(b.workspace,"明确接管用户 Collider",()=>{
            SavedCreationScope.RecordObject(b,"建立接管基线");b.outputId=CharacterBinding.Id(collider);b.CacheOutput(collider);
            CapsuleWriter.CaptureMigratedBaseline(b);
            // Adoption is explicit and transactional. The normal adapter creates its metadata
            // and only the explicitly accepted body is allowed to join the Hurt manifest.
            if(hurt){HurtOutput.Apply(b,collider);b.appliedAdapter=HurtOutput.AdapterId(b);CapsuleWriter.CaptureMigratedBaseline(b);}
            EditorUtility.SetDirty(b);return true;
        });AuthoringEditSession.Applied(b.workspace);
    }
    public static void AdoptRig(CharacterBinding b,IDictionary<CharacterBinding,Collider> candidates,bool confirmed) {
        if(!confirmed)throw new InvalidOperationException("必须明确勾选接管整个 Rig 的 Collider / Rigidbody / CharacterJoint。");
        using var scope=b.workspace.UseTarget(b.targetId);var peers=RagdollOutput.Bindings(b);
        if(RagdollOutput.Rig(b)||peers.Any(p=>!candidates.ContainsKey(p)))throw new InvalidOperationException("已有 Rig 或候选清单不完整。");
        RagdollGraph.Validate(b.workspace);
        foreach(var p in peers) {
            Candidate(p,candidates[p]);var body=p.Bone.GetComponent<Rigidbody>();var joints=p.Bone.GetComponents<Joint>();var node=RagdollGraph.Node(p);bool root=string.IsNullOrEmpty(node.parentBoneId);
            if(!body||RagdollOutput.ExpectedBody(candidates[p])!=body||joints.Length!=(root?0:1)||!root&&!(joints[0] is CharacterJoint))throw new InvalidOperationException("候选必须有精确骨骼 Rigidbody 和非根唯一 CharacterJoint。");
            if(!root){var parent=peers.Single(x=>RagdollGraph.Node(x)==RagdollGraph.Parent(b.workspace,node));if(joints[0].connectedBody!=parent.Bone.GetComponent<Rigidbody>())throw new InvalidOperationException("候选关节连接不符合已审查骨骼图。");}
            if(Ledgers().Any(x=>x!=p&&x.ownedOutputComponents.Any(id=>id.EndsWith("|"+CharacterBinding.Id(body))||joints.Any(j=>id.EndsWith("|"+CharacterBinding.Id(j))))))throw new InvalidOperationException("骨骼组件已有其他归属。");
        }
        AuthoringTransaction.Run(b.workspace,"明确接管整个用户 Rig",()=>{
            var rig=SavedCreationScope.AddComponent<CFRagdollRig>(b.Root.gameObject);rig.authoringId=b.workspace.workspaceId;rig.bindingIds=peers.Select(p=>p.bindingId).ToArray();rig.bodies=peers.Select(p=>p.Bone.GetComponent<Rigidbody>()).ToArray();rig.joints=peers.Select(p=>p.Bone.GetComponent<CharacterJoint>()).ToArray();rig.colliders=peers.Select(p=>candidates[p]).ToArray();rig.animator=b.Root.GetComponentInChildren<Animator>(true);rig.RecordAuthoringReferences();
            foreach(var p in peers){SavedCreationScope.RecordObject(p,"接管 Rig 字段基线");p.outputId=CharacterBinding.Id(candidates[p]);p.CacheOutput(candidates[p]);p.appliedAdapter=RagdollOutputAdapter.AdapterId;p.lastApplied=JsonUtility.ToJson(RagdollOutput.Read(p));RagdollOutput.RefreshManifest(p);EditorUtility.SetDirty(p);}
            PrefabUtility.RecordPrefabInstancePropertyModifications(rig);return true;
        });AuthoringEditSession.Applied(b.workspace);
    }
    public static void DetachGroup(CharacterBinding b) {
        if(!AttackOutput.HasLedger(b)&&!RagdollOutput.HasLedger(b))throw new InvalidOperationException("没有已管理的完整输出组。");
        bool attack=AttackOutput.HasLedger(b);var peers=attack?AttackOutput.Peers(b):RagdollOutput.Bindings(b);
        Component group=attack?(Component)AttackOutput.Output(b):RagdollOutput.Rig(b);
        if(!group)throw new InvalidOperationException("组未加载，保留原账本。");
        if(peers.Any(p=>p.replacementReferences.Count>0))throw new InvalidOperationException("先处理待重连引用，再解除整个组。");
        if(attack&&((CFHitBoxGroup)group).authoringKey!=b.workspace.workspaceId+"/"+b.draft.setId||!attack&&((CFRagdollRig)group).authoringId!=b.workspace.workspaceId)throw new InvalidOperationException("输出组归属已改变。");
        if(peers.Any(p=>!string.IsNullOrEmpty(p.detachedGroupId)))throw new InvalidOperationException("先处理此前孤立组账本。");
        foreach(var p in peers){ValidateOperation(p);if(attack){if(!AttackOutput.HasLedger(p)||AttackOutput.Output(p)!=group)throw new InvalidOperationException("攻击组账本不完整。");}else RagdollOutput.ValidateManifest(p);}
        var components=attack?new[]{group}:new Component[]{group}.Concat(((CFRagdollRig)group).colliders).Concat(((CFRagdollRig)group).bodies).Concat(((CFRagdollRig)group).joints.Where(j=>j)).ToArray();
        var id=CharacterBinding.Id(group);if(id=="GlobalObjectId_V1-0-00000000000000000000000000000000-0-0")id="pending-group:"+Guid.NewGuid().ToString("N");var token=b.outputNodeToken;
        AuthoringTransaction.Run(b.workspace,"保留并解除整个输出组",()=>{foreach(var p in peers){var witness=string.IsNullOrEmpty(p.inheritedBindingId)?p.bindingId:p.inheritedBindingId;Clear(p);p.detachedBindingId=witness;p.detachedGroupId=id;p.detachedGroupToken=token;p.detachedGroupAdapter=attack?AttackOutput.AdapterId:RagdollOutputAdapter.AdapterId;p.detachedComponents=components.Select(CharacterBinding.Id).ToArray();}return true;});AuthoringEditSession.Applied(b.workspace);
    }
    public static WritePlan PlanCleanGroup(CharacterBinding b) {
        try {
            ValidateOperation(b,true);var group=DetachedGroup(b);
            if(!group||string.IsNullOrEmpty(b.detachedGroupId))throw new InvalidOperationException("孤立组未加载。");
            var components=DetachedComponents(b);bool pending=b.detachedGroupId.StartsWith("pending-group:",StringComparison.Ordinal);string Identity(Component c)=>pending?CharacterBinding.Id(c):PrefabLedgerPersistence.SavedId(c);if(components.Any(c=>!c)||!components.Select(Identity).SequenceEqual(b.detachedComponents))throw new InvalidOperationException("孤立组组件缺失或改变，拒绝猜测清理。");
            if(Ledgers().Any(p=>!string.IsNullOrEmpty(p.outputId)&&components.Contains(AttackOutput.HasLedger(p)?(Component)AttackOutput.Output(p):p.OutputCollider)))throw new InvalidOperationException("组件仍有活动归属。");
            if(!b.Root||!group.transform.IsChildOf(b.Root)||components.Distinct().Count()!=components.Length)throw new InvalidOperationException("孤立组目标或组件身份不符。");
            var ledgers=Ledgers();var orphanPeers=ledgers.Where(p=>p.detachedGroupId==b.detachedGroupId).ToArray();
            if(orphanPeers.Any(p=>p.workspace!=b.workspace||p.rootId!=b.rootId||(p.targetId??"")!=(b.targetId??"")||p.detachedGroupAdapter!=b.detachedGroupAdapter||!p.detachedComponents.OrderBy(x=>x).SequenceEqual(b.detachedComponents.OrderBy(x=>x)))||orphanPeers.Select(p=>p.bindingId).Distinct().Count()!=orphanPeers.Length)throw new InvalidOperationException("孤立组归属账本重复或不一致。");
            if(group is CFHitBoxGroup attack){if(b.detachedGroupAdapter!=AttackOutput.AdapterId||attack.authoringKey!=b.workspace.workspaceId+"/"+b.draft.setId||attack.transform.parent!=b.Root||b.detachedComponents.Length!=1||b.detachedComponents[0]!=Identity(group))throw new InvalidOperationException("孤立攻击组归属或组件清单已改变。");if(!attack.shapes.Select(s=>s.shapeId).OrderBy(x=>x).SequenceEqual(orphanPeers.Select(p=>p.draft.proxyId).OrderBy(x=>x)))throw new InvalidOperationException("孤立攻击形状与账本不一致。");if(attack.transform.childCount!=0||attack.GetComponents<Component>().Length!=2)throw new InvalidOperationException("攻击节点存在用户组件或子节点。");}
            else if(group is CFRagdollRig rig){if(b.detachedGroupAdapter!=RagdollOutputAdapter.AdapterId||rig.authoringId!=b.workspace.workspaceId||rig.transform!=b.Root||!rig.bindingIds.OrderBy(x=>x).SequenceEqual(orphanPeers.Select(p=>p.detachedBindingId).OrderBy(x=>x))||!rig.HasExactAuthoringReferences()||!new Component[]{rig}.Concat(rig.colliders).Concat(rig.bodies).Concat(rig.joints.Where(j=>j)).Select(Identity).OrderBy(x=>x).SequenceEqual(b.detachedComponents.OrderBy(x=>x)))throw new InvalidOperationException("孤立 Rig 组件见证或归属已改变。");foreach(var collider in rig.colliders)if(collider.transform.childCount!=0||collider.GetComponents<Component>().Length!=2)throw new InvalidOperationException("Collider 节点存在用户内容。");foreach(var body in rig.bodies){if(Resources.FindObjectsOfTypeAll<Collider>().Any(c=>c&&RagdollOutput.ExpectedBody(c)==body&&!rig.colliders.Contains(c))||Resources.FindObjectsOfTypeAll<Joint>().Any(j=>j&&j.connectedBody==body&&!rig.joints.Contains(j)))throw new InvalidOperationException("骨骼刚体仍被用户组件使用。");}}
            else throw new InvalidOperationException("未知孤立组类型。");
            return new WritePlan(WriteAction.Delete,"显式清理完整孤立组；保留骨骼。",PlanAction.Delete,SyncStatus.Modified);
        }catch(Exception e){return new WritePlan(WriteAction.Invalid,e.Message,PlanAction.Skip,SyncStatus.Missing,new[]{new PlanIssue(ValidationStatus.BindingInvalid,e.Message)});}
    }
    public static void CleanGroup(CharacterBinding b) {
        var plan=PlanCleanGroup(b);if(!plan.CanApply)throw new InvalidOperationException(plan.Details);
        var id=b.detachedGroupId;var peers=Ledgers().Where(p=>p.detachedGroupId==id).ToArray();foreach(var p in peers)ValidateOperation(p,true);
        AuthoringTransaction.Run(b.workspace,"显式清理孤立组",()=>{var group=DetachedGroup(b);if(group is CFRagdollRig rig){foreach(var j in rig.joints.Where(j=>j))Undo.DestroyObjectImmediate(j);foreach(var c in rig.colliders)Undo.DestroyObjectImmediate(c.gameObject);foreach(var body in rig.bodies)Undo.DestroyObjectImmediate(body);Undo.DestroyObjectImmediate(rig);}else Undo.DestroyObjectImmediate(group.gameObject);foreach(var p in peers){SavedCreationScope.RecordObject(p,"清理孤立组账本");p.detachedGroupId="";p.detachedGroupAdapter="";p.detachedBindingId="";p.detachedGroupToken="";p.detachedComponents=Array.Empty<string>();EditorUtility.SetDirty(p);}return true;});AuthoringEditSession.Applied(b.workspace);
    }
}
}
