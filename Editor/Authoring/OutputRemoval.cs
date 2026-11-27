using System;
using System.Linq;
using UnityEditor;
namespace ColliderForge {
public static partial class WorkspaceOperations {
    // Explicit user choice; ordinary RemoveProxy remains conservative for callers
    // that have not reviewed output disposal. Shared proxy removal covers all targets.
    public static void RemoveProxyWithOutputs(CharacterWorkspace w,ShapeSet set,CharacterBinding binding,bool clean) {
        var peers=w.AllBindings.Where(p=>p.draft==binding.draft).ToArray();
        foreach(var p in peers)AuthoringTargets.ValidateWrite(p);
        bool success=false;AuthoringEditSession.BeginBatch();try{AuthoringTransaction.Run(w,clean?"清理输出并删除共享代理":"保留输出并删除共享代理",()=>{
            foreach(var p in peers)using(w.UseTarget(p.targetId)) {
                if(RagdollOutput.HasLedger(p))OutputOwnership.DetachGroup(p);
                else if(!string.IsNullOrEmpty(p.outputId)||MovementHull.HasLedger(p))BindingRecovery.Detach(p);
                if(clean){if(!string.IsNullOrEmpty(p.detachedGroupId))OutputOwnership.CleanGroup(p);foreach(var id in p.orphanIds.ToArray())BindingRecovery.CleanOrphan(p,id);}
            }
            Edit(w,"删除代理并保留孤立输出账本");var draft=binding.draft;
            set.proxies.RemoveAll(p=>p.draft==draft);foreach(var target in w.targets)target.bindings.RemoveAll(p=>p.draft==draft);
            bool retained=false;
            foreach(var p in peers) {
                if(p.orphanIds.Length>0||!string.IsNullOrEmpty(p.detachedGroupId)||p.replacementReferences.Count>0){if(!w.detachedOutputBindings.Contains(p))w.detachedOutputBindings.Add(p);retained=true;}
                else AuthoringEditSession.DestroyOrRetain(p);
            }
            if(!retained)AuthoringEditSession.DestroyOrRetain(draft);return true;
        });success=true;}finally{AuthoringEditSession.EndBatch(success,new[]{w});}
    }
}
}
