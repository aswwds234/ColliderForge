using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using ColliderForge.Runtime;

namespace ColliderForge {
[Serializable] public sealed class ReplacementReference {
    public string ownerId, propertyPath, description, replacementId;
}
// The scan is read-only. User references are changed only by the separate, explicit
// Reconnect operation; the persisted list survives saving and reopening the target.
public static class ReplacementReferences {
    internal static string Blocker(ReplacementReference[] references,ShapeKind kind) {
        var replacement=kind==ShapeKind.Capsule?typeof(CapsuleCollider):kind==ShapeKind.Box?typeof(BoxCollider):typeof(SphereCollider);var errors=new List<string>();
        foreach(var reference in references){var owner=CharacterBinding.Resolve<Component>(reference.ownerId);if(!owner||EditorUtility.IsPersistent(owner)){errors.Add("引用组件尚未获得可重连的持久身份；请先保存其场景/Prefab，再重新预览："+reference.description);continue;}var type=FieldType(owner.GetType(),reference.propertyPath);if(type!=null&&!type.IsAssignableFrom(replacement))errors.Add("字段类型 "+type.Name+" 不接受 "+replacement.Name+"；请先处理脚本字段类型，旧 Collider 保留："+reference.description);}
        return string.Join("\n",errors);
    }
    static Collider Replacement(CharacterBinding b,ReplacementReference reference)=>reference.replacementId==b.outputId?b.OutputCollider:null;
    public static ReplacementReference[] Scan(Collider old,CharacterBinding binding=null) {
        if(!old)return Array.Empty<ReplacementReference>();
        var result=new List<ReplacementReference>();
        foreach(var owner in Resources.FindObjectsOfTypeAll<Component>()) {
            if(!owner||EditorUtility.IsPersistent(owner)||!owner.gameObject.scene.IsValid()||!owner.gameObject.scene.isLoaded)continue;
            using var so=new SerializedObject(owner);var p=so.GetIterator();
            while(p.Next(true)) {
                if(p.propertyType!=SerializedPropertyType.ObjectReference||p.objectReferenceValue!=old)continue;
                // These exact runtime links are maintained atomically by their writers.
                if(binding&&owner is HurtRegion h&&h.gameObject==old.gameObject&&h.target==old&&p.propertyPath=="target"&&HurtOutput.Controlled(binding,h))continue;
                if(binding&&RagdollOutput.HasLedger(binding)&&owner is CFRagdollRig rig&&rig==RagdollOutput.Rig(binding)&&rig.HasExactAuthoringReferences()&&rig.colliders.Contains(old))continue;
                result.Add(new ReplacementReference{ownerId=CharacterBinding.Id(owner),propertyPath=p.propertyPath,description=owner.gameObject.scene.path+" / "+AnimationUtility.CalculateTransformPath(owner.transform,null)+" / "+owner.GetType().Name+"."+p.propertyPath});
            }
        }
        return result.ToArray();
    }
    internal static void Record(CharacterBinding b,ReplacementReference[] references,Collider replacement) {
        if(references.Length==0)return;
        SavedCreationScope.RecordObject(b,"记录待重连引用");
        foreach(var reference in references){reference.replacementId=CharacterBinding.Id(replacement);b.replacementReferences.Add(reference);}
        EditorUtility.SetDirty(b);
    }
    public static void Reconnect(CharacterBinding b) {
        OutputOwnership.ValidateOperation(b);
        var pending=b.replacementReferences.ToArray();
        // Validate the complete list first. A field edited after Replace is never overwritten.
        foreach(var reference in pending) {
            var owner=CharacterBinding.Resolve<Component>(reference.ownerId);var replacement=Replacement(b,reference);
            if(!owner||EditorUtility.IsPersistent(owner)||!replacement||replacement!=b.OutputCollider)throw new InvalidOperationException("引用目标未加载或身份已改变："+reference.description);
            using var so=new SerializedObject(owner);var p=so.FindProperty(reference.propertyPath);
            if(p==null||p.propertyType!=SerializedPropertyType.ObjectReference||p.objectReferenceValue&&p.objectReferenceValue!=replacement)throw new InvalidOperationException("字段已经改变，拒绝覆盖："+reference.description);
            var type=FieldType(owner.GetType(),reference.propertyPath);
            if(type!=null&&!type.IsAssignableFrom(replacement.GetType()))throw new InvalidOperationException("字段类型 "+type.Name+" 不接受 "+replacement.GetType().Name+"："+reference.description);
        }
        Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();
        try {
            foreach(var reference in pending) {
                var owner=CharacterBinding.Resolve<Component>(reference.ownerId);var replacement=Replacement(b,reference);
                SavedCreationScope.RecordObject(owner,"显式重连 Collider 引用");using var so=new SerializedObject(owner);var p=so.FindProperty(reference.propertyPath);p.objectReferenceValue=replacement;so.ApplyModifiedPropertiesWithoutUndo();so.Update();
                if(so.FindProperty(reference.propertyPath).objectReferenceValue!=replacement)throw new InvalidOperationException("字段类型不接受新 Collider："+reference.description);
                PrefabUtility.RecordPrefabInstancePropertyModifications(owner);EditorUtility.SetDirty(owner);
            }
            SavedCreationScope.RecordObject(b,"完成显式重连");b.replacementReferences.Clear();EditorUtility.SetDirty(b);Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);
        }catch{Undo.FlushUndoRecordObjects();Undo.RevertAllDownToGroup(group);throw;}finally{Undo.IncrementCurrentGroup();}AuthoringEditSession.Applied(b.workspace);
    }
    public static void Abandon(CharacterBinding b,bool confirmed) {
        if(!confirmed)throw new InvalidOperationException("请明确勾选保留当前用户字段并放弃待重连清单。");
        OutputOwnership.ValidateOperation(b);if(b.replacementReferences.Count==0)return;
        Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();
        SavedCreationScope.RecordObject(b,"保留用户字段并放弃待重连清单");b.replacementReferences.Clear();EditorUtility.SetDirty(b);Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);Undo.IncrementCurrentGroup();AuthoringEditSession.Applied(b.workspace);
    }
    static Type FieldType(Type type,string path) {
        var segments=path.Split('.');
        for(int i=0;i<segments.Length;i++) {
            if(segments[i]=="Array"&&i+1<segments.Length&&segments[i+1].StartsWith("data[")){type=type.IsArray?type.GetElementType():type.IsGenericType?type.GetGenericArguments()[0]:null;i++;if(type==null)return null;continue;}
            FieldInfo field=null;for(var current=type;current!=null&&field==null;current=current.BaseType)field=current.GetField(segments[i],BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.DeclaredOnly);
            if(field==null)return null;type=field.FieldType;
        }return type;
    }
}
}
