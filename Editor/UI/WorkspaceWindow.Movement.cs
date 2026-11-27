using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
namespace ColliderForge {
public partial class WorkspaceWindow {
    void AddMovementControls(VisualElement parent,CharacterBinding b) {
        parent.Add(new HelpBox("主胶囊使用根空间：身体网格脚底至头顶决定高度；当前躯干选区径向距离的 0.9 分位数决定半径。仅参考来源排除。不使用旋转、X/Z 偏移或左右联动。",HelpBoxMessageType.Info));
        var radius=new FloatField("半径"){name="movement-radius",value=b.draft.shape.radius};var height=new FloatField("高度"){name="movement-height",value=b.draft.shape.height};var offset=new FloatField("Y 偏移"){name="movement-offset",value=b.draft.shape.center.y};
        var hint=new HelpBox("",HelpBoxMessageType.Warning){name="movement-constraint"};hint.style.display=DisplayStyle.None;
        void Edit(){Run(()=>{Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();MovementHull.Edit(b,radius.value,height.value,offset.value,out bool raised);var s=b.draft.shape;radius.SetValueWithoutNotify(s.radius);height.SetValueWithoutNotify(s.height);offset.SetValueWithoutNotify(s.center.y);hint.text=raised?"高度已自动抬高到 2 × 半径 + 0.01。":"";hint.style.display=raised?DisplayStyle.Flex:DisplayStyle.None;Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();SceneView.RepaintAll();});}
        radius.RegisterValueChangedCallback(_=>Edit());height.RegisterValueChangedCallback(_=>Edit());offset.RegisterValueChangedCallback(_=>Edit());parent.Add(radius);parent.Add(height);parent.Add(offset);parent.Add(hint);
        var bad=MovementHull.InvalidScale(b.Root);if(bad){parent.Add(new HelpBox("KCC 缩放不支持："+bad.name,HelpBoxMessageType.Error));parent.Add(new Button(()=>{Selection.activeTransform=bad;EditorGUIUtility.PingObject(bad);}){text="定位缩放节点"});}
    }
    void DrawMovement(CharacterBinding b,Color color,bool edit) {
        var s=b.draft.shape;bool changed=false;
        using(new Handles.DrawingScope(color,b.Root.localToWorldMatrix)){
            EditorGUI.BeginChangeCheck();using(new EditorGUI.DisabledScope(!edit)){
                // These scalar sliders have no X/Z translation or rotation degrees of freedom.
                var center=Handles.Slider(s.center,Vector3.up,HandleUtility.GetHandleSize(b.Root.TransformPoint(s.center))*.08f,Handles.ConeHandleCap,0);s.center=new Vector3(0,center.y,0);
                var edge=Handles.Slider(s.center+Vector3.right*s.radius,Vector3.right,.06f,Handles.CubeHandleCap,0);s.radius=Mathf.Max(.001f,edge.x);
                var top=Handles.Slider(s.center+Vector3.up*s.height*.5f,Vector3.up,.06f,Handles.CubeHandleCap,0);s.height=2*Mathf.Max(.001f,top.y-s.center.y);
            }changed=EditorGUI.EndChangeCheck();
            var shown=MovementHull.Constrain(s.radius,s.height,s.center.y,out bool raised);
            var upper=shown.center+Vector3.up*(shown.height*.5f-shown.radius);var lower=shown.center-Vector3.up*(shown.height*.5f-shown.radius);
            Handles.DrawWireDisc(upper,Vector3.up,shown.radius);Handles.DrawWireDisc(lower,Vector3.up,shown.radius);
            foreach(var side in new[]{Vector3.right,Vector3.forward}){Handles.DrawLine(upper+side*shown.radius,lower+side*shown.radius);Handles.DrawLine(upper-side*shown.radius,lower-side*shown.radius);var normal=Vector3.Cross(side,Vector3.up);Handles.DrawWireArc(upper,normal,side,180,shown.radius);Handles.DrawWireArc(lower,normal,-side,180,shown.radius);}
            if(changed){ApplyShapeHandle(b,shown);if(raised&&status!=null)status.text="高度已自动抬高到 2 × 半径 + 0.01。";}
        }
    }
}
}
