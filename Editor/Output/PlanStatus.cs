using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ColliderForge
{
    public enum PlanAction { Create, Update, Keep, Replace, Delete, Skip }
    public enum SyncStatus { Draft, Synced, Modified, ExternallyModified, Conflict, Missing }
    public enum ValidationStatus { Valid, BindingInvalid, TopologyInvalid, UnsupportedTransform, EmptySelection, NeedsRefit, LayerMissing, MatrixInvalid, GroupInvalid }
    public sealed class PlanIssue
    {
        public readonly ValidationStatus status;
        public readonly string message;
        public readonly bool error;
        public PlanIssue(ValidationStatus status,string message,bool error=true){this.status=status;this.message=message;this.error=error;}
        public override string ToString() => (error?"错误":"警告")+" · "+status+": "+message;
    }
    public static partial class CapsuleWriter
    {
        // A Rag plan already validates every peer in this target's complete Rig.
        // Reuse it only within this synchronous read-only batch, never across edits.
        public static WritePlan[] PlanMany(IEnumerable<CharacterBinding> bindings)
        {
            var list=bindings.ToArray();var result=new WritePlan[list.Length];
            var rigs=new Dictionary<(CharacterWorkspace,string,string),WritePlan>();
            using var identities=CharacterBinding.ReadIdentityScope();
            for(int i=0;i<list.Length;i++) {
                var b=list[i];
                if(!RagdollOutput.Is(b)){result[i]=Plan(b);continue;}
                var key=(b.workspace,b.targetId??"",b.rootId);
                if(!rigs.TryGetValue(key,out var plan)){plan=Plan(b);rigs.Add(key,plan);}
                result[i]=plan;
            }
            return result;
        }
        internal static CharacterBinding[] DistinctWriteUnits(IEnumerable<CharacterBinding> bindings)
        {
            var rigs=new HashSet<(CharacterWorkspace,string,string)>(); var attacks=new HashSet<(CharacterWorkspace,string,string,string)>();
            return bindings.Where(b=>AttackOutput.Is(b)?attacks.Add((b.workspace,b.targetId??"",b.rootId,b.draft.setId)):!RagdollOutput.Is(b)||rigs.Add((b.workspace,b.targetId??"",b.rootId))).ToArray();
        }
        public static WritePlan Plan(CharacterBinding binding)
        {
            using var context=binding&&binding.workspace?binding.workspace.UseTarget(binding.targetId):null;
            if(AttackOutput.Is(binding))return AttackOutput.Plan(binding); if(MovementHull.Is(binding))return MovementHull.Plan(binding);
            if(RagdollOutput.Is(binding))return RagdollOutput.Plan(binding);
            var core=PlanCore(binding);
            var issues=new List<PlanIssue>();
            var sync=Synchronization(binding);
            void CheckTopology(Mesh current,Mesh expected,string topology) {
                try {if(current!=expected||CapsuleGeometry.Topology(current)!=topology)issues.Add(new PlanIssue(ValidationStatus.TopologyInvalid,"网格拓扑已改变，旧面集合保留。"));}
                catch(Exception e){issues.Add(new PlanIssue(ValidationStatus.TopologyInvalid,e.Message));}
            }
            if(binding&&binding.draft) {
                void CheckTransform(Transform t){if(!t)return;try{CapsuleGeometry.ValidateTransform(t);}catch(Exception e){issues.Add(new PlanIssue(ValidationStatus.UnsupportedTransform,t.name+": "+e.Message));}}
                CheckTransform(binding.Bone);
                if(binding.workspace) {
                    foreach(var source in binding.workspace.sources)if(!source.referenceOnly&&source.Renderer)CheckTransform(source.Renderer.transform);
                    var r=binding.workspace.regions.FirstOrDefault(x=>x.regionId==binding.draft.regionId);
                    if(r!=null) {
                        if(!r.meshSelections.Any(x=>x.triangles.Length>0))issues.Add(new PlanIssue(ValidationStatus.EmptySelection,"区域选区为空。"));
                        foreach(var x in r.meshSelections.Where(x=>x.triangles.Length>0)) {
                            var source=binding.workspace.sources.FirstOrDefault(m=>m.sourceId==x.sourceId);
                            if(source!=null&&!source.referenceOnly&&source.Mesh)CheckTopology(source.Mesh,x.mesh,x.topology);
                        }
                    }
                }else {
                    if(binding.Renderer)CheckTransform(binding.Renderer.transform);
                    if(binding.draft.triangles.Length==0)issues.Add(new PlanIssue(ValidationStatus.EmptySelection,"选区为空。"));
                    if(binding.draft.sourceMesh)CheckTopology(binding.draft.sourceMesh,binding.draft.sourceMesh,binding.draft.topology);
                }
                if(binding.draft.needsRefit)issues.Add(new PlanIssue(ValidationStatus.NeedsRefit,"选区或拟合参数已修改，请重新拟合。"));
                if(binding.draft.selectionPending)issues.Add(new PlanIssue(ValidationStatus.BindingInvalid,"镜像选区待绑定。"));
                try {issues.AddRange(ProjectPhysics.Validate(HurtOutput.Profile(binding).purpose));issues.AddRange(HurtOutput.Issues(binding));}catch(Exception e){issues.Add(new PlanIssue(ValidationStatus.BindingInvalid,e.Message));}
            }
            if(core.action==WriteAction.Invalid&&!issues.Any(i=>i.message==core.message)) {
                // Legacy validators still protect all old invariants; classify their detailed diagnostics.
                var text=core.message;
                var code=text.Contains("拓扑")?ValidationStatus.TopologyInvalid:text.Contains("选区为空")?ValidationStatus.EmptySelection:text.Contains("拟合")||text.Contains("几何已改变")?ValidationStatus.NeedsRefit:text.Contains("缩放")||text.Contains("斜切")?ValidationStatus.UnsupportedTransform:text.Contains("Layer")?ValidationStatus.LayerMissing:ValidationStatus.BindingInvalid;
                if(!issues.Any(i=>i.error&&i.status==code))issues.Add(new PlanIssue(code,text));
            }
            var action=core.action;
            if(issues.Any(i=>i.error))action=WriteAction.Invalid;
            var planned=action==WriteAction.Create?PlanAction.Create:action==WriteAction.Update?PlanAction.Update:action==WriteAction.Replace?PlanAction.Replace:action==WriteAction.Keep?PlanAction.Keep:PlanAction.Skip;
            return new WritePlan(action,core.message,planned,sync,issues.ToArray());
        }
        static SyncStatus Synchronization(CharacterBinding b)
        {
            if(!b||!b.draft)return SyncStatus.Missing;
            if(!b.OutputCollider)return string.IsNullOrEmpty(b.outputId)?SyncStatus.Draft:SyncStatus.Missing;
            if(string.IsNullOrEmpty(b.lastApplied))return SyncStatus.Missing;
            try {
                var diffs=Differences(b);
                bool external=diffs.Any(d=>d.externalChanged),changed=diffs.Any(d=>d.intentChanged)||b.draft.needsRefit||b.draft.selectionPending||MetadataPending(b);
                if(diffs.Any(d=>d.conflict&&d.intentChanged))return SyncStatus.Conflict;
                if(external)return SyncStatus.ExternallyModified;
                return changed?SyncStatus.Modified:SyncStatus.Synced;
            }catch{return SyncStatus.Missing;}
        }
    }
}
