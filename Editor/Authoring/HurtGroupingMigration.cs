using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using ColliderForge.Runtime;
namespace ColliderForge {
public sealed class HurtGroupingMigration : IAuthoringTargetMigrationStep {
    public int FromVersion=>2;
    public int ToVersion=>3;
    public string Description=>"v0.8 mainTarget 转 isBullseye，独立受击刚体、组及稳定首个主区域；备份原文件。";
    public static Action<CharacterWorkspace> BeforeTargetSave;
    static CharacterBinding[] Bindings(CharacterWorkspace w)=>w.AllBindings.Where(b=>HurtOutput.Profile(b).purpose==OutputPurpose.HurtBox).ToArray();
    public string[] TargetPaths(CharacterWorkspace w) {
        var paths=Bindings(w).Select(b=> {
            if(!b.Root||EditorUtility.IsPersistent(b.Root))throw new InvalidOperationException("请加载全部待迁移受击目标，再迁移；不猜测未加载映射。");
            var scene=b.Root.gameObject.scene;
            if(scene.isDirty)throw new InvalidOperationException("迁移目标含未保存编辑，请先处理："+scene.path);
            var stage=PrefabStageUtility.GetPrefabStage(b.Root.gameObject);
            if(string.IsNullOrEmpty(scene.path))throw new InvalidOperationException("迁移目标尚未保存。");
            return stage!=null?stage.assetPath:scene.path;
        }).Distinct().ToArray();
        foreach(var b in Bindings(w)) {
            if(!string.IsNullOrEmpty(b.outputId)&&!b.OutputCollider)throw new InvalidOperationException("旧输出丢失，不能迁移为空分组。");
            var c=b.OutputCollider;if(!c)continue;var h=c.GetComponent<HurtRegion>();
            if(h&&(h.target!=c||h.bindingId!=b.bindingId&&!(h.bindingId==b.inheritedBindingId&&AuthoringTargets.OwnsInheritedComponent(b,h))))throw new InvalidOperationException("旧 HurtRegion 归属无法验证。");
            if(c.GetComponent<Rigidbody>()&&(!h||h.ownedRigidbody!=c.GetComponent<Rigidbody>()))throw new InvalidOperationException("旧节点有未登记用户 Rigidbody，迁移不会接管。");
            var owner=CharacterBinding.Resolve<GameObject>(HurtOutput.TargetMetadata(b).ownerId);
            if(!owner)throw new InvalidOperationException("旧受击 owner 为空。");
            var g=owner.GetComponent<HurtRegionGroup>();if(g&&g.authoringId!=HurtOutput.Authority(b))throw new InvalidOperationException("旧 owner 上有未知分组，迁移不会接管。");
        }
        return paths;
    }
    public void Apply(CharacterWorkspace w) {
        var bindings=Bindings(w);
        foreach(var ownerSet in bindings.GroupBy(b=>HurtOutput.TargetMetadata(b).ownerId)) {
            var ordered=ownerSet.OrderBy(b=>w.regions.FindIndex(r=>r.regionId==b.draft.regionId)).ThenBy(b=>w.sets.FindIndex(s=>s.setId==b.draft.setId)).ToArray();
            var mains=ordered.Where(b=>HurtOutput.Metadata(b).isBullseye).ToArray();
            if(mains.Length>1)Debug.LogWarning("旧 mainTarget 有多个，迁移取工作集稳定首个主区域："+mains[0].draft.regionId);
            foreach(var b in ordered){var p=HurtOutput.Profile(b);p.adapterId="generic-region-v1";p.strategy=HurtStrategy.ProjectSettings;p.mainRegionId=mains.FirstOrDefault()?.draft.regionId??"";}
        }
        foreach(var b in bindings) {
            if(!b.OutputCollider)continue;
            Undo.RecordObject(b,"迁移受击账本");
            b.lastApplied="";b.appliedAdapter="generic-region-v1";
            var c=b.OutputCollider;Undo.RecordObject(c,"迁移非Trigger受击体");Undo.RecordObject(c.gameObject,"迁移受击层");
            var layer=ColliderForgeProjectSettings.instance.Resolve(PhysicsLayerKey.EntityPrecise);if(layer<0)throw new InvalidOperationException("受击层不存在，请先配置项目物理设置。");
            c.isTrigger=false;c.gameObject.layer=layer;
            new GenericRegionAdapter().Apply(b,c);HurtOutput.EnsureGroup(b,c);CapsuleWriter.CaptureMigratedBaseline(b);
        }
        foreach(var b in bindings.Where(b=>b.OutputCollider))HurtOutput.EnsureGroup(b,b.OutputCollider);
        EditorUtility.SetDirty(w);
    }
    public void SaveTargets(CharacterWorkspace w) {
        BeforeTargetSave?.Invoke(w);
        foreach(var target in Bindings(w).GroupBy(b=>b.targetId).Select(g=>g.First())) {
            using var context=w.UseTarget(target.targetId);
            AuthoringPersistence.SaveAll(w);
        }
    }
    public static void Menu() {
        var w=Selection.activeObject as CharacterWorkspace;
        if(!w)throw new InvalidOperationException("请在 Project 中选择工作集。");
        if(EditorUtility.DisplayDialog("迁移受击分组","自动备份Authoring及目标文件；旧主标记保留为可瞄准，多主目标取稳定首个。仅迁移已加载且已保存的目标。","备份并迁移","取消"))AuthoringMigration.Upgrade(w,true,AuthoringMigration.CurrentSchema);
    }
}
}
