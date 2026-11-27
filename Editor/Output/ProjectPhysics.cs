using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ColliderForge
{
    public sealed class PhysicsConfigurationPlan
    {
        public readonly List<string> differences=new List<string>(), errors=new List<string>(), unchanged=new List<string>();
        internal string settingsJson;
        internal ProjectPhysicsSnapshot before;
        internal string[] names;
        internal readonly List<(int a,int b,bool collide)> changes=new List<(int,int,bool)>();
        public bool HasChanges => differences.Count>0;
        public bool CanApply => errors.Count==0;
        public string Summary => string.Join("\n",errors.Concat(differences).Concat(unchanged));
    }
    public sealed class ProjectPhysicsSnapshot
    {
        public readonly string[] names;
        public readonly bool[,] collision;
        public ProjectPhysicsSnapshot() {
            names=Enumerable.Range(0,32).Select(LayerMask.LayerToName).ToArray();collision=new bool[32,32];
            for(int a=0;a<32;a++)for(int b=a;b<32;b++)collision[a,b]=collision[b,a]=!Physics.GetIgnoreLayerCollision(a,b);
        }
        public bool Matches(ProjectPhysicsSnapshot other) => names.SequenceEqual(other.names)&&Enumerable.Range(0,32).All(a=>Enumerable.Range(a,32-a).All(b=>collision[a,b]==other.collision[a,b]));
        // Also used by test fixtures to restore exact project state, always via Unity APIs.
        public void Restore() {ProjectPhysics.SetNames(names);for(int a=0;a<32;a++)for(int b=a;b<32;b++)Physics.IgnoreLayerCollision(a,b,!collision[a,b]);ProjectPhysics.SaveNative();}
    }
    [InitializeOnLoad] public static class ProjectPhysics
    {
        static ProjectPhysics() {Undo.undoRedoPerformed+=PersistAfterUndo;}
        static void PersistAfterUndo() {if(ColliderForgeProjectSettings.instance.initialized||System.IO.File.Exists("ProjectSettings/ColliderForgeSettings.asset"))ColliderForgeProjectSettings.instance.Persist();}
        public static UnityEngine.Object TagManager => AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset").First();
        public static UnityEngine.Object DynamicsManager => AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/DynamicsManager.asset").First();
        internal static void SetNames(string[] names) {
            var so=new SerializedObject(TagManager);var array=so.FindProperty("layers");
            for(int i=8;i<32;i++)array.GetArrayElementAtIndex(i).stringValue=names[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        internal static void SaveNative() {EditorUtility.SetDirty(TagManager);EditorUtility.SetDirty(DynamicsManager);AssetDatabase.SaveAssetIfDirty(TagManager);AssetDatabase.SaveAssetIfDirty(DynamicsManager);}
        public static PhysicsConfigurationPlan Preview()
        {
            var s=ColliderForgeProjectSettings.instance;var p=new PhysicsConfigurationPlan {settingsJson=EditorJsonUtility.ToJson(s),before=new ProjectPhysicsSnapshot()};p.names=(string[])p.before.names.Clone();
            p.errors.AddRange(s.Errors());if(!p.CanApply)return p;
            var slots=new Dictionary<PhysicsLayerKey,int>();
            // Reuse all existing names before assigning free slots. Never rename occupied slots.
            foreach(var m in s.layers) {
                int index=Array.IndexOf(p.names,m.layerName);
                if(index<0) {
                    index=m.preferredSlot>=8&&m.preferredSlot<32&&string.IsNullOrEmpty(p.names[m.preferredSlot])?m.preferredSlot:Array.FindIndex(p.names,8,n=>string.IsNullOrEmpty(n));
                    if(index<0){p.errors.Add("用户 Layer 槽位不足（8–31）；不会覆盖现有层。");continue;}
                    p.names[index]=m.layerName;p.differences.Add($"槽位 {index}: 空 → {m.layerName} ({m.key})");
                } else p.unchanged.Add($"复用 {m.key} → {m.layerName} [{index}]");
                slots[m.key]=index;
            }
            if(!p.CanApply)return p;
            var defined=new HashSet<int>();
            foreach(var r in s.matrix) {
                int a=slots[r.a],b=slots[r.b];int key=Math.Min(a,b)*32+Math.Max(a,b);
                if(!r.defined){p.unchanged.Add($"{r.a} ↔ {r.b}: 未定义，未修改");continue;}
                defined.Add(key);
                if(p.before.collision[a,b]!=r.collide){p.changes.Add((a,b,r.collide));p.differences.Add($"{r.a} [{a}] ↔ {r.b} [{b}]: {(p.before.collision[a,b]?"开":"关")} → {(r.collide?"开":"关")}");}
            }
            int preserved=528-defined.Count;
            p.unchanged.Add($"其余 {preserved} 个层对未定义，未修改（含内置层与未映射层；World→Default 时仅使用 World 规则）。");
            return p;
        }
        public static bool Apply(PhysicsConfigurationPlan plan,bool confirmed)
        {
            if(!confirmed)return false;
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("请退出运行模式后配置项目物理设置。");
            if(plan==null||!plan.CanApply)throw new InvalidOperationException(plan?.Summary??"请先预览差异。");
            if(plan.settingsJson!=EditorJsonUtility.ToJson(ColliderForgeProjectSettings.instance)||!plan.before.Matches(new ProjectPhysicsSnapshot()))throw new InvalidOperationException("项目设置或矩阵已改变，请重新预览并确认。");
            if(!plan.HasChanges)return false;
            Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("ColliderForge 配置项目 Layer 与矩阵");
            try {
                SavedCreationScope.RegisterCompleteObjectUndo(new[]{TagManager,DynamicsManager},"配置项目物理设置");
                SetNames(plan.names);
                foreach(var c in plan.changes)Physics.IgnoreLayerCollision(c.a,c.b,!c.collide);
                SaveNative();Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);return true;
            }catch{Undo.RevertAllDownToGroup(group);plan.before.Restore();throw;}finally{Undo.IncrementCurrentGroup();}
        }
        public static List<PlanIssue> Validate(OutputPurpose purpose)
        {
            var s=ColliderForgeProjectSettings.instance;var issues=new List<PlanIssue>();
            bool required=purpose==OutputPurpose.HurtBox||purpose==OutputPurpose.Ragdoll;
            if(!s.initialized){if(required)issues.Add(new PlanIssue(ValidationStatus.LayerMissing,"尚未创建项目物理设置；草稿仍可编辑。"));return issues;}
            foreach(var error in s.Errors())issues.Add(new PlanIssue(ValidationStatus.MatrixInvalid,error,required));
            if(issues.Count>0)return issues;
            foreach(var m in s.layers)if(s.Resolve(m.key)<0)issues.Add(new PlanIssue(ValidationStatus.LayerMissing,$"{m.key} → {m.layerName} 尚不存在，请配置项目 Layer。",required));
            foreach(var r in s.matrix.Where(r=>r.defined)) {
                int a=s.Resolve(r.a),b=s.Resolve(r.b);if(a<0||b<0)continue;
                bool protection=ColliderForgeProjectSettings.IsBodyProtection(r.a,r.b);
                bool expected=protection?false:r.collide;
                if(!Physics.GetIgnoreLayerCollision(a,b)!=expected)issues.Add(new PlanIssue(ValidationStatus.MatrixInvalid,$"{r.a} ↔ {r.b} 应为{(expected?"开":"关")}；当前矩阵不一致。",required&&protection));
            }
            return issues;
        }
    }
}
