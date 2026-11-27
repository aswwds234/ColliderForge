using System;
using System.Linq;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
namespace ColliderForge {
public static class SafeWriteControls {
    public static void AddRemoval(VisualElement parent,CharacterWorkspace w,ShapeSet set,CharacterBinding b,Action refresh) {
        var message=new Label();message.style.whiteSpace=WhiteSpace.Normal;parent.Add(message);
        foreach(bool clean in new[]{false,true})parent.Add(new Button(()=>{try{WorkspaceOperations.RemoveProxyWithOutputs(w,set,b,clean);refresh();}catch(Exception e){message.text=e.Message;}}){text=clean?"删除代理并显式清理输出（全部目标；共享组整体处理）":"删除代理并保留输出（全部目标；共享组整体解除）"});
    }
    public static void AddDetached(VisualElement parent,CharacterWorkspace w,Action refresh) {
        if(w.detachedOutputBindings.Count==0)return;var fold=new Foldout{text="已删除代理的孤立输出账本",value=false};parent.Add(fold);
        foreach(var b in w.detachedOutputBindings.Where(b=>b))Add(fold,b,refresh);
    }
    public static void Add(VisualElement parent,CharacterBinding b,Action refresh) {
        if(!b)return;
        try{HurtOutputControls.Add(parent,b,refresh);}catch(Exception e){parent.Add(new HelpBox(e.Message,HelpBoxMessageType.Error));}
        var fold=new Foldout{text="安全写入：差异 / 冲突 / 恢复",value=false};parent.Add(fold);
        var message=new Label();message.style.whiteSpace=WhiteSpace.Normal;fold.Add(message);
        Action<Action> run=action=>{try{action();refresh();}catch(Exception e){message.text=e.Message;}};
        if(b.OutputCollider) {
            var plan=CapsuleWriter.Plan(b);
            if(plan.plannedAction==PlanAction.Replace)foreach(var reference in ReplacementReferences.Scan(b.OutputCollider,b)){var label=new Label("Replace 引用："+reference.description);label.style.whiteSpace=WhiteSpace.Normal;fold.Add(label);}
        }
        foreach(var reference in b.replacementReferences){var label=new Label("待显式重连："+reference.description);label.style.whiteSpace=WhiteSpace.Normal;fold.Add(label);}
        if(b.replacementReferences.Count>0){fold.Add(new Button(()=>run(()=>ReplacementReferences.Reconnect(b))){name="reconnect-references",text="把列出的引用改指向新 Collider（可撤销）"});var abandon=new Toggle("明确保留当前用户字段，放弃以上全部待重连记录"){name="abandon-references-confirm"};fold.Add(abandon);fold.Add(new Button(()=>run(()=>ReplacementReferences.Abandon(b,abandon.value))){name="abandon-references",text="仅放弃待重连清单，不修改脚本字段（可撤销）"});}
        if(!string.IsNullOrEmpty(b.detachedGroupId)) {
            fold.Add(new Label("完整孤立组："+b.detachedGroupAdapter));
            var preview=new VisualElement();fold.Add(preview);
            fold.Add(new Button(()=>{preview.Clear();var plan=OutputOwnership.PlanCleanGroup(b);preview.Add(PlanStatusControls.Row(plan));preview.Add(new Label(plan.Details));var clean=new Button(()=>run(()=>OutputOwnership.CleanGroup(b))){name="clean-group",text="确认显式清理整个孤立组（可撤销）"};clean.SetEnabled(plan.CanApply);preview.Add(clean);}){name="plan-clean-group",text="预览整组清理计划"});
        }
        System.Collections.Generic.List<PropertyDifference> differences;
        try{differences=CapsuleWriter.Differences(b);}catch(Exception e){message.text=e.Message;differences=new System.Collections.Generic.List<PropertyDifference>();}
        foreach(var diff in differences) {
            var label=new Label(diff.ToString());label.style.whiteSpace=WhiteSpace.Normal;fold.Add(label);
            if(diff.conflict)foreach(ConflictChoice choice in Enum.GetValues(typeof(ConflictChoice))) {
                var selected=choice;fold.Add(new Button(()=>run(()=>CapsuleWriter.Resolve(b,diff.property,selected))){text=choice==ConflictChoice.KeepExternal?"保留外部字段":choice==ConflictChoice.Overwrite?"覆盖此字段（应用时写入）":"回读此字段到草稿"});
            }
        }
        if(AttackOutput.Is(b)||AttackOutput.HasLedger(b)){fold.Add(new Label("攻击数据按输出集原子写入；解除与清理均作用于完整组。"));if(AttackOutput.HasLedger(b))fold.Add(new Button(()=>run(()=>BindingRecovery.Detach(b))){name="detach-group",text="保留攻击数据并解除整个组绑定"});return;} if(MovementHull.Is(b)){fold.Add(new Button(()=>run(()=>BindingRecovery.Detach(b))){text="解除三参数管理（保留 KCC 与胶囊）"});return;}
        if(RagdollOutput.Is(b)||RagdollOutput.HasLedger(b)){
            if(RagdollOutput.HasLedger(b)){fold.Add(new Button(()=>run(()=>OutputOwnership.DetachGroup(b))){name="detach-group",text="保留全部组件并解除整个 Rig 绑定"});fold.Add(new Button(()=>run(()=>RagdollOutput.DeleteRig(b))){text="显式删除整个受控 Rig（保留骨骼，可撤销）"});}
            else if(string.IsNullOrEmpty(b.detachedGroupId)) {
                var candidates=new System.Collections.Generic.Dictionary<CharacterBinding,Collider>();
                foreach(var peer in RagdollOutput.Bindings(b)){var field=new ObjectField(peer.Bone?peer.Bone.name+" / Collider":"缺失骨骼"){objectType=typeof(Collider),allowSceneObjects=true};field.RegisterValueChangedCallback(e=>candidates[peer]=e.newValue as Collider);fold.Add(field);fold.Add(new Label("接管骨骼上的 Rigidbody / 非根 CharacterJoint："+(peer.Bone?peer.Bone.name:"缺失")));}
                var confirm=new Toggle("明确接管以上 Collider / Rigidbody / CharacterJoint"){name="adopt-confirm"};fold.Add(confirm);fold.Add(new Button(()=>run(()=>OutputOwnership.AdoptRig(b,candidates,confirm.value))){name="adopt-rig",text="建立整个 Rig 的接管基线"});
            }return;
        }
        Collider candidate=null;var output=new ObjectField("明确指定恢复 Collider"){objectType=typeof(Collider),allowSceneObjects=true};output.RegisterValueChangedCallback(e=>candidate=e.newValue as Collider);fold.Add(output);
        fold.Add(new Button(()=>run(()=>BindingRecovery.RecoverOutput(b,candidate))){text="恢复输出绑定（沿用旧基线）"});
        var takeover=new Toggle("明确接管所选用户 Collider"){name="adopt-confirm"};fold.Add(takeover);
        var takeoverBody=new Toggle("同时接管其受击独立 Rigidbody"){name="adopt-body-confirm"};fold.Add(takeoverBody);
        fold.Add(new Button(()=>run(()=>OutputOwnership.AdoptCollider(b,candidate,takeover.value,takeoverBody.value))){name="adopt-collider",text="建立接管基线（已有组件保持原对象）"});
        Transform root=b.Root,bone=b.Bone;SkinnedMeshRenderer renderer=b.Renderer;
        var rf=new ObjectField("恢复根节点"){objectType=typeof(Transform),value=root};rf.RegisterValueChangedCallback(e=>root=e.newValue as Transform);fold.Add(rf);
        var bf=new ObjectField("恢复骨骼"){objectType=typeof(Transform),value=bone};bf.RegisterValueChangedCallback(e=>bone=e.newValue as Transform);fold.Add(bf);
        var mf=new ObjectField("恢复蒙皮网格（旧草稿）"){objectType=typeof(SkinnedMeshRenderer),value=renderer};mf.RegisterValueChangedCallback(e=>renderer=e.newValue as SkinnedMeshRenderer);fold.Add(mf);
        fold.Add(new Button(()=>run(()=>BindingRecovery.RecoverTargets(b,root,bone,renderer))){text="恢复目标并标记待拟合"});
        fold.Add(new Button(()=>run(()=>BindingRecovery.NewIdentity(b))){text="为复制资产建立独立身份（不认领原输出）"});
        fold.Add(new Button(()=>run(()=>BindingRecovery.Detach(b))){text="保留场景对象并解除输出绑定"});
        foreach(var id in b.orphanIds){var c=BindingRecovery.Orphan(b,id);fold.Add(new Label("孤立输出："+(c?c.name:id)));var preview=new VisualElement();fold.Add(preview);fold.Add(new Button(()=>{preview.Clear();var plan=BindingRecovery.PlanCleanOrphan(b,id);preview.Add(PlanStatusControls.Row(plan));preview.Add(new Label(plan.Details));var apply=new Button(()=>run(()=>BindingRecovery.CleanOrphan(b,id))){text="确认显式清理此孤立输出（可撤销）"};apply.SetEnabled(plan.CanApply);preview.Add(apply);}){text="预览显式清理计划"});}
    }
}
}
