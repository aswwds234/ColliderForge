using System;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
namespace ColliderForge {
public sealed partial class WorkspaceWindow {
    int shapeEditGroup=-1;CharacterBinding shapeEditLinked;
    void EndShapeEdit(){if(shapeEditGroup<0)return;Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(shapeEditGroup);Undo.IncrementCurrentGroup();shapeEditGroup=-1;shapeEditLinked=null;}
    void ApplyShapeHandle(CharacterBinding b,CapsuleShape shape){
        if(shapeEditGroup<0){shapeEditLinked=MirrorOperations.LinkedTarget(b);Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();shapeEditGroup=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("拖动代理与左右联动");}
        try{MirrorOperations.EditShape(b,shape,shapeEditLinked);}catch{Undo.FlushUndoRecordObjects();Undo.RevertAllDownToGroup(shapeEditGroup);shapeEditGroup=-1;shapeEditLinked=null;throw;}
    }
    void AddManualShapeControls(VisualElement parent,CharacterBinding b){
        void Change(Func<CapsuleShape,CapsuleShape> edit){Run(()=>{AuthoringTransaction.Run(workspace,"数值编辑代理",()=>{MirrorOperations.EditShape(b,edit(b.draft.shape),MirrorOperations.LinkedTarget(b));return true;});SceneView.RepaintAll();});
            parent.Q<Vector3Field>("shape-center")?.SetValueWithoutNotify(b.draft.shape.center);parent.Q<Vector3Field>("shape-rotation")?.SetValueWithoutNotify(b.draft.shape.rotation.eulerAngles);parent.Q<Vector3Field>("shape-size")?.SetValueWithoutNotify(b.draft.shape.size);parent.Q<FloatField>("shape-radius")?.SetValueWithoutNotify(b.draft.shape.radius);parent.Q<FloatField>("shape-height")?.SetValueWithoutNotify(b.draft.shape.height);
        }
        var center=new Vector3Field("局部中心"){value=b.draft.shape.center,name="shape-center"};center.RegisterValueChangedCallback(e=>Change(s=>{s.center=e.newValue;return s;}));parent.Add(center);
        if(b.draft.shape.kind!=ShapeKind.Sphere){var rotation=new Vector3Field("局部旋转（欧拉角）"){value=b.draft.shape.rotation.eulerAngles,name="shape-rotation"};rotation.RegisterValueChangedCallback(e=>Change(s=>{s.rotation=Quaternion.Euler(e.newValue);return s;}));parent.Add(rotation);}
        if(b.draft.shape.kind==ShapeKind.Box){var size=new Vector3Field("长宽高"){value=b.draft.shape.size,name="shape-size"};size.RegisterValueChangedCallback(e=>Change(s=>{s.size=Vector3.Max(e.newValue,Vector3.one*.002f);return s;}));parent.Add(size);}
        else{var radius=new FloatField("半径"){value=b.draft.shape.radius,isDelayed=true,name="shape-radius"};radius.RegisterValueChangedCallback(e=>Change(s=>{s.radius=Mathf.Max(.001f,e.newValue);s.height=Mathf.Max(s.height,2*s.radius);return s;}));parent.Add(radius);
            if(b.draft.shape.kind==ShapeKind.Capsule){var height=new FloatField("总高度"){value=b.draft.shape.height,isDelayed=true,name="shape-height"};height.RegisterValueChangedCallback(e=>Change(s=>{s.height=Mathf.Max(2*s.radius,e.newValue);return s;}));parent.Add(height);}}
        parent.Add(new HelpBox("Scene：W 移动 · E 旋转 · R 尺寸（拖动边界）。一次拖动一次撤销；联动只更新形状参数。",HelpBoxMessageType.Info));
    }
    void AddMirrorControls(VisualElement parent){
        var settings=workspace.mirror;var fold=Advanced(parent,"左右镜像 · 配对表与联动");fold.name="mirror-panel";
        void Change(Action action){WorkspaceOperations.Edit(workspace,"镜像设置");action();CreateGUI();}
        var normal=new Vector3Field("镜面法线（角色根空间）"){value=settings.normal,name="mirror-normal"};normal.RegisterValueChangedCallback(e=>Change(()=>settings.normal=e.newValue));fold.Add(normal);
        var offset=new FloatField("镜面偏移"){value=settings.offset,isDelayed=true,name="mirror-offset"};offset.RegisterValueChangedCallback(e=>Change(()=>settings.offset=e.newValue));fold.Add(offset);
        var tolerance=new FloatField("骨骼位置容差（根空间）"){value=settings.positionTolerance,isDelayed=true,name="mirror-position-tolerance"};tolerance.RegisterValueChangedCallback(e=>Change(()=>settings.positionTolerance=Mathf.Max(.00001f,e.newValue)));fold.Add(tolerance);
        var surface=new FloatField("表面匹配容差（根空间）"){value=settings.surfaceTolerance,isDelayed=true,name="mirror-surface-tolerance"};surface.RegisterValueChangedCallback(e=>Change(()=>settings.surfaceTolerance=Mathf.Max(.00001f,e.newValue)));fold.Add(surface);
        var rules=new Foldout{text="可配置名称规则",value=false};fold.Add(rules);
        foreach(var rule in settings.names.ToArray()){
            var row=new VisualElement();rules.Add(row);var left=new TextField("左名称"){value=rule.left,isDelayed=true};left.RegisterValueChangedCallback(e=>Change(()=>rule.left=e.newValue));row.Add(left);
            var right=new TextField("右名称"){value=rule.right,isDelayed=true};right.RegisterValueChangedCallback(e=>Change(()=>rule.right=e.newValue));row.Add(right);
            var position=new EnumField("匹配位置",rule.position);position.RegisterValueChangedCallback(e=>Change(()=>rule.position=(MirrorNamePosition)e.newValue));row.Add(position);
            Button(row,"移除此名称规则",()=>Change(()=>settings.names.Remove(rule)));
        }
        Button(rules,"新增名称规则",()=>Change(()=>settings.names.Add(new MirrorNameRule())));
        System.Collections.Generic.List<MirrorPair> pairs;
        try{pairs=MirrorOperations.Pairs(workspace);}catch(Exception e){fold.Add(new HelpBox(e.Message,HelpBoxMessageType.Error));return;}
        var table=new Foldout{text=$"配对表：{pairs.Count(p=>p.Ready)} / {pairs.Count}，中线与歧义不执行",value=false,name="mirror-pairs"};fold.Add(table);
        foreach(var pair in pairs){
            var row=new VisualElement();table.Add(row);row.Add(new Label((pair.source?pair.source.name:"失效")+" · "+(pair.left?"左":"右")+" · "+pair.method+(pair.Ready?" → "+pair.target.name:" · "+pair.problem)));
            if(!pair.Ready)row.style.borderLeftColor=Color.red;
            var field=new ObjectField("人工指定对侧骨骼"){objectType=typeof(Transform),allowSceneObjects=true,value=pair.target,name="mirror-pair-"+pair.regionId};field.RegisterValueChangedCallback(e=>Run(()=>{MirrorOperations.SetPair(workspace,pair.regionId,e.newValue as Transform,pair.left);CreateGUI();}));row.Add(field);
            var side=new Toggle("此行为左侧"){value=pair.left};side.RegisterValueChangedCallback(e=>Run(()=>{if(!pair.target)throw new InvalidOperationException("请先人工指定对侧。");MirrorOperations.SetPair(workspace,pair.regionId,pair.target,e.newValue);CreateGUI();}));row.Add(side);
            if(settings.overrides.Any(o=>o.regionId==pair.regionId))Button(row,"恢复自动配对",()=>{MirrorOperations.SetPair(workspace,pair.regionId,null,pair.left);CreateGUI();});
        }
        var confirm=new Toggle("已审阅配对表，仅执行唯一有效配对"){name="mirror-confirm"};fold.Add(confirm);
        foreach(bool left in new[]{true,false}){var button=new Button(()=>Run(()=>{int count=MirrorOperations.Apply(workspace,pairs.Where(p=>p.Ready),left);CreateGUI();status.text=$"已镜像 {count} 个代理；未匹配表面项显示选区待绑定。";})){text=left?"全部镜像 左→右":"全部镜像 右→左",name=left?"mirror-left-right":"mirror-right-left"};button.SetEnabled(false);confirm.RegisterValueChangedCallback(e=>button.SetEnabled(e.newValue&&pairs.Any(p=>p.Ready&&p.left==left)));fold.Add(button);}
        var linked=new Toggle("左右联动（先创建对侧代理）"){value=settings.linked,name="mirror-linked"};linked.RegisterValueChangedCallback(e=>Run(()=>{WorkspaceOperations.Edit(workspace,"左右联动");settings.linked=e.newValue;if(settings.linked&&Proxy){try{MirrorOperations.LinkedTarget(Proxy);}catch{settings.linked=false;linked.SetValueWithoutNotify(false);throw;}}}));fold.Add(linked);
    }
}
}
