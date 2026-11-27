using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ColliderForge
{
    // Schema 2 is the shared authoring/save foundation, NOT the full v1.1 Hurt
    // migration. Stage 02 registers the subsequent step after implementing F10.8.
    public interface IAuthoringMigrationStep
    {
        int FromVersion { get; }
        int ToVersion { get; }
        string Description { get; }
        void Apply(CharacterWorkspace workspace);
    }
    public interface IAuthoringTargetMigrationStep : IAuthoringMigrationStep { string[] TargetPaths(CharacterWorkspace workspace); void SaveTargets(CharacterWorkspace workspace); }
    public sealed class MigrationResult
    {
        public CharacterWorkspace workspace;
        public bool changed;
        public string backupDirectory;
    }
    public static class AuthoringMigration
    {
        public const int FoundationSchema=2;
        public const int CurrentSchema=4;
        static readonly Dictionary<int,IAuthoringMigrationStep> steps=new Dictionary<int,IAuthoringMigrationStep>{{1,new SharedTargetsStep()},{2,new HurtGroupingMigration()},{3,new CompactSelectionMigration()}};
        public static IDisposable Register(IAuthoringMigrationStep step)
        {
            if(step==null||step.ToVersion!=step.FromVersion+1||steps.ContainsKey(step.FromVersion))throw new ArgumentException("迁移版本必须连续且不可覆盖已注册步骤。");
            steps.Add(step.FromVersion,step);return new Registration(step);
        }
        sealed class Registration : IDisposable
        {
            readonly IAuthoringMigrationStep step;
            public Registration(IAuthoringMigrationStep step){this.step=step;}
            public void Dispose(){if(steps.TryGetValue(step.FromVersion,out var current)&&ReferenceEquals(current,step))steps.Remove(step.FromVersion);}
        }
        sealed class SharedTargetsStep : IAuthoringMigrationStep
        {
            public int FromVersion=>1;public int ToVersion=>2;
            public string Description=>"保留旧脚本、GUID、选区、形状和输出账本，登记共享工作集目标；不转换 Hurt 分组。";
            public void Apply(CharacterWorkspace w)
            {
                if(w.targets.Count>0){w.AttachReferences();return;}
                if(string.IsNullOrEmpty(w.rootId)||w.AllBindings.Any(b=>b.rootId!=w.rootId))throw new InvalidOperationException("旧工作集根身份不一致，请先显式恢复。未迁移。");
                var target=new AuthoringTarget{rootId=w.rootId};
                var keys=w.sources.Select(s=>s.rendererId).Concat(w.regions.Select(r=>r.boneId))
                    .Concat(w.regions.SelectMany(r=>new[]{r.hurt.ownerId,r.hurt.aimAnchorId})).Where(k=>!string.IsNullOrEmpty(k)).Distinct().ToArray();
                var root=CharacterBinding.Resolve<Transform>(w.rootId);
                if(!root||EditorUtility.IsPersistent(root))throw new InvalidOperationException("请先加载旧工作集的目标场景或 Prefab Stage，再迁移引用映射。");
                var path=AuthoringTargets.PrefabPath(root);w.prefabGuid=AssetDatabase.AssetPathToGUID(path);
                foreach(var key in keys)
                {
                    target.references.Add(new TargetReference{key=key,objectId=key});
                    if(w.references.All(r=>r.key!=key))w.references.Add(new AuthoringReference{key=key,prefabObjectId=AuthoringTargets.SourceIdentity(CharacterBinding.Resolve<Object>(key),path)});
                }
                foreach(var b in w.AllBindings){b.targetId=target.targetId;b.workspace=w;EditorUtility.SetDirty(b);}
                w.targets.Add(target);w.activeTargetId=target.targetId;w.AttachReferences();
            }
        }
        [Serializable] sealed class BackupManifest { public string createdUtc;public string[] paths;public string note; }
        static string Backup(string[] paths)
        {
            foreach(var path in paths)
            {
                AuthoringPersistence.RequireWritable(path);
                if(!path.EndsWith(".unity",StringComparison.OrdinalIgnoreCase)&&AssetDatabase.LoadAllAssetsAtPath(path).Any(EditorUtility.IsDirty))throw new InvalidOperationException("迁移前请先保存或处理该文件的未保存编辑（不会自动保存）："+path);
            }
            var folder=Path.GetFullPath("ColliderForgeBackups/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff")+"-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            foreach(var path in paths)
            {
                var target=Path.Combine(folder,path);Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(path,target,false);if(File.Exists(path+".meta"))File.Copy(path+".meta",target+".meta",false);
            }
            File.WriteAllText(Path.Combine(folder,"manifest.json"),JsonUtility.ToJson(new BackupManifest{createdUtc=DateTime.UtcNow.ToString("O"),paths=paths,note="原始字节与meta备份；包含Authoring及迁移步骤声明的目标文件。"},true));
            return folder;
        }
        static void Rollback(string[] paths,string backup)
        {
            foreach(var path in paths)
            {
                File.Copy(Path.Combine(backup,path),path,true);
                if(File.Exists(Path.Combine(backup,path)+".meta"))File.Copy(Path.Combine(backup,path)+".meta",path+".meta",true);
                if(!path.EndsWith(".unity",StringComparison.OrdinalIgnoreCase))AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
            }
        }
        public static MigrationResult Upgrade(CharacterWorkspace workspace,bool confirmed,int toVersion=FoundationSchema)
        {
            if(!workspace)throw new ArgumentNullException(nameof(workspace));
            if(!confirmed||workspace.schemaVersion==toVersion)return new MigrationResult{workspace=workspace};
            if(workspace.schemaVersion<1||workspace.schemaVersion>toVersion)throw new InvalidOperationException("不支持该工作集schemaVersion，禁止猜测转换。");
            var chain=new List<IAuthoringMigrationStep>();
            for(int v=workspace.schemaVersion;v<toVersion;v++){if(!steps.TryGetValue(v,out var step))throw new InvalidOperationException("缺少迁移步骤："+v);chain.Add(step);}
            var targetSteps=chain.OfType<IAuthoringTargetMigrationStep>().ToArray();
            var paths=AuthoringPersistence.AssetPaths(workspace).Concat(targetSteps.SelectMany(step=>step.TargetPaths(workspace))).Distinct().ToArray();var backup=Backup(paths);
            Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int undo=Undo.GetCurrentGroup();Undo.RegisterCompleteObjectUndo(AuthoringPersistence.Assets(workspace),"迁移工作集");
            try
            {
                foreach(var step in chain){step.Apply(workspace);workspace.schemaVersion=step.ToVersion;EditorUtility.SetDirty(workspace);}
                foreach(var step in targetSteps)step.SaveTargets(workspace);
                AuthoringPersistence.SaveAssets(workspace);Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(undo);Undo.IncrementCurrentGroup();
                return new MigrationResult{workspace=workspace,changed=true,backupDirectory=backup};
            }
            catch(Exception e){Undo.FlushUndoRecordObjects();Undo.RevertAllDownToGroup(undo);Rollback(paths,backup);throw new InvalidOperationException("迁移失败，已恢复原资产和目标；备份："+backup,e);}
        }
        public static MigrationResult FromShape(CharacterBinding binding,bool confirmed)
        {
            if(!binding||!binding.draft)throw new InvalidOperationException("请选择完整的 Shape Authoring 绑定与草稿。");
            if(binding.workspace)return Upgrade(binding.workspace,confirmed);
            if(!confirmed)return new MigrationResult();
            var d=binding.draft;
            // A legacy draft signature is interpreted differently by workspace
            // authoring. Refuse a partial conversion when another binding owns
            // that same draft, including unloaded persistent subassets.
            var candidates=Resources.FindObjectsOfTypeAll<CharacterBinding>().AsEnumerable();
            var candidatePaths=AssetDatabase.FindAssets("t:CharacterBinding").Concat(AssetDatabase.FindAssets("t:CharacterWorkspace"))
                .Select(AssetDatabase.GUIDToAssetPath).Distinct();
            candidates=candidates.Concat(candidatePaths.SelectMany(AssetDatabase.LoadAllAssetsAtPath).OfType<CharacterBinding>());
            if(candidates.Any(other=>other&&other!=binding&&other.draft==d))
                throw new InvalidOperationException("此旧 Shape 草稿仍被其他绑定共享；请先为待迁移绑定建立独立草稿副本，再迁移。原资产未修改。");
            if(!binding.Root||!binding.Bone||!binding.Renderer)throw new InvalidOperationException("旧Shape目标未加载或引用丢失，请打开原目标后迁移。");
            if(d.schemaVersion>2||d.schemaVersion<1)throw new InvalidOperationException("不支持该Shape schemaVersion。");
            var bindingPath=AssetDatabase.GetAssetPath(binding);
            var paths=new[]{bindingPath,AssetDatabase.GetAssetPath(d)}.Distinct().ToArray();var backup=Backup(paths);
            CharacterWorkspace w=null;
            try
            {
                w=ScriptableObject.CreateInstance<CharacterAuthoringAsset>();w.name=binding.name+" Authoring";w.rootId=binding.rootId;w.schemaVersion=1;
                // Preserve both original assets and their MonoScripts/local IDs.
                // The new workspace is a subasset, not a replacement of either.
                AssetDatabase.AddObjectToAsset(w,binding);
                var source=new MeshSource{rendererId=binding.rendererId};w.sources.Add(source);
                var region=new RegionSelection{regionId=d.regionId,name=binding.Bone.name,boneId=binding.boneId,revision=binding.regionRevision,hurt=JsonUtility.FromJson<HurtMetadata>(JsonUtility.ToJson(binding.hurt))};
                region.meshSelections.Add(new MeshSelection{sourceId=source.sourceId,mesh=d.sourceMesh,topology=d.topology,triangles=(int[])d.triangles.Clone()});w.regions.Add(region);
                var set=new ShapeSet{setId=d.setId,profile=JsonUtility.FromJson<OutputProfile>(JsonUtility.ToJson(binding.profile))};set.proxies.Add(binding);w.sets.Add(set);
                new SharedTargetsStep().Apply(w);w.schemaVersion=FoundationSchema;
                bool validBaseline=d.schemaVersion==2&&d.sourceMesh==binding.Renderer.sharedMesh&&d.topology==CapsuleGeometry.Topology(d.sourceMesh)&&d.contentSignature==CapsuleGeometry.ContentSignature(d.sourceMesh)&&!d.needsRefit&&!d.selectionPending;
                if(validBaseline)
                {
                    binding.posePoints=WorkspaceOperations.Points(w,region);binding.poseSignature=WorkspaceOperations.PoseSignature(w,region);
                    d.contentSignature=WorkspaceOperations.Signature(w,region);
                }
                else d.needsRefit=true; // Never invent a fitted baseline or change shape/selection.
                EditorUtility.SetDirty(w);EditorUtility.SetDirty(binding);EditorUtility.SetDirty(d);
                AuthoringPersistence.SaveAssets(w);
                return new MigrationResult{workspace=w,changed=true,backupDirectory=backup};
            }
            catch(Exception e){if(w)Object.DestroyImmediate(w,true);Rollback(paths,backup);throw new InvalidOperationException("Shape迁移失败，已恢复原资产；备份："+backup,e);}
        }
    }
}
