using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace ColliderForge {
// Display-only geometry. CharacterJoint limits describe the connected frame's
// rotation; the child's reference vector sweeps the opposite signed angles.
public static class RagdollLimitGeometry {
    public readonly struct Arc {
        public readonly Vector3 normal, reference, start;
        public readonly float sweep;
        public Vector3 End => Quaternion.AngleAxis(sweep, normal) * start;
        public Arc(Vector3 normal, Vector3 reference, float from, float to) {
            this.normal=normal.normalized;this.reference=reference.normalized;
            start=Quaternion.AngleAxis(from,this.normal)*this.reference;sweep=to-from;
        }
    }
    public static void Build(Vector3 axis,Vector3 swing,bool flipped,TemplateRagdollBone limits,out Arc twist,out Arc swing1,out Arc swing2) {
        // Flipping changes the joint frame, not the anatomical zero-pose vectors.
        var zeroAxis=flipped?-axis:axis;var zeroSwing=flipped?-swing:swing;
        twist=new Arc(axis,zeroSwing,-limits.twistHigh,-limits.twistLow);
        swing1=new Arc(swing,zeroAxis,-limits.swing1,limits.swing1);
        swing2=new Arc(Vector3.Cross(axis,swing),zeroAxis,-limits.swing2,limits.swing2);
    }
}
public partial class WorkspaceWindow {
    ResolvedRagdollBone selectedRagdoll;
    bool ragdollPanelExpanded;
    void AddRagdollControls(VisualElement parent) {
        var fold=new Foldout{text="布娃娃：骨骼图 / 质量 / 隔离测试",name="ragdoll-panel",value=ragdollPanelExpanded};fold.RegisterValueChangedCallback(e=>ragdollPanelExpanded=e.newValue);parent.Add(fold);
        if(workspace.ragdollBones.Count==0)fold.Add(new HelpBox("先应用 Humanoid 或 Generic 模板，或添加骨骼；根默认 Hips。",HelpBoxMessageType.Info));
        var add=new ObjectField("添加物理骨骼"){objectType=typeof(Transform),allowSceneObjects=true,name="rag-add-bone"};fold.Add(add);
        add.RegisterValueChangedCallback(e=>Run(()=>{var bone=e.newValue as Transform;if(!bone||!bone.IsChildOf(workspace.Root)||workspace.ragdollBones.Any(n=>RagdollGraph.Bone(workspace,n)==bone))throw new InvalidOperationException("请选择角色内未登记骨骼。");WorkspaceOperations.Edit(workspace,"添加物理骨骼");var n=new ResolvedRagdollBone{boneId=workspace.ReferenceId(bone),rule=new TemplateRagdollBone{boneKey=bone.name,regionKey=bone.name,massFraction=1,needsConfirmation=true}};workspace.ragdollBones.Add(n);RagdollGraph.SetEnabled(workspace,n,true);CreateGUI();}));
        void Float(string label,string name,float value,Action<float> change){var f=new FloatField(label){name=name,value=value};f.RegisterValueChangedCallback(e=>Run(()=>{WorkspaceOperations.Edit(workspace,label);change(e.newValue);}));fold.Add(f);}
        Float("总质量 kg","rag-total-mass",workspace.ragdoll.totalMass,v=>workspace.ragdoll.totalMass=v);Float("最小质量警告 kg","rag-min-mass",workspace.ragdoll.minimumMass,v=>workspace.ragdoll.minimumMass=v);
        var mass=new EnumField("质量分配",workspace.ragdoll.massMode){name="rag-mass-mode"};mass.RegisterValueChangedCallback(e=>{WorkspaceOperations.Edit(workspace,"质量方式");workspace.ragdoll.massMode=(RagdollMassMode)e.newValue;});fold.Add(mass);
        var iterations=new IntegerField("位置求解迭代"){value=workspace.ragdoll.solverIterations,name="rag-solver"};iterations.RegisterValueChangedCallback(e=>{WorkspaceOperations.Edit(workspace,"求解精度");workspace.ragdoll.solverIterations=e.newValue;});fold.Add(iterations);
        var velocityIterations=new IntegerField("速度求解迭代"){value=workspace.ragdoll.solverVelocityIterations,name="rag-solver-velocity"};velocityIterations.RegisterValueChangedCallback(e=>{WorkspaceOperations.Edit(workspace,"求解精度");workspace.ragdoll.solverVelocityIterations=e.newValue;});fold.Add(velocityIterations);
        var always=new Toggle("动画态 Collider 一直启用"){name="rag-always",value=workspace.ragdoll.alwaysEnableColliders};always.RegisterValueChangedCallback(e=>{WorkspaceOperations.Edit(workspace,"动画态Collider");workspace.ragdoll.alwaysEnableColliders=e.newValue;});fold.Add(always);
        fold.Add(new HelpBox("默认：70 kg、动画态刚体运动学、Collider 禁用、相邻碰撞关闭。部位初值来自模板；全覆盖质量之和须等于总质量。图改变后先删除旧 Rig，再重新生成。",HelpBoxMessageType.Info));
        var tree=new ScrollView{ name="rag-bone-tree"};tree.style.maxHeight=420;fold.Add(tree);var visited=new HashSet<ResolvedRagdollBone>();
        void Row(ResolvedRagdollBone n,int depth){if(!visited.Add(n))return;var row=new VisualElement();row.style.flexDirection=FlexDirection.Row;row.style.marginLeft=depth*16;var check=new Toggle(n.rule.boneKey){name="rag-select-"+n.rule.boneKey,value=n.enabled};check.style.flexGrow=1;check.style.minWidth=200;var textLabel=check.Q<Label>();if(textLabel!=null){textLabel.style.minWidth=150;textLabel.style.flexShrink=0;}check.RegisterValueChangedCallback(e=>Run(()=>{RagdollGraph.SetEnabled(workspace,n,e.newValue);CreateGUI();}));row.Add(check);row.Add(new Button(()=>{selectedRagdoll=n;CreateGUI();SceneView.RepaintAll();}){text="编辑",name="rag-edit-"+n.rule.boneKey});tree.Add(row);foreach(var child in workspace.ragdollBones.Where(x=>x.parentBoneId==n.boneId))Row(child,depth+1);}
        foreach(var n in workspace.ragdollBones.Where(n=>string.IsNullOrEmpty(n.parentBoneId)||!workspace.ragdollBones.Any(p=>p.boneId==n.parentBoneId)))Row(n,0);foreach(var n in workspace.ragdollBones)Row(n,0);
        if(selectedRagdoll!=null&&workspace.ragdollBones.Contains(selectedRagdoll)){
            var n=selectedRagdoll;fold.Add(new Label("当前骨骼："+n.rule.boneKey));var parentBone=new ObjectField("连接已选上级"){objectType=typeof(Transform),value=workspace.ResolveReference<Transform>(n.parentBoneId),name="rag-parent"};Transform pending=parentBone.value as Transform;parentBone.RegisterValueChangedCallback(e=>pending=e.newValue as Transform);fold.Add(parentBone);var confirm=new Toggle("明确确认跨分支连接"){name="rag-cross-confirm"};fold.Add(confirm);
            fold.Add(new HelpBox("青色：CharacterJoint 限制轴；黄色：摆动轴。肘膝使用横向单向屈伸轴，骨长方向为摆动参考；其余部位限制轴沿骨长。翻转轴会反转允许屈伸方向。扇形是单轴截面；联合摆动可离开该平面。",HelpBoxMessageType.Info));
            var selectedBinding=workspace.ActiveBindings.FirstOrDefault(p=>RagdollOutput.Is(p)&&RagdollGraph.Node(p)==n);
            if(selectedBinding){var child=new ObjectField("关节参考子骨骼"){objectType=typeof(Transform),allowSceneObjects=true,name="rag-reference-child",value=workspace.ResolveReference<Transform>(selectedBinding.draft.referenceChildId)};child.RegisterValueChangedCallback(e=>Run(()=>{var value=e.newValue as Transform;if(value&&value.parent!=selectedBinding.Bone)throw new InvalidOperationException("请选择直接子骨骼。");WorkspaceOperations.Edit(workspace,"关节参考子骨骼");Undo.RecordObject(selectedBinding.draft,"关节参考子骨骼");selectedBinding.draft.referenceChildId=value?workspace.ReferenceId(value):"";EditorUtility.SetDirty(selectedBinding.draft);SceneView.RepaintAll();}));fold.Add(child);}
            Button(fold,"应用连接",()=>{RagdollGraph.SetParent(workspace,n,pending,confirm.value);CreateGUI();});Button(fold,"指定为根（无 Joint）",()=>{RagdollGraph.SetRoot(workspace,n);CreateGUI();});
            var m=new FloatField("覆盖质量 kg（0=自动）"){name="rag-bone-mass",value=n.massOverride};m.RegisterValueChangedCallback(e=>{WorkspaceOperations.Edit(workspace,"单骨质量");n.massOverride=e.newValue;});fold.Add(m);
            void Limit(string label,string id,float value,float low,float high,Action<float> set){var s=new Slider(label,low,high){value=value,showInputField=true,name=id};s.RegisterValueChangedCallback(e=>{WorkspaceOperations.Edit(workspace,"关节角度");set(e.newValue);SceneView.RepaintAll();});fold.Add(s);}
            Limit("扭转下限 °","rag-low",n.rule.twistLow,-177,0,v=>n.rule.twistLow=v);Limit("扭转上限 °","rag-high",n.rule.twistHigh,0,177,v=>n.rule.twistHigh=v);Limit("摆动 1 °","rag-swing1",n.rule.swing1,0,177,v=>n.rule.swing1=v);Limit("摆动 2 °","rag-swing2",n.rule.swing2,0,177,v=>n.rule.swing2=v);
            Button(fold,"翻转轴",()=>{WorkspaceOperations.Edit(workspace,"翻转关节轴");n.flipAxis=!n.flipAxis;SceneView.RepaintAll();});
            if(n.rule.needsConfirmation){var c=new Toggle("已检查 Generic 轴与 ±20° / 30° 初值"){name="rag-confirm",value=n.confirmed};c.RegisterValueChangedCallback(e=>{WorkspaceOperations.Edit(workspace,"确认Generic");n.confirmed=e.newValue;});fold.Add(c);}
        }
        Button(fold,"同步骨骼图与 Ragdoll 代理",()=>{RagdollGraph.Generate(workspace);CreateGUI();});
        Float("5 秒最大速度阈值 m/s","rag-speed",workspace.ragdoll.maxSpeed,v=>workspace.ragdoll.maxSpeed=v);
        var report=new Label{name="rag-preview-report"};report.style.whiteSpace=WhiteSpace.Normal;fold.Add(report);
        foreach(var preset in (RagdollPreset[])Enum.GetValues(typeof(RagdollPreset))){var captured=preset;fold.Add(new Button(()=>Run(()=>{var b=workspace.ActiveBindings.FirstOrDefault(RagdollOutput.Is);report.text=RagdollPreview.Run(b?RagdollOutput.Rig(b):null,captured,workspace.ragdoll.maxSpeed).ToString();})){text=preset==RagdollPreset.FlatGround?"隔离：平地倒地":preset==RagdollPreset.SideImpact?"隔离：侧向冲击":"隔离：斜坡",name="rag-preview-"+preset});}
        ProjectPhysicsWindow.AddGuide(fold);
    }
    void DrawRagdollAxes() {
        if(selectedRagdoll==null||!workspace.ragdollBones.Contains(selectedRagdoll)||Event.current.type!=EventType.Repaint)return;
        var b=workspace.ActiveBindings.FirstOrDefault(p=>RagdollOutput.Is(p)&&RagdollGraph.Node(p)==selectedRagdoll);if(!b)return;RagdollGraph.Axes(b,out var axis,out var swing);var pos=b.Bone.position;axis=b.Bone.TransformDirection(axis);swing=b.Bone.TransformDirection(swing);float size=HandleUtility.GetHandleSize(pos)*.9f;var previousDepth=Handles.zTest;var previousColor=Handles.color;Handles.zTest=UnityEngine.Rendering.CompareFunction.Always;
        Handles.color=Color.cyan;Handles.ArrowHandleCap(0,pos,Quaternion.LookRotation(axis),size,EventType.Repaint);Handles.color=Color.yellow;Handles.ArrowHandleCap(0,pos,Quaternion.LookRotation(swing),size,EventType.Repaint);
        try{var r=selectedRagdoll.rule;RagdollLimitGeometry.Build(axis,swing,selectedRagdoll.flipAxis,r,out var twist,out var swing1,out var swing2);Handles.color=new Color(0,1,1,.35f);Handles.DrawSolidArc(pos,twist.normal,twist.start,twist.sweep,size);Handles.color=new Color(1,1,0,.3f);Handles.DrawSolidArc(pos,swing1.normal,swing1.start,swing1.sweep,size*.85f);Handles.color=new Color(1,.4f,0,.3f);Handles.DrawSolidArc(pos,swing2.normal,swing2.start,swing2.sweep,size*.7f);Handles.Label(pos,"Twist "+r.twistLow+".."+r.twistHigh+" / Swing "+r.swing1+", "+r.swing2);}finally{Handles.zTest=previousDepth;Handles.color=previousColor;}
    }
}
}
