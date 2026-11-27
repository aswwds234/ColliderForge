using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace ColliderForge {
public enum BatchOperation { [UnityEngine.InspectorName("预览计划")] Plan, [UnityEngine.InspectorName("检查覆盖")] Coverage, [UnityEngine.InspectorName("刷新姿态快照")] RefreshSnapshots, [UnityEngine.InspectorName("重新拟合未手调形状")] RefitUnadjusted, [UnityEngine.InspectorName("应用输出")] Apply, [UnityEngine.InspectorName("套用模板")] ApplyTemplate, [UnityEngine.InspectorName("迁移受击分组")] MigrateHurtGroups }
public sealed class BatchOptions {
    public BatchOperation operation=BatchOperation.Plan;
    public CharacterTemplate template;
    public bool save=true,allowInstances,allowVariants;
    public float tolerance=.001f;
    public Action<int,int,string> progress;
}
public sealed class BatchEntry {
    public string workspace,path,target,set,proxy,action,sync,validation,message;
    public int points,covered,layerMismatch,groupErrors,unknownPartTags;
    public bool invalid,conflict,noHurt,applied;
    public float Coverage=>points==0?float.NaN:(float)covered/points;
}
public sealed class BatchReport {
    public string createdUtc=DateTime.UtcNow.ToString("O"),operation;
    public int characters,failedCharacters;
    public readonly List<BatchEntry> entries=new List<BatchEntry>();
    public bool HasErrors=>failedCharacters>0||entries.Any(e=>e.invalid||e.conflict);
    public string Summary=>$"角色 {characters} · 失败 {failedCharacters} · Invalid {entries.Count(e=>e.invalid)} · Conflict {entries.Count(e=>e.conflict)} · Layer差异 {entries.Sum(e=>e.layerMismatch)} · 分组错误 {entries.Sum(e=>e.groupErrors)} · 无受击角色 {entries.Where(e=>e.noHurt).Select(e=>e.workspace).Distinct().Count()} · 未知partTag {entries.Sum(e=>e.unknownPartTags)}";
    static string Cell(object v)=>"\""+(Convert.ToString(v,CultureInfo.InvariantCulture)??"").Replace("\"","\"\"")+"\"";
    public string Csv() {
        var s=new StringBuilder("row,workspace,path,target,set,proxy,action,sync,validation,points,covered,coverage,layerMismatch,groupErrors,noHurt,unknownPartTag,applied,message\n");
        void Row(string kind,BatchEntry e)=>s.AppendLine(string.Join(",",new object[]{kind,e.workspace,e.path,e.target,e.set,e.proxy,e.action,e.sync,e.validation,e.points,e.covered,e.points==0?"N/A":e.Coverage.ToString("P3",CultureInfo.InvariantCulture),e.layerMismatch,e.groupErrors,e.noHurt,e.unknownPartTags,e.applied,e.message}.Select(Cell)));
        foreach(var group in entries.GroupBy(e=>(e.workspace,e.target,e.set))) {
            var first=group.First();Row("set-summary",new BatchEntry{workspace=first.workspace,path=first.path,target=first.target,set=first.set,action=string.Join("; ",group.Where(e=>e.proxy!="(空集)").GroupBy(e=>e.action).Select(g=>g.Key+"="+g.Count())),validation=$"Invalid={group.Count(e=>e.invalid)};Conflict={group.Count(e=>e.conflict)}",points=group.Sum(e=>e.points),covered=group.Sum(e=>e.covered),layerMismatch=group.Sum(e=>e.layerMismatch),groupErrors=group.Sum(e=>e.groupErrors),unknownPartTags=group.Sum(e=>e.unknownPartTags),noHurt=group.Any(e=>e.noHurt)});
            foreach(var e in group)Row("proxy",e);
        }
        return s.ToString();
    }
    public void Export(string path) {
        if(string.IsNullOrWhiteSpace(path))throw new ArgumentException("报告路径为空。");
        var full=Path.GetFullPath(path);var project=Path.GetFullPath(".")+Path.DirectorySeparatorChar;
        foreach(var protectedRoot in new[]{"Assets","Packages","ProjectSettings"})if(full.StartsWith(Path.Combine(project,protectedRoot)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("报告须存于项目资产/设置目录之外，避免覆盖用户文件。");
        if(Path.GetExtension(full)!=".csv")throw new InvalidOperationException("报告文件须使用.csv扩展名。");
        Directory.CreateDirectory(Path.GetDirectoryName(full));File.WriteAllText(full,Csv(),new UTF8Encoding(true));
    }
}
public static class Batch {
    public static CharacterWorkspace[] Discover(string folder=null) {
        if(!string.IsNullOrEmpty(folder)&&!AssetDatabase.IsValidFolder(folder))throw new ArgumentException("不存在的工作集目录："+folder);
        return AssetDatabase.FindAssets("t:CharacterWorkspace",string.IsNullOrEmpty(folder)?null:new[]{folder})
            .Concat(AssetDatabase.FindAssets("t:CharacterBinding",string.IsNullOrEmpty(folder)?null:new[]{folder}))
            .Select(AssetDatabase.GUIDToAssetPath).Distinct().SelectMany(AssetDatabase.LoadAllAssetsAtPath).OfType<CharacterWorkspace>().Distinct()
            .OrderBy(AssetDatabase.GetAssetPath,StringComparer.Ordinal).ThenBy(w=>w.workspaceId,StringComparer.Ordinal).ToArray();
    }
    public static bool IsHandAdjusted(CapsuleDraft d) {
        if(!d.fitted.IsValid)return false;
        var a=d.shape;var b=d.fitted;
        return a.kind!=b.kind||!a.center.Equals(b.center)||!a.rotation.Equals(b.rotation)||
            (a.kind==ShapeKind.Box?!a.size.Equals(b.size):a.radius!=b.radius||a.kind==ShapeKind.Capsule&&a.height!=b.height);
    }
    static bool Mutates(BatchOperation op)=>op!=BatchOperation.Plan&&op!=BatchOperation.Coverage;
    static string Key(CharacterWorkspace w)=>w.name+" ["+CharacterBinding.Id(w)+"]";
    static IEnumerable<string> Targets(CharacterWorkspace w)=>w.targets.Count==0?new[]{""}:w.targets.Select(t=>t.targetId);
    static BatchEntry Entry(CharacterWorkspace w,string target,ShapeSet set,CharacterBinding b=null)=>new BatchEntry{workspace=Key(w),path=AssetDatabase.GetAssetPath(w),target=target,set=set==null?"(无输出集)":set.name+" ["+set.setId+"]",proxy=b&&b.draft?b.name+" ["+b.draft.proxyId+"]":"(空集)",action="Skip",sync="Missing",validation="Valid"};
    static WritePlan Plan(CharacterBinding b)=>CapsuleWriter.Plan(b);
    public static BatchReport Run(IEnumerable<CharacterWorkspace> workspaces,BatchOptions options=null) {
        options??=new BatchOptions();if(options.tolerance<0||float.IsNaN(options.tolerance)||float.IsInfinity(options.tolerance))throw new ArgumentOutOfRangeException(nameof(options.tolerance));
        var list=workspaces.Where(w=>w).Distinct().ToArray();var report=new BatchReport{operation=options.operation.ToString(),characters=list.Length};
        for(int i=0;i<list.Length;i++) {
            var w=list[i];int start=report.entries.Count;
            try {options.progress?.Invoke(i,list.Length,AssetDatabase.GetAssetPath(w));RunCharacter(w,options,report);}
            catch(Exception e) {
                report.failedCharacters++;
                // Always retain every target/set, even if loading its identity failed.
                foreach(var target in Targets(w))foreach(var set in w.sets.Count==0?new ShapeSet[]{null}:w.sets.ToArray()) {
                    foreach(var proxy in set==null||set.proxies.Count==0?new CharacterBinding[]{null}:set.proxies.ToArray()){var row=Entry(w,target,set,proxy);row.invalid=true;row.validation="BindingInvalid";row.message=e.GetType().Name+": "+e.Message;report.entries.Add(row);}
                }
                foreach(var row in report.entries.Skip(start)){row.applied=false;}
            }
        }
        return report;
    }
    static void RunCharacter(CharacterWorkspace w,BatchOptions o,BatchReport report) {
        bool changes=Mutates(o.operation);
        if(o.operation==BatchOperation.MigrateHurtGroups&&w.schemaVersion==AuthoringMigration.CurrentSchema)changes=false;
        if(o.operation==BatchOperation.Apply&&o.save) {
            // Plan before recording anything: registering then reverting an empty
            // transaction would still discard the user's existing Redo branch.
            var plan=Run(new[]{w},new BatchOptions{operation=BatchOperation.Plan,allowInstances=o.allowInstances,allowVariants=o.allowVariants,tolerance=o.tolerance});
            changes=plan.entries.Any(e=>!e.invalid&&!e.conflict&&(e.action=="Create"||e.action=="Update"));
        }
        if(changes&&o.save)PersistentBatchUndo.Run(w,"ColliderForge 批量 "+o.operation+" · "+w.name,()=>RunCharacterCore(w,o,report));
        else RunCharacterCore(w,o,report,!changes);
    }
    static void RunCharacterCore(CharacterWorkspace w,BatchOptions o,BatchReport report,bool noChange=false) {
        bool writes=Mutates(o.operation)&&!noChange;
        if(o.operation==BatchOperation.MigrateHurtGroups&&!o.save)throw new InvalidOperationException("迁移需要备份并保存，请启用保存。");
        if(writes&&!o.save&&Targets(w).Any(id=>{using var scope=w.UseTarget(id);return !w.Root||EditorUtility.IsPersistent(w.Root);}))throw new InvalidOperationException("不保存模式仅适用于已加载目标；避免卸载时丢失编辑。\n请启用保存。");
        using var loaded=new BatchTargetScope(w,Mutates(o.operation)&&o.save);
        using var saveOwner=writes?PrefabLedgerPersistence.ForWorkspace(w):null;
        var assets=AuthoringPersistence.Assets(w);var json=assets.Select(EditorJsonUtility.ToJson).ToArray();var dirty=assets.Select(EditorUtility.IsDirty).ToArray();
        var flags=w.AllBindings.Select(b=>(b,b.instanceWriteConfirmed,b.variantWriteConfirmed)).ToArray();
        var paths=AuthoringPersistence.AssetPaths(w).Concat(loaded.paths).Distinct().ToArray();
        var bytes=writes&&o.save?paths.ToDictionary(p=>p,File.ReadAllBytes):null;bool completed=false;
        try {
            foreach(var b in w.AllBindings){if(o.allowInstances)b.instanceWriteConfirmed=true;if(o.allowVariants)b.variantWriteConfirmed=true;}
            Action execute=()=> {
                if(o.operation==BatchOperation.MigrateHurtGroups) {
                    if(w.schemaVersion<AuthoringMigration.CurrentSchema)foreach(var b in w.AllBindings.Where(b=>HurtOutput.Profile(b).purpose==OutputPurpose.HurtBox))AuthoringTargets.ValidateWrite(b);
                    var migrated=AuthoringMigration.Upgrade(w,true,AuthoringMigration.CurrentSchema);
                    Collect(w,o,report,"迁移："+(migrated.changed?migrated.backupDirectory:"已经是当前版本；未改动"));return;
                }
                // Shared authoring is edited exactly once, on the saved active target.
                if(w.targets.Count>0&&w.CurrentTarget==null)throw new InvalidOperationException("活动目标身份失效；请显式恢复。");
                using(var target=w.UseTarget(w.activeTargetId)) {
                    if(o.operation==BatchOperation.RefreshSnapshots) {
                        foreach(var source in w.sources)WorkspaceOperations.Snapshot(source,w.Root);
                        WorkspaceOperations.RefreshReferencePose(w);
                    }
                    if(o.operation==BatchOperation.RefitUnadjusted)foreach(var b in w.ActiveBindings)if(b&&b.draft&&!AttackOutput.Is(b)&&!IsHandAdjusted(b.draft))WorkspaceOperations.Refit(b);
                    if(o.operation==BatchOperation.ApplyTemplate) {
                        if(!o.template)throw new InvalidOperationException("请选择模板。");
                        var generated=TemplateOperations.Generate(w,o.template,false);
                        foreach(var entry in generated.entries.Where(x=>x.status!=GenerationStatus.Success)) {
                            var row=Entry(w,w.activeTargetId,null);row.proxy=entry.regionId??entry.key;row.invalid=entry.status==GenerationStatus.UnmappedBone||entry.status==GenerationStatus.EmptySelection;row.validation=entry.status.ToString();row.message=entry.message;report.entries.Add(row);
                        }
                    }
                }
                int collectStart=report.entries.Count;
                var collectOptions=noChange&&o.operation==BatchOperation.Apply?new BatchOptions{operation=BatchOperation.Plan,tolerance=o.tolerance}:o;
                Collect(w,collectOptions,report,null);
                if(noChange&&o.operation==BatchOperation.Apply&&report.entries.Skip(collectStart).Any(e=>!e.invalid&&!e.conflict&&(e.action=="Create"||e.action=="Update")))throw new InvalidOperationException("只读预检后计划发生改变；未写入，请重新运行批量操作。");
                if(writes&&o.save) {
                    using var refresh=PrefabLedgerPersistence.ForWorkspace(w);
                    if(o.operation==BatchOperation.Apply)foreach(var id in Targets(w))using(w.UseTarget(id))if(w.Root.gameObject.scene.isDirty)AuthoringPersistence.SaveAll(w);
                    AuthoringPersistence.SaveAssets(w);
                }
            };
            if(writes)AuthoringTransaction.Run(w,"ColliderForge批量 "+o.operation,()=>{execute();return true;});else execute();completed=true;
        } catch {
            if(bytes!=null)foreach(var pair in bytes)if(!File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)){File.WriteAllBytes(pair.Key,pair.Value);AssetDatabase.ImportAsset(pair.Key,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);}
            throw;
        } finally {
            foreach(var flag in flags)if(flag.b){flag.b.instanceWriteConfirmed=flag.instanceWriteConfirmed;flag.b.variantWriteConfirmed=flag.variantWriteConfirmed;}
            if(!writes||!completed)for(int i=0;i<assets.Length;i++)if(assets[i]) {if(EditorJsonUtility.ToJson(assets[i])!=json[i])EditorJsonUtility.FromJsonOverwrite(json[i],assets[i]);if(dirty[i])EditorUtility.SetDirty(assets[i]);else EditorUtility.ClearDirty(assets[i]);}
            w.AttachReferences();
        }
    }
    static void Collect(CharacterWorkspace w,BatchOptions o,BatchReport report,string note) {
        foreach(var target in Targets(w).ToArray())using(w.UseTarget(target)) {
            bool noHurt=!w.Root.GetComponentsInChildren<Runtime.HurtRegion>(true).Any();
            var groupErrors=new HashSet<string>();
            var plans=new Dictionary<CharacterBinding,WritePlan>();var pending=new List<(CharacterBinding binding,BatchEntry row)>();var metrics=new List<(CharacterBinding binding,ShapeSet set,BatchEntry row)>();
            using(var identities=CharacterBinding.ReadIdentityScope()) {
            foreach(var set in w.sets.Count==0?new ShapeSet[]{null}:w.sets.ToArray()) {
                if(set==null||set.proxies.Count==0) {var empty=Entry(w,target,set);empty.noHurt=noHurt;empty.message=note??"输出集为空；覆盖率N/A。";if(set!=null){var issues=HurtOutput.ValidateSet(w,set).ToArray();empty.validation=string.Join(";",issues.Select(i=>i.status));empty.message+="\n"+string.Join("\n",issues.Select(i=>i.ToString()));}report.entries.Add(empty);continue;}
                foreach(var prototype in set.proxies) {
                    CharacterBinding b=null;var row=Entry(w,target,set);row.noHurt=noHurt;report.entries.Add(row);
                    try {
                        b=w.ForTarget(prototype);if(!b||!b.draft)throw new InvalidOperationException("目标缺少精确代理映射。");row.proxy=b.name+" ["+b.draft.proxyId+"]";metrics.Add((b,set,row));
                        WritePlan p;if(RagdollOutput.Is(b)&&plans.Keys.FirstOrDefault(x=>RagdollOutput.Is(x)) is CharacterBinding rig)p=plans[rig];else p=Plan(b);plans[b]=p;
                        row.action=p.plannedAction.ToString();row.sync=p.syncStatus.ToString();row.validation=string.Join(";",p.validationStatuses);row.invalid=p.action==WriteAction.Invalid||p.issues.Any(x=>x.error);row.conflict=p.action==WriteAction.Conflict||p.syncStatus==SyncStatus.Conflict;row.message=p.Details;
                        if(note!=null)row.message+="\n"+note;
                        if(AttackOutput.Is(b)){row.groupErrors=p.issues.Any(x=>x.status==ValidationStatus.GroupInvalid&&x.error)?1:0;row.message+="\n覆盖 N/A：手摆攻击数据，不依赖网格选区。";if(o.operation==BatchOperation.Apply&&!row.invalid&&!row.conflict&&p.CanApply)pending.Add((b,row));continue;}
                        var c=b.OutputCollider;
                        if(c&&(set.profile.purpose==OutputPurpose.HurtBox||set.profile.purpose==OutputPurpose.Ragdoll||set.profile.purpose==OutputPurpose.Generic&&set.profile.configureNative)) {
                            int layer=ColliderForgeProjectSettings.instance.Resolve(set.profile.purpose==OutputPurpose.HurtBox?PhysicsLayerKey.EntityPrecise:set.profile.purpose==OutputPurpose.Ragdoll?PhysicsLayerKey.Ragdoll:set.profile.layerKey);
                            if(c.gameObject.layer!=layer)row.layerMismatch=1;
                        }
                        if(set.profile.purpose==OutputPurpose.HurtBox) {
                            var tag=HurtOutput.Metadata(b).partTag;var actual=c?c.GetComponent<Runtime.HurtRegion>():null;
                            row.unknownPartTags=(!string.IsNullOrEmpty(tag)&&!ColliderForgeProjectSettings.instance.partTags.Contains(tag)||actual&&!string.IsNullOrEmpty(actual.partTag)&&!ColliderForgeProjectSettings.instance.partTags.Contains(actual.partTag))?1:0;
                            row.groupErrors=p.issues.Any(x=>x.status==ValidationStatus.GroupInvalid&&x.error)&&groupErrors.Add(HurtOutput.TargetMetadata(b).ownerId)?1:0;
                            if(actual&&actual.group&&(actual.indexInGroup<0||actual.indexInGroup>=actual.group.regions.Length||actual.group.regions[actual.indexInGroup]!=actual)){row.groupErrors++;row.invalid=true;row.message+="\nGroupInvalid：indexInGroup与数组不一致。";}
                        }
                        try {
                            var points=WorkspaceOperations.Points(w,w.regions.Single(r=>r.regionId==b.draft.regionId));
                            if(MovementHull.Is(b))points=points.Select(pnt=>b.Root.InverseTransformPoint(b.Bone.TransformPoint(pnt))).ToArray();
                            var basis=MovementHull.Is(b)?b.Root:b.Bone;var shape=NativeShapeGeometry.World(basis,b.draft.shape);
                            row.points=points.Length;row.covered=points.Count(pnt=>CapsuleGeometry.Contains(shape,basis.TransformPoint(pnt),o.tolerance));
                        }catch(Exception ex){row.message+="\n覆盖不可用："+ex.Message;}
                        if(o.operation==BatchOperation.RefitUnadjusted&&IsHandAdjusted(b.draft))row.message+="\n保留手调代理；未重拟合。";
                        if(o.operation==BatchOperation.Apply&&!row.invalid&&!row.conflict&&(p.action==WriteAction.Create||p.action==WriteAction.Update||p.action==WriteAction.Keep))pending.Add((b,row));
                    }catch(Exception e){row.invalid=true;row.validation="BindingInvalid";row.message=e.Message;}
                }
            }
            }
            if(o.operation==BatchOperation.Apply) {
                var units=CapsuleWriter.DistinctWriteUnits(pending.Select(x=>x.binding));
                foreach(var b in units){var current=Plan(b);if(current.action!=WriteAction.Create&&current.action!=WriteAction.Update&&current.action!=WriteAction.Keep)throw new InvalidOperationException("计划在应用前改变："+current.Details);CapsuleWriter.Apply(b);}
                foreach(var item in pending)item.row.applied=true;
                // Keep the reviewed pre-write actions, but report the actual final
                // physical state after all safe writes in this target succeeded.
                noHurt=!w.Root.GetComponentsInChildren<Runtime.HurtRegion>(true).Any();
                foreach(var row in report.entries.Where(e=>e.workspace==Key(w)&&e.target==target))row.noHurt=noHurt;
                var finalGroups=new HashSet<string>();
                using(var identities=CharacterBinding.ReadIdentityScope())foreach(var m in metrics) {
                    try { var c=m.binding.OutputCollider;m.row.layerMismatch=0;m.row.groupErrors=0;
                    var purpose=m.set.profile.purpose;if(purpose==OutputPurpose.AttackHitBox){m.row.groupErrors=Plan(m.binding).issues.Any(x=>x.status==ValidationStatus.GroupInvalid&&x.error)?1:0;continue;}
                    if(c&&(purpose==OutputPurpose.HurtBox||purpose==OutputPurpose.Ragdoll||purpose==OutputPurpose.Generic&&m.set.profile.configureNative)) {
                        var key=purpose==OutputPurpose.HurtBox?PhysicsLayerKey.EntityPrecise:purpose==OutputPurpose.Ragdoll?PhysicsLayerKey.Ragdoll:m.set.profile.layerKey;
                        m.row.layerMismatch=c.gameObject.layer==ColliderForgeProjectSettings.instance.Resolve(key)?0:1;
                    }
                    if(purpose==OutputPurpose.HurtBox) {
                        var owner=HurtOutput.TargetMetadata(m.binding).ownerId;
                        if(HurtOutput.Issues(m.binding).Any(x=>x.error&&x.status==ValidationStatus.GroupInvalid)&&finalGroups.Add(owner))m.row.groupErrors=1;
                        var h=c?c.GetComponent<Runtime.HurtRegion>():null;
                        if(h&&h.group&&(h.indexInGroup<0||h.indexInGroup>=h.group.regions.Length||h.group.regions[h.indexInGroup]!=h))m.row.groupErrors++;
                    } }catch(Exception e){m.row.invalid=true;m.row.groupErrors++;m.row.message+="\n应用后校验："+e.Message;}
                }
            }
        }
    }
    // Public -executeMethod entry. No saving, fitting, binding or migration.
    public static void ValidateAll() {
        int code=2;var args=Environment.GetCommandLineArgs();
        string Arg(string key,string fallback){int i=Array.IndexOf(args,key);return i<0?fallback:i+1<args.Length?args[i+1]:throw new ArgumentException(key+"缺少值");}
        string output="Logs/ColliderForge-validation.csv";
        try {
            output=Arg("-colliderForgeReport",output);
            var asset=Arg("-colliderForgeWorkspace",null);var list=string.IsNullOrEmpty(asset)?Discover(Arg("-colliderForgeFolder",null)):AssetDatabase.LoadAllAssetsAtPath(asset).OfType<CharacterWorkspace>().ToArray();var report=Run(list);
            if(list.Length==0){report.failedCharacters=1;report.entries.Add(new BatchEntry{workspace="(未发现工作集)",action="Skip",invalid=true,validation="BindingInvalid",message="目录中没有工作集，不能证明校验成功。"});}
            report.Export(output);code=report.HasErrors?1:0;Debug.Log("ColliderForge.ValidateAll "+report.Summary+" · "+Path.GetFullPath(output));
        }catch(Exception e){var failure=new BatchReport{operation="ValidateAll",failedCharacters=1};failure.entries.Add(new BatchEntry{workspace="(命令行错误)",action="Skip",invalid=true,validation="BindingInvalid",message=e.Message});try{failure.Export(output);}catch{failure.Export("Logs/ColliderForge-validation-error.csv");}Debug.LogError("ColliderForge.ValidateAll: "+e.Message);}
        EditorApplication.Exit(code);
    }
}
}







