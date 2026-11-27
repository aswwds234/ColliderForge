using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace ColliderForge {
/// <summary>Native Undo for saved batch transactions, including unloaded files.
/// Guard/native/guard records form one user operation. No global Undo clearing.
/// Journals survive domain reload; the native stack itself is session-local.</summary>
[InitializeOnLoad]
public static class PersistentBatchUndo {
    [Serializable] sealed class Journal {
        public string label; public string[] paths; public string[] targets;
        public string[] sceneHandles;
        public string[] beforeHashes,afterHashes;
        public string beforeMemoryHash,afterMemoryHash;
        public bool applied=true;
    }
    [Serializable] sealed class Memory { public Item[] items; }
    [Serializable] sealed class Item {public string id,json;}
    static bool restoring;
    // Kept closed until native Edit-menu Undo/Redo is safe. The journal
    // implementation remains available for repair, not as a user opt-in.
    static readonly bool SavedMutationEnabled=true;
    sealed class Request {public PersistentUndoMarker marker;public bool redo;public string stack;}
    static Request pending;
    public static bool IsPending=>pending!=null||restoring;
    public static string LastError { get; private set; }
    // Fault injection at the actual write boundary; never needed by callers.
    internal static Action<int> BeforeWrite;
    internal static Action BeforeJournalSave;
    static PersistentBatchUndo(){Undo.undoRedoEvent+=OnUndoRedo;}
    static bool IsScene(string p)=>p.EndsWith(".unity",StringComparison.OrdinalIgnoreCase);
    static bool IsPrefab(string p)=>p.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase);
    static string Snapshot(string folder,int index,bool after)=>Path.Combine(folder,(after?"after-":"before-")+index+".bin");
    static string Hash(byte[] data){using var sha=SHA256.Create();return Convert.ToBase64String(sha.ComputeHash(data));}
    static Journal Read(string folder) {
        var j=JsonUtility.FromJson<Journal>(File.ReadAllText(Path.Combine(folder,"journal.json")));
        if(j==null||j.paths==null||j.beforeHashes==null||j.afterHashes==null||j.paths.Length!=j.beforeHashes.Length||j.paths.Length!=j.afterHashes.Length)throw new IOException("持久撤销日志结构失效。");
        for(int i=0;i<j.paths.Length;i++)if(Hash(File.ReadAllBytes(Snapshot(folder,i,false)))!=j.beforeHashes[i]||Hash(File.ReadAllBytes(Snapshot(folder,i,true)))!=j.afterHashes[i])throw new IOException("持久撤销快照损坏，未恢复："+j.paths[i]);
        if(Hash(File.ReadAllBytes(Path.Combine(folder,"before-memory.json")))!=j.beforeMemoryHash||Hash(File.ReadAllBytes(Path.Combine(folder,"after-memory.json")))!=j.afterMemoryHash)throw new IOException("持久撤销内存快照损坏，未恢复。");
        return j;
    }
    static void Save(string folder,Journal j) {
        BeforeJournalSave?.Invoke();var path=Path.Combine(folder,"journal.json");var staging=Path.Combine(folder,"journal-"+Guid.NewGuid().ToString("N")+".tmp");
        try{File.WriteAllText(staging,JsonUtility.ToJson(j,true));if(File.Exists(path))File.Replace(staging,path,null);else File.Move(staging,path);}
        finally{if(File.Exists(staging))File.Delete(staging);}
    }
    static string StackSignature() {
        Undo.FlushUndoRecordObjects();var undo=new List<string>();var redo=new List<string>();
        var method=typeof(Undo).GetMethod("GetRecords",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic,null,new[]{typeof(List<string>),typeof(List<string>)},null);
        if(method==null)throw new NotSupportedException("当前Unity缺少Undo栈边界校验接口。");method.Invoke(null,new object[]{undo,redo});
        return string.Join("\n",undo)+"\n--REDO--\n"+string.Join("\n",redo);
    }
    static Memory Capture(CharacterWorkspace w)=>new Memory{items=AuthoringPersistence.Assets(w).Select(o=>new Item{id=CharacterBinding.Id(o),json=EditorJsonUtility.ToJson(o)}).ToArray()};
    static void RestoreAuthoring(Memory memory) {
        foreach(var item in memory.items){var obj=CharacterBinding.Resolve<Object>(item.id);if(!obj)throw new InvalidOperationException("原生撤销缺少Authoring子资产："+item.id);EditorJsonUtility.FromJsonOverwrite(item.json,obj);EditorUtility.ClearDirty(obj);}
        foreach(var item in memory.items)if(CharacterBinding.Resolve<Object>(item.id) is CharacterWorkspace w)w.AttachReferences();
    }
    static Scene[] LoadedScenes(string path)=>Enumerable.Range(0,SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Where(s=>s.path==path&&s.isLoaded).ToArray();
    static Transform[] Contents(string path)=>Resources.FindObjectsOfTypeAll<Transform>().Where(t=>t&&!EditorUtility.IsPersistent(t)&&!t.parent&&t.gameObject.scene.path==path).ToArray();
    static void Preflight(string[] paths) {
        var stage=PrefabStageUtility.GetCurrentPrefabStage();
        foreach(var p in paths) {
            AuthoringPersistence.RequireWritable(p);
            if(p.EndsWith(".meta",StringComparison.OrdinalIgnoreCase))continue;
            if(LoadedScenes(p).Any(s=>s.isDirty)||Contents(p).Any(t=>t.gameObject.scene.isDirty)||stage!=null&&stage.assetPath==p&&stage.scene.isDirty)
                throw new InvalidOperationException("目标含未保存编辑，持久撤销未覆盖："+p);
            if(!IsScene(p)&&AssetDatabase.LoadAllAssetsAtPath(p).Any(EditorUtility.IsDirty))throw new InvalidOperationException("Authoring/目标资产含未保存编辑，持久撤销未覆盖："+p);
        }
    }
    public static void Run(CharacterWorkspace workspace,string label,Action action) {
        if(!SavedMutationEnabled)throw new NotSupportedException("当前版本无法安全撤销已保存的批量修改；本次操作已取消，文件未修改。请改用单角色编辑与明确保存。只读计划与无变化应用仍可使用。");
        if(IsPending)throw new InvalidOperationException("持久撤销正在处理，请等待本次Editor更新完成。");StackSignature();
        var targets=(workspace.targets.Count>0?workspace.targets.Select(t=>t.rootId):new[]{workspace.rootId}).Select(BatchTargetScope.PathFor).Distinct().ToArray();
        var files=AuthoringPersistence.AssetPaths(workspace).Concat(targets).Distinct().OrderBy(p=>p,StringComparer.Ordinal).ToArray();
        var paths=files.SelectMany(p=>new[]{p,p+".meta"}).ToArray();
        Preflight(paths);
        using var creations=new SavedCreationScope();
        using var route=PersistentUndoRoute.Enter();
        var before=paths.Select(File.ReadAllBytes).ToArray();
        var contexts=new Contexts(targets);var memory=Capture(workspace);
        var folder=Path.GetFullPath("Library/ColliderForgeUndo/"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        label+=" ["+Path.GetFileName(folder).Substring(0,8)+"]";
        var journal=new Journal{label=label,paths=paths,targets=targets,sceneHandles=targets.Select(p=>Contents(p).Select(t=>t.gameObject.scene.handle.ToString()).Concat(LoadedScenes(p).Select(s=>s.handle.ToString())).FirstOrDefault()).ToArray()};
        journal.beforeHashes=before.Select(Hash).ToArray();
        for(int i=0;i<paths.Length;i++)File.WriteAllBytes(Snapshot(folder,i,false),before[i]);
        File.WriteAllText(Path.Combine(folder,"before-memory.json"),JsonUtility.ToJson(memory));
        var marker=ScriptableObject.CreateInstance<PersistentUndoMarker>();marker.hideFlags=HideFlags.HideAndDontSave;marker.name=label;marker.journal=folder;
        Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName(label);Undo.RegisterCompleteObjectUndo(marker,label);marker.phase=1;Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int actionGroup=Undo.GetCurrentGroup();
        Undo.RegisterCompleteObjectUndo(marker,label);marker.phase=2;
        try {
            action();Undo.FlushUndoRecordObjects();
            var after=paths.Select(File.ReadAllBytes).ToArray();
            bool changed=before.Where((bytes,i)=>!bytes.SequenceEqual(after[i])).Any();
            if(!changed){creations.RollbackCreated();restoring=true;try{Undo.RevertAllDownToGroup(group);RestoreAuthoring(memory);CleanNativeScenes(journal);}finally{restoring=false;}Object.DestroyImmediate(marker);return;}
            creations.Commit(label);
            for(int i=0;i<paths.Length;i++)File.WriteAllBytes(Snapshot(folder,i,true),after[i]);
            journal.afterHashes=after.Select(Hash).ToArray();
            File.WriteAllText(Path.Combine(folder,"after-memory.json"),JsonUtility.ToJson(Capture(workspace)));
            journal.beforeMemoryHash=Hash(File.ReadAllBytes(Path.Combine(folder,"before-memory.json")));journal.afterMemoryHash=Hash(File.ReadAllBytes(Path.Combine(folder,"after-memory.json")));
            Save(folder,journal);
            Undo.CollapseUndoOperations(actionGroup);Undo.IncrementCurrentGroup();Undo.SetCurrentGroupName(label);Undo.RegisterCompleteObjectUndo(marker,label);marker.phase=3;Undo.FlushUndoRecordObjects();
            LastError=null;
        } catch {
            creations.RollbackCreated();
            restoring=true;try{Undo.FlushUndoRecordObjects();Undo.RevertAllDownToGroup(group);}finally{restoring=false;}
            // The original batch transaction may have already reverted memory;
            // recover the complete pre-operation files, then reload only this scope.
            WriteFiles(paths,before,false);RefreshChangedContexts(journal,before);RestoreAuthoring(memory);CleanNativeScenes(journal);Object.DestroyImmediate(marker);throw;
        } finally {Undo.IncrementCurrentGroup();}
    }
    // The command router calls this before entering Unity's native Undo command.
    // Returns false only for ordinary records, which the caller forwards natively.
    internal static bool TryHandleNativeCommand(bool redo) {
        if(IsPending){LastError="持久撤销正在处理，请等待本次操作完成。";return true;}
        Undo.FlushUndoRecordObjects();var undoNames=new List<string>();var redoNames=new List<string>();
        typeof(Undo).GetMethod("GetRecords",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic,null,new[]{typeof(List<string>),typeof(List<string>)},null).Invoke(null,new object[]{undoNames,redoNames});
        var name=redo?redoNames.FirstOrDefault():undoNames.LastOrDefault();
        var marker=Resources.FindObjectsOfTypeAll<PersistentUndoMarker>().SingleOrDefault(m=>m.name==name);
        if(!marker)return false;
        if(marker.phase!=(redo?0:3)){LastError="持久撤销记录不在完整事务边界，本次命令未执行。";return true;}
        var request=new Request{marker=marker,redo=redo,stack=StackSignature()};pending=request;Execute(request);return true;
    }
    static void OnUndoRedo(in UndoRedoInfo info) {
        if(restoring)return;
        foreach(var marker in Resources.FindObjectsOfTypeAll<PersistentUndoMarker>()) {
            if(info.undoName!=marker.name)continue;
            if(info.isRedo?marker.phase!=1:marker.phase!=2)continue;
            // Same-direction native Undo is ignored from inside its callback.
            // Immediately put the cursor back OUTSIDE the guard, and queue the
            // whole three-record traversal for the next editor update instead.
            // A second shortcut in this gap still hits only the outer guard.
            restoring=true;
            try {
                if(info.isRedo)Undo.PerformUndo();else Undo.PerformRedo();
                if(pending!=null){LastError="持久撤销正在处理，重复请求已合并。";return;}
                var request=new Request{marker=marker,redo=info.isRedo,stack=StackSignature()};
                pending=request;EditorApplication.delayCall+=()=>Execute(request);
            }catch(Exception e){LastError="持久撤销请求未执行："+e.Message;Debug.LogWarning(LastError);}
            finally{restoring=false;}
        }
    }
    static void Execute(Request request) {
        if(pending!=request)return;pending=null;
        var marker=request.marker;if(!marker)return;
        Journal j=null;bool traversed=false;restoring=true;
        try {
                if(StackSignature()!=request.stack)throw new InvalidOperationException("等待期间Undo历史已改变；已取消请求，未撤销新编辑。");
                j=Read(marker.journal);
                if(j.applied==request.redo||marker.phase!=(request.redo?0:3))throw new InvalidOperationException("持久撤销边界改变，未操作。");
                Preflight(j.paths);
                for(int i=0;i<j.paths.Length;i++)if(!File.ReadAllBytes(j.paths[i]).SequenceEqual(File.ReadAllBytes(Snapshot(marker.journal,i,j.applied))))
                    throw new InvalidOperationException("磁盘文件已被外部修改，未覆盖："+j.paths[i]);
                var desired=j.paths.Select((p,i)=>File.ReadAllBytes(Snapshot(marker.journal,i,!j.applied))).ToArray();
                // The outer marker has not touched a single production object.
                // Preflight is complete before entering the native character group.
                WriteFiles(j.paths,desired,true,j.paths.Select((p,i)=>File.ReadAllBytes(Snapshot(marker.journal,i,j.applied))).ToArray(),()=>{
                    if(request.redo){Undo.PerformRedo();Undo.PerformRedo();Undo.PerformRedo();}else{Undo.PerformUndo();Undo.PerformUndo();Undo.PerformUndo();}traversed=true;
                    if(marker.phase!=(request.redo?3:0))throw new InvalidOperationException("原生Undo组边界失效。");
                });
                RefreshChangedContexts(j,desired);
                RestoreAuthoring(JsonUtility.FromJson<Memory>(File.ReadAllText(Path.Combine(marker.journal,j.applied?"before-memory.json":"after-memory.json"))));
                CleanNativeScenes(j);
                var committed=JsonUtility.FromJson<Journal>(JsonUtility.ToJson(j));committed.applied=!j.applied;Save(marker.journal,committed);LastError=null;
        } catch(Exception e) {
                LastError="ColliderForge 持久撤销/重做未完成："+e.Message;
                // Only the marker has changed. Restore the native cursor too, so
                // the next Ctrl+Z retries this same operation, never an older one.
                if(traversed) {
                    try {
                    if(request.redo){Undo.PerformUndo();Undo.PerformUndo();Undo.PerformUndo();}else{Undo.PerformRedo();Undo.PerformRedo();Undo.PerformRedo();}
                    var originalFiles=j.paths.Select((p,i)=>File.ReadAllBytes(Snapshot(marker.journal,i,j.applied))).ToArray();
                    WriteFiles(j.paths,originalFiles,false);RefreshChangedContexts(j,originalFiles);
                    RestoreAuthoring(JsonUtility.FromJson<Memory>(File.ReadAllText(Path.Combine(marker.journal,j.applied?"after-memory.json":"before-memory.json"))));CleanNativeScenes(j);
                    } catch(Exception compensation) {
                        LastError+="；恢复未完成："+compensation.Message+"。完整快照："+marker.journal;
                        Debug.LogError(LastError);
                        throw;
                    }
                }
                LastError+="；当前编辑保留。";
                Debug.LogWarning(LastError);
        } finally{restoring=false;}
    }
    static void CleanNativeScenes(Journal j) {
        var clear=typeof(EditorSceneManager).GetMethod("ClearSceneDirtiness",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
        foreach(var p in j.targets)foreach(var scene in LoadedScenes(p).Concat(Contents(p).Select(t=>t.gameObject.scene)).Distinct())clear.Invoke(null,new object[]{scene});
    }
    static void RefreshChangedContexts(Journal j,byte[][] expectedFiles) {
        using var suspend=PrefabLedgerPersistence.SuspendRefresh();
        var contexts=new Contexts(j.targets);
        try {
            // Native Undo already restores the authoring objects and their asset
            // membership. Reimporting that same file here can invalidate restored
            // subassets and the user's older native records on those objects.
            foreach(var p in j.paths.Where(IsPrefab)) {
                var stage=PrefabStageUtility.GetCurrentPrefabStage();int index=Array.IndexOf(j.targets,p);
                if(stage!=null&&stage.assetPath==p&&index>=0&&stage.scene.handle.ToString()==j.sceneHandles[index]) {
                    // expectedFiles comes from the explicitly selected journal side,
                    // whose snapshot hashes were verified before native traversal.
                    // WriteFiles' locks have now been released; validate again before
                    // this public Editor API save, then verify the resulting bytes.
                    var expected=expectedFiles[Array.IndexOf(j.paths,p)];
                    if(!File.ReadAllBytes(p).SequenceEqual(expected))throw new IOException("PrefabStage保存前磁盘已改变，未覆盖："+p);
                    using var scope=ScopedAuthoringSave.Enter(new[]{p});
                    PrefabUtility.SaveAsPrefabAsset(stage.prefabContentsRoot,p,out bool saved);
                    if(!saved||!File.ReadAllBytes(p).SequenceEqual(expected))throw new IOException("PrefabStage原生恢复与事务期望快照不一致："+p);
                } else AssetDatabase.ImportAsset(p,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
            }
            for(int i=0;i<j.targets.Length;i++)foreach(var scene in LoadedScenes(j.targets[i]))if(scene.handle.ToString()!=j.sceneHandles[i]) {
                var reload=typeof(EditorSceneManager).GetMethod("ReloadScene",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
                if(!(bool)reload.Invoke(null,new object[]{scene}))throw new InvalidOperationException("目标重载失败："+j.targets[i]);
            }
        } finally{contexts.RestoreSelection();}
    }
    static void WriteFiles(string[] paths,byte[][] desired,bool inject,byte[][] expected=null,Action beforeWrite=null) {
        var streams=new List<FileStream>();var written=new List<int>();byte[][] original=null;
        try {
            // Acquire EVERY file first. A denied/locked/deleted file cannot cause
            // a partial multi-file restore. Meta files are checked but never edited.
            foreach(var p in paths)streams.Add(new FileStream(p,FileMode.Open,FileAccess.ReadWrite,FileShare.Read));
            original=streams.Select(s=>{s.Position=0;var b=new byte[s.Length];int n=0;while(n<b.Length)n+=s.Read(b,n,b.Length-n);return b;}).ToArray();
            if(expected!=null)for(int i=0;i<paths.Length;i++)if(!original[i].SequenceEqual(expected[i]))throw new IOException("取得全部写锁后文件已改变，未覆盖："+paths[i]);
            beforeWrite?.Invoke();
            for(int i=0;i<paths.Length;i++) {
                if(original[i].SequenceEqual(desired[i]))continue;
                if(paths[i].EndsWith(".meta",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("目标GUID/meta改变，拒绝恢复："+paths[i]);
                if(inject)BeforeWrite?.Invoke(i);
                written.Add(i);
                streams[i].Position=0;streams[i].Write(desired[i],0,desired[i].Length);streams[i].SetLength(desired[i].Length);streams[i].Flush(true);
            }
        } catch {
            if(original!=null)foreach(int i in written){streams[i].Position=0;streams[i].Write(original[i],0,original[i].Length);streams[i].SetLength(original[i].Length);streams[i].Flush(true);}
            throw;
        } finally{foreach(var stream in streams)stream.Dispose();}
    }
    sealed class Contexts {
        public readonly string[] scenes,prefabs;public readonly string stage;
        public readonly Scene active=SceneManager.GetActiveScene();public readonly string activePath=SceneManager.GetActiveScene().path;
        public readonly Object[] selection=Selection.objects;public readonly string[] selected=Selection.objects.Select(CharacterBinding.Id).ToArray();
        public Contexts(string[] targets) {
            var current=PrefabStageUtility.GetCurrentPrefabStage();stage=current!=null&&targets.Contains(current.assetPath)?current.assetPath:null;
            scenes=targets.Where(p=>IsScene(p)&&LoadedScenes(p).Length>0).ToArray();prefabs=targets.Where(p=>IsPrefab(p)&&p!=stage&&Contents(p).Length>0).ToArray();
        }
        public void RestoreSelection() {
            if(active.IsValid()&&active.isLoaded)SceneManager.SetActiveScene(active);
            else if(!string.IsNullOrEmpty(activePath)){var current=SceneManager.GetSceneByPath(activePath);if(current.IsValid()&&current.isLoaded)SceneManager.SetActiveScene(current);}
            Selection.objects=selection.Select((o,i)=>o?o:CharacterBinding.Resolve<Object>(selected[i])).Where(o=>o).ToArray();
        }
    }
    static void RestoreMemory(string[] files,Contexts contexts) {
        using var suspend=PrefabLedgerPersistence.SuspendRefresh();
        try {
            foreach(var p in contexts.prefabs)foreach(var t in Contents(p))PrefabUtility.UnloadPrefabContents(t.gameObject);
            foreach(var p in contexts.scenes)foreach(var s in LoadedScenes(p))EditorSceneManager.CloseScene(s,true);
            // Refresh targets before authoring. The last import rehydrates every
            // subasset, including newly added/removed drafts and detached ledgers.
            foreach(var p in files.OrderBy(p=>IsScene(p)||IsPrefab(p)?0:1))AssetDatabase.ImportAsset(p,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
            foreach(var p in contexts.scenes)EditorSceneManager.OpenScene(p,OpenSceneMode.Additive);
            foreach(var p in contexts.prefabs)PrefabUtility.LoadPrefabContents(p);
            if(contexts.stage!=null) {
                var stage=PrefabStageUtility.GetCurrentPrefabStage();
                var reload=typeof(PrefabStage).GetMethod("ReloadStage",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                if(reload==null)throw new NotSupportedException("当前Unity未提供PrefabStage重载接口。");reload.Invoke(stage,null);
            }
            foreach(var p in files.Where(p=>!IsScene(p)&&!IsPrefab(p)))foreach(var w in AssetDatabase.LoadAllAssetsAtPath(p).OfType<CharacterWorkspace>())w.AttachReferences();
        } finally{contexts.RestoreSelection();}
    }
}
}
