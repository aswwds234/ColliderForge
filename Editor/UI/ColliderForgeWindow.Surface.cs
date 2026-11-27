using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace ColliderForge
{
    public sealed partial class ColliderForgeWindow
    {
        bool surfacePicking; readonly SelectionControls selectionControls = new SelectionControls();
        SurfaceSelection surface;
        Matrix4x4[] sampledBones;
        Transform[] sampledBoneRefs;
        Matrix4x4 sampledRenderer;
        float[] sampledBlendShapes;
        SkinnedMeshRenderer sampledSource;
        int strokeGroup = -1, strokeControl;
        readonly SelectionOverlay selectionOverlay=new SelectionOverlay();

        void AddSurfaceControls(VisualElement parent)
        {
            var toggle = new Toggle("表面选区模式（关闭后调整形状）") { name = "surface-mode" };
            toggle.RegisterValueChangedCallback(e => {
                EndStroke(); surfacePicking = e.newValue;
                if (surfacePicking)
                    try { CaptureSurface(); }
                    catch (Exception error) { surfacePicking = false; toggle.SetValueWithoutNotify(false); Show(error.Message); }
                SceneView.RepaintAll();
            });
            parent.Add(toggle); selectionControls.BrushUI(parent); selectionControls.MirrorUI(parent, () => binding, Show);
            parent.Add(new HelpBox("左键添加面，Shift＋左键移除，按住拖动连续选面。Alt／中键／右键保持视图导航；Esc 退出。按邻接半径刷选；默认排除背面及场景可读网格遮挡。", HelpBoxMessageType.None));
            Button(parent, "刷新表面快照（姿态变化后使用）", () => { CaptureSurface(); Show("已刷新当前姿态快照；选区与形状未改变。"); SceneView.RepaintAll(); });
            Button(parent, "清空选区（保留形状草稿）", () => { EndStroke(); DraftOperations.ClearSelection(binding); InvalidateSurface(); Refresh(); });
        }
        void InvalidateSurface() { surface = null; }
        void CaptureSurface()
        {
            selectionControls.ResetSnapshot(); DraftOperations.ValidateBinding(binding);
            if (binding.draft != draft || binding.Renderer != rendererSource || binding.Bone != bone)
                throw new InvalidOperationException("当前窗口与绑定不一致，请重新加载绑定。");
            var mesh = rendererSource.sharedMesh;
            if (draft.sourceMesh != mesh || draft.topology != CapsuleGeometry.Topology(mesh))
                throw new InvalidOperationException("旧选区拓扑无效。请先清空选区或按骨骼重新选区。");
            var points = CapsuleGeometry.Snapshot(rendererSource, bone);
            for (int i=0;i<points.Length;i++) points[i] = bone.TransformPoint(points[i]);
            surface = new SurfaceSelection(points, mesh.triangles);
            sampledSource = rendererSource; sampledRenderer = rendererSource.transform.localToWorldMatrix;
            sampledBoneRefs = rendererSource.bones; sampledBones = new Matrix4x4[sampledBoneRefs.Length];
            for (int i=0;i<sampledBones.Length;i++) sampledBones[i] = sampledBoneRefs[i] ? sampledBoneRefs[i].localToWorldMatrix : Matrix4x4.zero;
            sampledBlendShapes = new float[mesh.blendShapeCount];
            for (int i=0;i<sampledBlendShapes.Length;i++) sampledBlendShapes[i] = rendererSource.GetBlendShapeWeight(i);
        }
        bool PoseUnchanged()
        {
            if (!sampledSource || sampledSource != rendererSource || sampledRenderer != rendererSource.transform.localToWorldMatrix) return false;
            var bones = rendererSource.bones;
            if (bones.Length != sampledBones.Length || rendererSource.sharedMesh.blendShapeCount != sampledBlendShapes.Length) return false;
            for (int i=0;i<bones.Length;i++)
                if (bones[i] != sampledBoneRefs[i] || sampledBones[i] != (bones[i] ? bones[i].localToWorldMatrix : Matrix4x4.zero)) return false;
            for (int i=0;i<sampledBlendShapes.Length;i++) if (sampledBlendShapes[i] != rendererSource.GetBlendShapeWeight(i)) return false;
            return true;
        }
        void EndStroke()
        {
            if (strokeGroup >= 0) { Undo.FlushUndoRecordObjects(); Undo.CollapseUndoOperations(strokeGroup); strokeGroup = -1; }
            if (strokeControl != 0 && GUIUtility.hotControl == strokeControl) GUIUtility.hotControl = 0;
            strokeControl = 0;
        }
        void SurfaceGUI(SceneView view)
        {
            var ev = Event.current;
            if (ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Escape)
            {
                EndStroke(); surfacePicking = false; rootVisualElement.Q<Toggle>("surface-mode")?.SetValueWithoutNotify(false); ev.Use(); SceneView.RepaintAll(); return;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode || !binding || !draft || !bone || !rendererSource) { EndStroke(); return; }
            try { if (surface == null) CaptureSurface(); }
            catch (Exception e) { EndStroke(); Show(e.Message); return; }
            if (!PoseUnchanged()) { EndStroke(); Show("姿态或位置已变化，请刷新表面快照后继续选区。"); return; }
            if (ev.type == EventType.Repaint)
            {
                selectionOverlay.Draw(surface,draft.triangles,new Color(.1f,.85f,1f,.35f),UnityEngine.Rendering.CompareFunction.LessEqual);
            }
            if (ev.alt || Tools.current == Tool.View) { EndStroke(); return; }
            int id = GUIUtility.GetControlID("ColliderForgeSurface".GetHashCode(), FocusType.Passive);
            if (ev.type == EventType.Layout) HandleUtility.AddDefaultControl(id);
            if (ev.type == EventType.MouseDown && ev.button == 0 && HandleUtility.nearestControl == id && GUIUtility.hotControl == 0)
            { GUIUtility.hotControl = id; strokeControl = id; }
            if (strokeControl == id && GUIUtility.hotControl == id && (ev.type == EventType.MouseDown || ev.type == EventType.MouseDrag) && ev.button == 0)
            {
                var ray = HandleUtility.GUIPointToWorldRay(ev.mousePosition); int face = surface.Pick(ray, out float distance);
                var changed = selectionControls.Paint(surface, face, ray, distance, view, draft.triangles, ev.shift);
                if (!System.Linq.Enumerable.SequenceEqual(changed, draft.triangles))
                {
                    if (strokeGroup < 0) { Undo.IncrementCurrentGroup(); strokeGroup = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("ColliderForge 表面选区"); Undo.RegisterCompleteObjectUndo(draft, "表面选区"); }
                    draft.triangles = changed; draft.needsRefit = true; EditorUtility.SetDirty(draft);
                    var info = shapeFields.Q<Label>("selection-info"); if (info != null) info.text = $"选区 {changed.Length} 面 · 待重新拟合";
                    Show("选区已修改。完成后显式重新拟合；已有形状未改变。");
                }
                ev.Use(); SceneView.RepaintAll();
            }
            if (strokeControl == id && ev.rawType == EventType.MouseUp && ev.button == 0) { EndStroke(); ev.Use(); Refresh(); }
        }
    }
}




