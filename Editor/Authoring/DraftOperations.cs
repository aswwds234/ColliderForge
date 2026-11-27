using System;
using UnityEditor;
using UnityEngine;

namespace ColliderForge
{
    public static class DraftOperations
    {
        public static void ChangeShape(CapsuleDraft draft, ShapeKind kind)
        {
            if (!draft || !Enum.IsDefined(typeof(ShapeKind), kind)) throw new InvalidOperationException("无效形状类型。");
            if (draft.shape.kind == kind) return;
            Undo.RecordObject(draft, "切换基础形状");
            var shape = draft.shape; shape.kind = kind; draft.shape = shape;
            draft.needsRefit = true;
            EditorUtility.SetDirty(draft);
        }
        public static void ValidateBinding(CharacterBinding binding)
        {
            if (!binding || !binding.draft || !binding.Root || !binding.Bone || !binding.Renderer)
                throw new InvalidOperationException("请先创建或加载有效角色绑定。");
            if (!binding.Bone.IsChildOf(binding.Root) || !binding.Renderer.transform.IsChildOf(binding.Root))
                throw new InvalidOperationException("骨骼与网格必须属于当前角色。");
            if (Array.IndexOf(binding.Renderer.bones, binding.Bone) < 0)
                throw new InvalidOperationException("目标骨骼不在当前 Renderer 的骨骼映射中。");
            CapsuleGeometry.ValidateTransform(binding.Bone);
            CapsuleGeometry.ValidateTransform(binding.Renderer.transform);
        }

        public static void Refit(CharacterBinding binding, bool selectByBone, bool preserveAdjustments = false)
        {
            ValidateBinding(binding);
            var draft = binding.draft;
            var mesh = binding.Renderer.sharedMesh;
            var topology = CapsuleGeometry.Topology(mesh);
            int boneIndex = Array.IndexOf(binding.Renderer.bones, binding.Bone);
            if (!selectByBone && (draft.sourceMesh != mesh || draft.topology != topology))
                throw new InvalidOperationException("旧面索引已失效，请重新按骨骼选区，或清空并重新拾取。");
            if (!selectByBone && draft.targetBoneIndex >= 0 && draft.targetBoneIndex != boneIndex)
                throw new InvalidOperationException("草稿的目标骨骼不同，请重新按骨骼选区。");
            var faces = selectByBone ? CapsuleGeometry.SelectTriangles(binding.Renderer, binding.Bone,
                Mathf.Clamp(draft.weightThreshold, .01f, 1), draft.includeChildren) : draft.triangles;
            var points = CapsuleGeometry.SelectedPoints(mesh, CapsuleGeometry.Snapshot(binding.Renderer, binding.Bone), faces);
            var axis = FitAxes.Resolve(binding,points);
            var shape = CoverageFit.Fit(points, axis, draft);
            shape=NativeShapeGeometry.AdaptFit(binding.Bone,shape);
            if(preserveAdjustments&&draft.fittedAxisSource!=draft.axisSource)throw new InvalidOperationException("拟合轴来源已改变，请重置调整。");
            var adjusted = ShapeEditing.Refitted(draft.fitted, draft.shape, shape, preserveAdjustments); var content = CapsuleGeometry.ContentSignature(mesh);
            Undo.RecordObject(draft, "ColliderForge 选区拟合");
            draft.schemaVersion = 2; draft.sourceMesh = mesh; draft.topology = topology;
            draft.contentSignature = content; draft.targetBoneIndex = boneIndex;
            draft.triangles = faces; draft.shape = adjusted; draft.fitted = shape; draft.selectionPending = false; draft.needsRefit = false;
            draft.fittedAxisSource=draft.axisSource;
            draft.sampledAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            EditorUtility.SetDirty(draft);
        }

        public static void ClearSelection(CharacterBinding binding)
        {
            ValidateBinding(binding);
            var mesh = binding.Renderer.sharedMesh;
            var topology = CapsuleGeometry.Topology(mesh);
            Undo.RecordObject(binding.draft, "清空面选区");
            binding.draft.sourceMesh = mesh; binding.draft.topology = topology;
            binding.draft.targetBoneIndex = Array.IndexOf(binding.Renderer.bones, binding.Bone);
            binding.draft.triangles = Array.Empty<int>(); binding.draft.needsRefit = true;
            EditorUtility.SetDirty(binding.draft);
        }
    }
}

