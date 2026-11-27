using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ColliderForge
{
    public enum WriteAction { Create, Update, Keep, Conflict, Invalid, Replace, Delete }
    public readonly struct WritePlan
    {
        // action is retained for source compatibility with v0.8 integrations. New UI uses independent columns.
        public readonly WriteAction action;
        public readonly string message;
        public readonly PlanAction plannedAction;
        public readonly SyncStatus syncStatus;
        public readonly PlanIssue[] issues;
        public bool CanApply => action==WriteAction.Create||action==WriteAction.Update||action==WriteAction.Replace||action==WriteAction.Keep||action==WriteAction.Delete;
        public ValidationStatus[] validationStatuses => issues==null||issues.Length==0?new[]{ValidationStatus.Valid}:System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Distinct(System.Linq.Enumerable.Select(issues,i=>i.status)));
        public WritePlan(WriteAction action,string message,PlanAction plannedAction=PlanAction.Skip,SyncStatus syncStatus=SyncStatus.Draft,PlanIssue[] issues=null) {this.action=action;this.message=message;this.plannedAction=plannedAction;this.syncStatus=syncStatus;this.issues=issues??Array.Empty<PlanIssue>();}
        public string Details => message+(issues.Length==0?"":"\n"+string.Join("\n",System.Linq.Enumerable.Select(issues,i=>i.ToString())));
    }

    public static partial class CapsuleWriter
    {
        [Serializable] sealed class State
        {
            public Vector3 position, scale, center;
            public Quaternion rotation;
            public float radius, height, contactOffset;
            public int direction, layer;
            public bool enabled, trigger, active;
            public string parent, material;
            public string partTag, groupTags, ownerId, aimAnchorId, customData; [UnityEngine.Serialization.FormerlySerializedAs("mainTarget")] public bool isBullseye;
            public bool isSniperTarget,isPriorityTarget,isIgnoredByFriendlyProjectiles; public ColliderForge.Runtime.HurtRegion.DamageModifier damageModifier;
            public ShapeKind kind;
            public Vector3 size;
        }
        static string StateOf(Collider c) => JsonUtility.ToJson(new State {
            position = c.transform.localPosition, rotation = c.transform.localRotation, scale = c.transform.localScale,
            center = ReadShape(c).center, radius = ReadShape(c).radius, height = ReadShape(c).height,
            direction = c is CapsuleCollider capsule ? capsule.direction : 0,
            kind = KindOf(c), size = ReadShape(c).size,
            layer = c.gameObject.layer, enabled = c.enabled, trigger = c.isTrigger, active = c.gameObject.activeSelf,
            contactOffset = c.contactOffset, parent = CharacterBinding.Id(c.transform.parent),
            material = c.sharedMaterial ? CharacterBinding.Id(c.sharedMaterial) : "" });

        public static ShapeKind KindOf(Collider collider) => collider is CapsuleCollider ? ShapeKind.Capsule :
            collider is BoxCollider ? ShapeKind.Box : collider is SphereCollider ? ShapeKind.Sphere : throw new InvalidOperationException("生成组件类型无法识别。");
        public static CapsuleShape ReadShape(Collider c)
        {
            var shape = new CapsuleShape { kind = KindOf(c), rotation = Quaternion.identity };
            if (c is CapsuleCollider capsule) { shape.center=capsule.center; shape.radius=capsule.radius; shape.height=capsule.height; }
            if (c is BoxCollider box) { shape.center=box.center; shape.size=box.size; }
            if (c is SphereCollider sphere) { shape.center=sphere.center; shape.radius=sphere.radius; }
            return shape;
        }
        static Type ComponentType(ShapeKind kind) => kind == ShapeKind.Capsule ? typeof(CapsuleCollider) : kind == ShapeKind.Box ? typeof(BoxCollider) : typeof(SphereCollider);

        static WritePlan PlanCore(CharacterBinding binding)
        {
            try
            {
                if (!binding || !binding.draft || !binding.Root || !binding.Bone || (!binding.workspace && !binding.Renderer))
                    throw new InvalidOperationException("请选择有效草稿、角色、网格和骨骼绑定。");
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("请退出运行模式。");
                AuthoringTargets.ValidateWrite(binding);
                if (!binding.Root.gameObject.scene.IsValid() || (string.IsNullOrEmpty(binding.Root.gameObject.scene.path) &&
                    PrefabStageUtility.GetPrefabStage(binding.Root.gameObject) == null))
                    throw new InvalidOperationException("本阶段只支持已保存场景中的对象与 Prefab 实例。");
                if (!binding.Bone.IsChildOf(binding.Root) || (!binding.workspace && !binding.Renderer.transform.IsChildOf(binding.Root)))
                    throw new InvalidOperationException("骨骼或 Renderer 不属于当前角色。");
                CapsuleGeometry.ValidateTransform(binding.Bone);
                if (!binding.workspace) CapsuleGeometry.ValidateTransform(binding.Renderer.transform);
                var draft = binding.draft;
                if(draft.shape.IsValid)CapsuleGeometry.ValidateMatrix(binding.Bone.localToWorldMatrix*Matrix4x4.TRS(draft.shape.center,draft.shape.rotation,Vector3.one),binding.Bone.name+" / 代理形状轴");
                if (binding.workspace) WorkspaceOperations.Validate(binding);
                else {
                DraftOperations.ValidateBinding(binding);
                if (draft.selectionPending) throw new InvalidOperationException("镜像选区待绑定：请重新选择目标面并拟合。");
                if (draft.needsRefit) throw new InvalidOperationException("选区已修改，请点击“按当前选区重新拟合”后写入。");
                if (!draft.shape.IsValid || draft.triangles.Length == 0) throw new InvalidOperationException("形状或选区无效。");
                if (draft.sourceMesh != binding.Renderer.sharedMesh || draft.topology != CapsuleGeometry.Topology(draft.sourceMesh))
                    throw new InvalidOperationException("网格或拓扑已改变，请重新选区和拟合。");
                if (draft.schemaVersion < 2 || string.IsNullOrEmpty(draft.contentSignature))
                    throw new InvalidOperationException("旧版草稿尚无几何基线，请显式重新拟合当前选区（会重置手动调整）。");
                if (draft.targetBoneIndex != Array.IndexOf(binding.Renderer.bones, binding.Bone))
                    throw new InvalidOperationException("目标骨骼与草稿的网格骨骼索引不匹配，请重新绑定。");
                if (draft.contentSignature != CapsuleGeometry.ContentSignature(draft.sourceMesh))
                    throw new InvalidOperationException("网格几何、绑定姿态或权重已改变，选区保留；请重新拟合。");
                }
                // A copied ledger must not silently claim an existing output.
                foreach (var guid in System.Linq.Enumerable.Distinct(System.Linq.Enumerable.Concat(AssetDatabase.FindAssets("t:CharacterBinding"), AssetDatabase.FindAssets("t:CharacterWorkspace"))))
                {
                    foreach (var candidate in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(guid)))
                    {
                    var other = candidate as CharacterBinding;
                    if (other && other != binding && (other.bindingId == binding.bindingId ||
                        CharacterBinding.SameOutput(binding,other)))
                        throw new InvalidOperationException("绑定记录重复，请新建绑定；禁止复制已有绑定资产。");
                    }
                }
                if(AttackOutput.HasLedger(binding))throw new InvalidOperationException("已有攻击数据账本，请使用专用集合。"); if(MovementHull.HasLedger(binding))throw new InvalidOperationException("已有主胶囊账本，请先解除尺寸管理再切换用途。");
                HurtOutput.Validate(binding);
                var collider = binding.OutputCollider;
                if (!collider)
                    return string.IsNullOrEmpty(binding.outputId)
                        ? new WritePlan(WriteAction.Create, $"创建 1 个独立 {draft.shape.kind} 节点；已有用户组件保持原状。"+HurtOutput.PlanSummary(binding))
                        : new WritePlan(WriteAction.Conflict, "已生成对象丢失或场景未加载；禁止自动重建。");
                if (string.IsNullOrEmpty(binding.lastApplied)) return new WritePlan(WriteAction.Conflict,"缺少基线；请显式恢复绑定。");
                var differences = Differences(binding);
                if (System.Linq.Enumerable.Any(differences, d => d.conflict))
                    return new WritePlan(WriteAction.Conflict, string.Join("\n", System.Linq.Enumerable.Select(differences, d => d.ToString())));
                var s = draft.shape;
                if (KindOf(collider) != Desired(binding).kind)
                {
                    if(binding.replacementReferences.Count>0)return new WritePlan(WriteAction.Conflict,"先显式处理上次 Replace 的待重连引用。");
                    foreach (var component in collider.GetComponents<Component>())
                        if (!component || (!(component is Transform) && component != collider && !HurtOutput.Controlled(binding,component)))
                            return new WritePlan(WriteAction.Conflict, "输出节点存在其他组件，禁止自动替换 Collider。请先处理组件依赖。");
                    var references=ReplacementReferences.Scan(collider,binding);
                    var blocker=ReplacementReferences.Blocker(references,Desired(binding).kind);if(!string.IsNullOrEmpty(blocker))return new WritePlan(WriteAction.Invalid,blocker);
                    return new WritePlan(WriteAction.Replace, $"将 {KindOf(collider)} 替换为 {s.kind}；保留节点。{references.Length} 个用户引用待显式重连；HurtRegion.target 自动重连。可整体撤销。\n"+string.Join("\n",System.Linq.Enumerable.Select(references,r=>r.description)));
                }
                bool same = !HurtOutput.StructurePending(binding) && !MetadataPending(binding) && !System.Linq.Enumerable.Any(differences, d => d.write);
                return new WritePlan(same ? WriteAction.Keep : WriteAction.Update, same ? "无待写入差异；保留外部参数。" : HurtOutput.PlanSummary(binding)+"\n"+string.Join("\n",System.Linq.Enumerable.Select(differences,d=>d.ToString())));
            }
            catch (Exception e) { return new WritePlan(WriteAction.Invalid, e.Message); }
        }

        public static void Apply(CharacterBinding binding)
        {
            if(AttackOutput.Is(binding)){AttackOutput.Apply(binding);return;} if(AttackOutput.HasLedger(binding))throw new InvalidOperationException("已有攻击数据账本，请使用专用集合，不能改作Collider输出。"); if(MovementHull.Is(binding)){MovementHull.Apply(binding);return;}
            if(RagdollOutput.Is(binding)){RagdollOutput.Apply(binding);return;}
            if(AttackOutput.HasLedger(binding))throw new InvalidOperationException("已有攻击数据账本，请使用专用集合。"); if(MovementHull.HasLedger(binding))throw new InvalidOperationException("已有主胶囊账本，请先解除尺寸管理再切换用途。");
            var plan = Plan(binding);
            if (plan.action == WriteAction.Keep) {AuthoringEditSession.Applied(binding.workspace);return;}
            if (!plan.CanApply) throw new InvalidOperationException(plan.Details);
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("ColliderForge 写入基础形状");
            var original=binding.OutputCollider;
            var references=plan.action==WriteAction.Replace?ReplacementReferences.Scan(original,binding):Array.Empty<ReplacementReference>();
            string originalJson=original?EditorJsonUtility.ToJson(original):null;
            float originalOffset=original?original.contactOffset:0;
            int originalInclude=original?original.includeLayers.value:0, originalExclude=original?original.excludeLayers.value:0, originalPriority=original?original.layerOverridePriority:0;
            bool originalContacts=original&&original.providesContacts;
            string token=string.IsNullOrEmpty(binding.outputNodeToken)?Guid.NewGuid().ToString("N"):binding.outputNodeToken;
            try
            {
                var collider = binding.OutputCollider;
                var desired = collider ? Desired(binding) : null;
                if (!collider)
                {
                    var go = new GameObject((HurtOutput.Profile(binding).purpose==OutputPurpose.HurtBox?"CF_Hurt_":"CF_") + token);
                    SavedCreationScope.RegisterCreated(go, "创建形状节点");
                    SavedCreationScope.SetTransformParent(go.transform, binding.Bone, "绑定骨骼");
                    collider = (Collider)SavedCreationScope.AddComponent(go, ComponentType(binding.draft.shape.kind));
                    go.layer = binding.Bone.gameObject.layer;
                }
                else if (plan.action == WriteAction.Replace)
                {
                    var go = collider.gameObject;
                    bool enabled = collider.enabled, trigger = collider.isTrigger;
                    var material = collider.sharedMaterial; float offset = collider.contactOffset;
                    var include = collider.includeLayers; var exclude = collider.excludeLayers; int priority = collider.layerOverridePriority;
                    bool contacts = collider.providesContacts;
                    Undo.DestroyObjectImmediate(collider);
                    collider = (Collider)SavedCreationScope.AddComponent(go, ComponentType(desired.kind));
                    collider.enabled=enabled; collider.isTrigger=trigger; collider.sharedMaterial=material; collider.contactOffset=offset;
                    collider.includeLayers=include; collider.excludeLayers=exclude; collider.layerOverridePriority=priority; collider.providesContacts=contacts;
                }
                SavedCreationScope.RecordObjects(new UnityEngine.Object[] { collider, collider.transform, collider.gameObject }, "更新基础形状");
                if (desired == null) desired = Desired(binding);
                WriteState(collider, desired);
                if(HurtOutput.Profile(binding).configureNative){collider.gameObject.layer=desired.layer;collider.enabled=desired.enabled;collider.isTrigger=desired.trigger;collider.sharedMaterial=CharacterBinding.Resolve<PhysicsMaterial>(desired.material);}
                if(HurtOutput.Profile(binding).purpose==OutputPurpose.HurtBox){collider.gameObject.layer=desired.layer;collider.isTrigger=false;}
                HurtOutput.Apply(binding,collider);
                BeforeCommit?.Invoke(binding, collider);
                PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
                PrefabUtility.RecordPrefabInstancePropertyModifications(collider.transform);
                // Structural Undo APIs flush prior incremental records. Record the ledger only
                // after all object/component creation or destruction, immediately before changing it.
                SavedCreationScope.RecordObject(binding, "记录输出归属");
                binding.outputId = CharacterBinding.Id(collider);
                binding.outputNodeToken=token;
                binding.CacheOutput(collider);
                ReplacementReferences.Record(binding,references,collider);
                binding.appliedAdapter=HurtOutput.AdapterId(binding);
                HurtOutput.RefreshManifest(binding);
                var committed=JsonUtility.FromJson<State>(Snapshot(binding,collider)); SetMetadata(committed,GetMetadata(desired)); binding.lastApplied=JsonUtility.ToJson(committed);
                EditorUtility.SetDirty(binding);
                EditorSceneManager.MarkSceneDirty(binding.Root.gameObject.scene);
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
                Undo.IncrementCurrentGroup();
            }
            catch { Undo.FlushUndoRecordObjects(); Undo.RevertAllDownToGroup(group);
                var restored=binding.OutputCollider;
                if(restored && originalJson!=null)EditorJsonUtility.FromJsonOverwrite(originalJson,restored);
                if(restored){restored.contactOffset=originalOffset;restored.includeLayers=originalInclude;restored.excludeLayers=originalExclude;restored.layerOverridePriority=originalPriority;restored.providesContacts=originalContacts;}
                throw; }
            AuthoringEditSession.Applied(binding.workspace);
        }
    }
}



