using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ColliderForge
{
    public enum LeaveChoice { Save, Discard, Cancel }
    // A checkpoint covers authoring objects only. No global Undo rollback, scene
    // reload, asset reimport, or unrelated dirty-state clearing is used here.
    public sealed class AuthoringEditSession : IDisposable
    {
        sealed class Entry { public Object asset;public string json;public bool dirty; }
        sealed class Ledger
        {
            public CharacterBinding binding;
            public string outputId,outputNodeToken,lastApplied,appliedAdapter,inheritedBindingId,keptIntent,detachedGroupId,detachedGroupAdapter,detachedBindingId,detachedGroupToken;
            public string[] orphanIds,ownedOutputComponents,keptFields,detachedComponents;
            public List<ReplacementReference> replacements;
            public Ledger(CharacterBinding b){binding=b;outputId=b.outputId;outputNodeToken=b.outputNodeToken;lastApplied=b.lastApplied;appliedAdapter=b.appliedAdapter;inheritedBindingId=b.inheritedBindingId;orphanIds=(string[])b.orphanIds.Clone();ownedOutputComponents=(string[])b.ownedOutputComponents.Clone();keptFields=(string[])b.keptFields.Clone();keptIntent=b.keptIntent;detachedGroupId=b.detachedGroupId;detachedGroupAdapter=b.detachedGroupAdapter;detachedBindingId=b.detachedBindingId;detachedGroupToken=b.detachedGroupToken;detachedComponents=(string[])b.detachedComponents.Clone();replacements=b.replacementReferences.Select(r=>new ReplacementReference{ownerId=r.ownerId,propertyPath=r.propertyPath,description=r.description,replacementId=r.replacementId}).ToList();}
            public void Restore(){if(!binding)return;binding.outputId=outputId;binding.outputNodeToken=outputNodeToken;binding.lastApplied=lastApplied;binding.appliedAdapter=appliedAdapter;binding.inheritedBindingId=inheritedBindingId;binding.orphanIds=orphanIds;binding.ownedOutputComponents=ownedOutputComponents;binding.keptFields=keptFields;binding.keptIntent=keptIntent;binding.detachedGroupId=detachedGroupId;binding.detachedGroupAdapter=detachedGroupAdapter;binding.detachedBindingId=detachedBindingId;binding.detachedGroupToken=detachedGroupToken;binding.detachedComponents=detachedComponents;binding.replacementReferences=replacements;}
        }
        static readonly HashSet<AuthoringEditSession> sessions=new HashSet<AuthoringEditSession>();
        static int batchDepth;
        readonly CharacterWorkspace workspace;
        Entry[] checkpoint=Array.Empty<Entry>();
        string appliedStamp,acknowledged="";
        public AuthoringEditSession(CharacterWorkspace workspace){this.workspace=workspace;CaptureCheckpoint();sessions.Add(this);}
        public void Dispose()=>sessions.Remove(this);
        public static void DestroyOrRetain(Object asset)
        {
            // Retaining detached authoring subassets preserves their local IDs for
            // discard/Undo. They are not traversed as active proxies or outputs.
            var owners=sessions.Where(s=>s.checkpoint.Any(e=>e.asset==asset)).ToArray();
            if(owners.Length>0){foreach(var owner in owners){if(!owner.workspace.retiredAuthoringAssets.Contains(asset))owner.workspace.retiredAuthoringAssets.Add((ScriptableObject)asset);EditorUtility.SetDirty(owner.workspace);}return;}
            Undo.DestroyObjectImmediate(asset);
        }
        string AppliedStamp()=>string.Join("|",workspace.AllBindings.Concat(workspace.detachedOutputBindings).Distinct().OrderBy(b=>b.bindingId).Select(b=>b.bindingId+":"+b.lastApplied+":"+string.Join(",",b.orphanIds)+":"+b.detachedGroupId+":"+string.Join(",",b.detachedComponents)+":"+string.Join(",",b.replacementReferences.Select(r=>r.ownerId+"/"+r.propertyPath+"/"+r.replacementId))));
        public void ObserveApplied() { } // Kept for callers; never infer a commit from ledger mutations.
        public static void Applied(CharacterWorkspace workspace){if(!workspace)return;if(batchDepth==0)foreach(var session in sessions.Where(s=>s.workspace&&s.workspace==workspace).ToArray())session.CaptureCheckpoint();}
        public static void BeginBatch()=>batchDepth++;
        public static void EndBatch(bool success,IEnumerable<CharacterWorkspace> workspaces){batchDepth--;if(success&&batchDepth==0)foreach(var workspace in workspaces.Where(w=>w).Distinct())Applied(workspace);}
        public void CaptureCheckpoint()
        {
            checkpoint=AuthoringPersistence.Assets(workspace).Select(o=>new Entry{asset=o,json=EditorJsonUtility.ToJson(o),dirty=EditorUtility.IsDirty(o)}).ToArray();
            appliedStamp=AppliedStamp();acknowledged="";
        }
        string Fingerprint()=>string.Join("\n",AuthoringPersistence.Assets(workspace).OrderBy(o=>o.GetEntityId().ToString()).Select(o=>o.GetEntityId()+":"+EditorJsonUtility.ToJson(o)))+"\n"+workspace.activeTargetId;
        public bool HasUnappliedPlan {
            get {
                var bindings=workspace.ActiveBindings.Where(b=>b&&b.draft).ToArray();
                if(bindings.Any(b=>b.draft.needsRefit||b.draft.selectionPending))return true;
                // Identical decision, one synchronous identity/rig plan scope; no cache across edits.
                return CapsuleWriter.PlanMany(bindings).Any(p=>p.syncStatus==SyncStatus.Draft||p.syncStatus==SyncStatus.Modified||p.syncStatus==SyncStatus.Conflict);
            }
        }
        public bool NeedsDecision => workspace&&(string.IsNullOrEmpty(acknowledged)||acknowledged!=Fingerprint())&&(AuthoringPersistence.IsDirty(workspace)||HasUnappliedPlan);
        public void Save()
        {
            ObserveApplied();AuthoringPersistence.SaveAll(workspace);
            var activeBindings=workspace.AllBindings.Concat(workspace.detachedOutputBindings).Distinct();var active=activeBindings.Cast<Object>().Concat(activeBindings.Select(b=>(Object)b.draft)).ToArray();
            foreach(var asset in workspace.retiredAuthoringAssets.Where(o=>o&&!active.Contains(o)).ToArray())
            {
                if(sessions.Any(s=>s!=this&&s.checkpoint.Any(e=>e.asset==asset)))throw new InvalidOperationException("另一个工作集窗口仍持有删除检查点；请先处理该窗口后重试全部保存。");
                Undo.RecordObject(workspace,"清理已确认移除的编辑子资产");workspace.retiredAuthoringAssets.Remove(asset);EditorUtility.SetDirty(workspace);Undo.DestroyObjectImmediate(asset);
            }
            AuthoringPersistence.SaveAssets(workspace);CaptureCheckpoint();acknowledged=Fingerprint();
        }
        public void Discard()
        {
            ObserveApplied();
            if(checkpoint.Any(e=>!e.asset))throw new InvalidOperationException("检查点资产已被外部删除，不能安全放弃；请先恢复该资产。操作已取消。");
            var ledgers=workspace.AllBindings.Concat(workspace.detachedOutputBindings).Distinct().Select(b=>new Ledger(b)).ToArray();
            var current=AuthoringPersistence.Assets(workspace);
            Undo.RecordObjects(current,"放弃未应用的工作集编辑");
            foreach(var e in checkpoint)
            {
                // Authoring-only restoration; applied ledger stamps are merged below.
                EditorJsonUtility.FromJsonOverwrite(e.json,e.asset);
                if(e.dirty)EditorUtility.SetDirty(e.asset);else EditorUtility.ClearDirty(e.asset);
            }
            foreach(var ledger in ledgers)
            {
                if(!ledger.binding)continue;
                var before=EditorJsonUtility.ToJson(ledger.binding);ledger.Restore();
                if(before!=EditorJsonUtility.ToJson(ledger.binding))EditorUtility.SetDirty(ledger.binding);
            }
            foreach(var extra in current.Except(checkpoint.Select(e=>e.asset)))
                if((extra is CapsuleDraft||extra is CharacterBinding)&&AssetDatabase.GetAssetPath(extra)==AssetDatabase.GetAssetPath(workspace))Undo.DestroyObjectImmediate(extra);
            workspace.AttachReferences();Undo.FlushUndoRecordObjects();
            acknowledged=Fingerprint();appliedStamp=AppliedStamp();
        }
        public bool Decide(LeaveChoice choice)
        {
            if(choice==LeaveChoice.Cancel)return false;
            if(choice==LeaveChoice.Save)Save();else Discard();return true;
        }
    }
}

