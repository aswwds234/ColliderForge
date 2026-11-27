using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
namespace ColliderForge {
public sealed partial class WorkspaceWindow {
    void AddAttackControls(VisualElement parent,CharacterBinding b) {
        if(b.draft.fitted.IsValid)parent.Add(new HelpBox("此代理来自网格拟合，不能直接改作攻击数据。请新增 AttackHitBox 输出集，再为骨骼/武器区域新增手摆代理；原拟合代理保留。",HelpBoxMessageType.Error));
        var panel=new Foldout{text="攻击 HitBox · 手摆纯数据",value=true,name="attack-data-panel"};parent.Add(panel);
        panel.Add(new HelpBox("骨骼或武器节点挂点；无需网格选区。局部形状仅供项目 Overlap 查询，不生成 Collider，不管理攻击时序。",HelpBoxMessageType.Info));
        panel.Add(new Label("挂点："+(b.Bone?b.Bone.name:"失效")+" · "+b.boneId));
        var group=new TextField("attackGroupId"){value=b.draft.attackGroupId,isDelayed=true,name="attack-group-id"};group.RegisterValueChangedCallback(e=>{Undo.RecordObject(b.draft,"攻击分组");b.draft.attackGroupId=e.newValue;EditorUtility.SetDirty(b.draft);});panel.Add(group);
        var kind=new EnumField("手摆形状",b.draft.shape.kind){name="attack-shape-kind"};kind.RegisterValueChangedCallback(e=>Run(()=>{AttackOutput.ChangeKind(b,(ShapeKind)e.newValue);CreateGUI();}));panel.Add(kind);
        AddManualShapeControls(panel,b);
        SafeWriteControls.AddRemoval(panel,workspace,Set,b,CreateGUI);
    }
}
}
