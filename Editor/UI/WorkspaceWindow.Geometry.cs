using System;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
namespace ColliderForge
{
    public sealed partial class WorkspaceWindow
    {
        int axisPick;
        public static Func<Mesh,bool> ConfirmTemporaryRead;
        static void PrepareSource(Renderer renderer) {
            var mesh=renderer is SkinnedMeshRenderer skin?skin.sharedMesh:renderer?renderer.GetComponent<MeshFilter>()?.sharedMesh:null;
            if(!mesh||mesh.isReadable)return;
            if(!(ConfirmTemporaryRead?.Invoke(mesh)??EditorUtility.DisplayDialog("临时读取不可读网格","临时开启 Read/Write，读取后恢复原导入设置；仅缓存本次编辑数据。也可以取消并在导入设置中直接开启。","临时读取","取消")))throw new OperationCanceledException("已取消读取。");
            MeshReadAccess.Prepare(mesh,true);
        }
        void AddBoneSelectionControls(VisualElement parent,RegionSelection r) {
            void Preview(){foreach(var source in workspace.sources.Where(s=>!s.referenceOnly&&s.Renderer is SkinnedMeshRenderer))WorkspaceOperations.SelectBone(workspace,r,source);SceneView.RepaintAll();}
            var threshold=new Slider("骨骼权重阈值（三顶点平均）",0,1){value=r.weightThreshold,showInputField=true,name="bone-threshold"};
            threshold.RegisterValueChangedCallback(e=>Run(()=>{WorkspaceOperations.Edit(workspace,"骨骼阈值预览");r.weightThreshold=e.newValue;Preview();}));parent.Add(threshold);
            var children=new Toggle("包含子骨骼"){value=r.includeChildren,name="bone-children"};children.RegisterValueChangedCallback(e=>Run(()=>{WorkspaceOperations.Edit(workspace,"包含子骨骼");r.includeChildren=e.newValue;Preview();}));parent.Add(children);
            Transform excluded=null;Field<Transform>(parent,"添加排除骨骼（含后代）",null,v=>excluded=v);
            Button(parent,"加入排除列表",()=>{if(!excluded||!excluded.IsChildOf(workspace.Root))throw new InvalidOperationException("排除骨骼须属于角色。");WorkspaceOperations.Edit(workspace,"排除骨骼");var id=workspace.ReferenceId(excluded);if(!r.excludedBoneIds.Contains(id))r.excludedBoneIds.Add(id);Preview();CreateGUI();});
            foreach(var id in r.excludedBoneIds.ToArray()){var bone=workspace.ResolveReference<Transform>(id);Button(parent,"移除排除："+(bone?bone.name:"丢失"),()=>{WorkspaceOperations.Edit(workspace,"移除排除骨骼");r.excludedBoneIds.Remove(id);Preview();CreateGUI();});}
        }
        void AddSetFitDefaults(VisualElement parent,ShapeSet set) {
            if(set.profile.purpose==OutputPurpose.AttackHitBox){parent.Add(new Label("手摆攻击数据：无需网格选区，不执行拟合或覆盖检查。"));return;} if(set.profile.purpose==OutputPurpose.MovementHull){parent.Add(new Label("主胶囊默认：身体全高度 / 躯干半径 0.9 分位数。"));return;}
            var coverage=new EnumField("集合默认覆盖模式",set.defaultCoverage){name="set-default-coverage"};coverage.RegisterValueChangedCallback(e=>{WorkspaceOperations.Edit(workspace,"集合拟合默认值");set.defaultCoverage=(CoveragePolicy)e.newValue;});parent.Add(coverage);
            var q=new Slider("集合默认分位数",.5f,1){value=set.defaultQuantile,showInputField=true,name="set-default-quantile"};q.RegisterValueChangedCallback(e=>{WorkspaceOperations.Edit(workspace,"集合拟合默认值");set.defaultQuantile=e.newValue;});parent.Add(q);
        }
        void AddAxisControls(VisualElement parent,CharacterBinding b) {
            var d=b.draft;void Change(Action action){Undo.RecordObject(d,"拟合轴");action();d.needsRefit=true;EditorUtility.SetDirty(d);}
            var mode=new EnumField("拟合轴来源",d.axisSource){name="fit-axis-source"};mode.RegisterValueChangedCallback(e=>{Change(()=>d.axisSource=(FitAxisSource)e.newValue);CreateGUI();});parent.Add(mode);
            if(d.axisSource==FitAxisSource.BoneDirection)Field(parent,"指定参考子骨骼",workspace.ResolveReference<Transform>(d.referenceChildId),v=>{if(v&&v.parent!=b.Bone)throw new InvalidOperationException("请选择目标骨骼的直接子骨骼。");WorkspaceOperations.Edit(workspace,"参考子骨骼映射");Change(()=>d.referenceChildId=v?workspace.ReferenceId(v):"");});
            if(d.axisSource==FitAxisSource.Manual){var axis=new Vector3Field("手动轴（骨骼局部）"){value=d.manualAxis,name="manual-fit-axis"};axis.RegisterValueChangedCallback(e=>Change(()=>d.manualAxis=e.newValue));parent.Add(axis);}
            if(d.axisSource==FitAxisSource.TwoPoints){parent.Add(new Label($"A {d.axisPointA} → B {d.axisPointB}（骨骼局部）"));Button(parent,"在场景视图点选两点定轴",()=>{picking=false;axisPick=1;SceneView.RepaintAll();status.text="在模型上点击起点和终点；Esc 取消。";});}
        }
        void AddFitButton(VisualElement parent,CharacterBinding b,bool preserve) {
            string reason=null;try{WorkspaceOperations.Points(workspace,workspace.regions.Single(r=>r.regionId==b.draft.regionId));}catch(Exception e){reason=e.Message;}
            var button=new Button(()=>Run(()=>{WorkspaceOperations.Refit(b,preserve);CreateGUI();})){text=preserve?"拟合此代理（保留兼容调整）":"拟合此代理（重置调整）",name=preserve?"refit-preserve":"refit-reset"};button.SetEnabled(reason==null);button.tooltip=reason??"";parent.Add(button);
            if(reason!=null&&!preserve)parent.Add(new HelpBox("禁止拟合："+reason,HelpBoxMessageType.Warning));
        }
        bool HandleAxisPicking(SceneView view) {
            if(axisPick==0||!Proxy)return false;var ev=Event.current;int control=GUIUtility.GetControlID("CFAxisPick".GetHashCode(),FocusType.Passive);
            if(ev.type==EventType.Layout)HandleUtility.AddDefaultControl(control);
            if(ev.type==EventType.KeyDown&&ev.keyCode==KeyCode.Escape){axisPick=0;ev.Use();return true;}
            if(ev.type!=EventType.MouseDown||ev.button!=0||ev.alt)return true;
            var ray=HandleUtility.GUIPointToWorldRay(ev.mousePosition);float best=float.PositiveInfinity;
            foreach(var source in workspace.sources.Where(s=>!s.referenceOnly)){
                var surface=new SurfaceSelection(WorkspaceOperations.Snapshot(source,Proxy.Bone).Select(Proxy.Bone.TransformPoint).ToArray(),MeshReadAccess.Data(source.Mesh).triangles);
                if(surface.Pick(ray,out float distance)>=0)best=Mathf.Min(best,distance);
            }
            if(float.IsPositiveInfinity(best))return true;
            var d=Proxy.draft;Undo.RecordObject(d,"两点拟合轴");var point=Proxy.Bone.InverseTransformPoint(ray.GetPoint(best));
            if(axisPick==1){d.axisPointA=point;axisPick=2;status.text="点击第二点。";}else{d.axisPointB=point;axisPick=0;d.needsRefit=true;CreateGUI();}EditorUtility.SetDirty(d);ev.Use();view.Repaint();return true;
        }
        void DrawExcludedPoints() {
            if(AttackOutput.Is(Proxy)||MovementHull.Is(Proxy)||shapeEditGroup>=0||GUIUtility.hotControl!=0||Event.current.type!=EventType.Repaint||!Proxy||!Proxy.draft.shape.IsValid||Proxy.draft.coveragePolicy!=CoveragePolicy.TightQuantile)return;
            var points=WorkspaceOperations.Points(workspace,workspace.regions.Single(r=>r.regionId==Proxy.draft.regionId));
            Handles.color=new Color(1,.25f,.1f,1);int outside=0;
            var native=NativeShapeGeometry.World(Proxy.Bone,Proxy.draft.shape);
            foreach(var p in points)if(!CapsuleGeometry.Contains(native,Proxy.Bone.TransformPoint(p))){outside++;var world=Proxy.Bone.TransformPoint(p);Handles.DotHandleCap(0,world,Quaternion.identity,HandleUtility.GetHandleSize(world)*.025f,EventType.Repaint);}
            Handles.Label(Proxy.Bone.position,$"覆盖 {(points.Length-outside)*100f/points.Length:F1}% · 排除 {outside} 点（橙红）");
        }
        void DrawNativeShape(CharacterBinding b,Color color,bool edit) {
            var world=NativeShapeGeometry.World(b.Bone,b.draft.shape);bool changed=false;
            using(new Handles.DrawingScope(color)){if(edit&&Tools.current!=Tool.Scale){EditorGUI.BeginChangeCheck();if(Tools.current==Tool.Rotate)world.rotation=Handles.RotationHandle(world.rotation,world.center);else world.center=Handles.PositionHandle(world.center,world.rotation);changed=EditorGUI.EndChangeCheck();}}
            using(new Handles.DrawingScope(color,Matrix4x4.TRS(world.center,world.rotation,Vector3.one))){UnityEditor.IMGUI.Controls.PrimitiveBoundsHandle handle;
                if(world.kind==ShapeKind.Box){boxHandle.size=world.size;handle=boxHandle;}else if(world.kind==ShapeKind.Sphere){sphereHandle.radius=world.radius;handle=sphereHandle;}else{capsuleHandle.radius=world.radius;capsuleHandle.height=world.height;handle=capsuleHandle;}
                handle.center=Vector3.zero;EditorGUI.BeginChangeCheck();using(new EditorGUI.DisabledScope(!edit))handle.DrawHandle();if(EditorGUI.EndChangeCheck()&&edit){world.center+=world.rotation*handle.center;if(world.kind==ShapeKind.Box)world.size=Vector3.Max(boxHandle.size,Vector3.one*.002f);else if(world.kind==ShapeKind.Sphere)world.radius=Mathf.Max(.001f,sphereHandle.radius);else{world.radius=Mathf.Max(.001f,capsuleHandle.radius);world.height=Mathf.Max(world.radius*2,capsuleHandle.height);}changed=true;}
            }
            if(changed){var local=NativeShapeGeometry.Local(b.Bone,b.draft.shape,world);NativeShapeGeometry.Scale(b.Bone,local);ApplyShapeHandle(b,local);}
        }
    }
}
