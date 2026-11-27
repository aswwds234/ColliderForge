using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace ColliderForge {
internal static class PlanDiagnostics {
    internal static ValidationStatus Classify(string text)=>text.Contains("缩放")||text.Contains("斜切")?ValidationStatus.UnsupportedTransform:text.Contains("拓扑")?ValidationStatus.TopologyInvalid:text.Contains("拟合")||text.Contains("参考姿态")?ValidationStatus.NeedsRefit:text.Contains("选区为空")?ValidationStatus.EmptySelection:text.Contains("attackGroupId")?ValidationStatus.GroupInvalid:ValidationStatus.BindingInvalid;
    internal static List<PlanIssue> Collect(IEnumerable<CharacterBinding> bindings) {
        var issues=new List<PlanIssue>();
        void Check(ValidationStatus status,Action action){try{action();}catch(Exception e){issues.Add(new PlanIssue(status,e.Message));}}
        foreach(var b in bindings) {
            if(!b||!b.draft){issues.Add(new PlanIssue(ValidationStatus.BindingInvalid,"草稿或绑定丢失。"));continue;}
            if(b.Bone)Check(ValidationStatus.UnsupportedTransform,()=>CapsuleGeometry.ValidateTransform(b.Bone));
            if(AttackOutput.Is(b)) {
                if(string.IsNullOrWhiteSpace(b.draft.attackGroupId))issues.Add(new PlanIssue(ValidationStatus.GroupInvalid,"attackGroupId 不能为空。"));
                if(!b.draft.shape.IsValid)issues.Add(new PlanIssue(ValidationStatus.BindingInvalid,"攻击形状尺寸或位姿无效。"));
                continue;
            }
            if(b.draft.needsRefit)issues.Add(new PlanIssue(ValidationStatus.NeedsRefit,"选区或拟合参数已修改，请重新拟合。"));
            if(b.draft.selectionPending)issues.Add(new PlanIssue(ValidationStatus.BindingInvalid,"镜像选区待绑定。"));
            var region=b.workspace?b.workspace.regions.FirstOrDefault(r=>r.regionId==b.draft.regionId):null;
            if(region!=null) {
                if(!region.meshSelections.Any(s=>s.triangles.Length>0))issues.Add(new PlanIssue(ValidationStatus.EmptySelection,"区域选区为空。"));
                foreach(var selection in region.meshSelections.Where(s=>s.triangles.Length>0)) {
                    var source=b.workspace.sources.FirstOrDefault(s=>s.sourceId==selection.sourceId);
                    if(source==null||source.referenceOnly)continue;
                    Check(ValidationStatus.TopologyInvalid,()=>{if(!source.Mesh||source.Mesh!=selection.mesh||CapsuleGeometry.Topology(source.Mesh)!=selection.topology)throw new InvalidOperationException("网格拓扑改变，旧选区保留。");});
                    if(source.Renderer)Check(ValidationStatus.UnsupportedTransform,()=>CapsuleGeometry.ValidateTransform(source.Renderer.transform));
                }
            }
        }
        return issues.GroupBy(i=>(i.status,i.message,i.error)).Select(g=>g.First()).ToList();
    }
}
}
