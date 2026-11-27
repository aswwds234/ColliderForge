using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ColliderForge
{
    public enum PhysicsLayerKey { [UnityEngine.InspectorName("环境")] World, [UnityEngine.InspectorName("精确受击")] EntityPrecise, [UnityEngine.InspectorName("玩家身体")] PlayerBody, [UnityEngine.InspectorName("敌人身体")] EnemyBody, [UnityEngine.InspectorName("投射物")] Projectile, [UnityEngine.InspectorName("仅环境投射物")] ProjectileWorldOnly, [UnityEngine.InspectorName("布娃娃")] Ragdoll }
    [Serializable] public sealed class LogicalLayerMapping
    {
        public PhysicsLayerKey key;
        public string layerName;
        public int preferredSlot = -1;
    }
    [Serializable] public sealed class LayerPairRule
    {
        public PhysicsLayerKey a, b;
        public bool defined = true, collide;
    }

    // ProjectSettings (outside Assets), editor assembly only: never a runtime asset dependency.
    [FilePath("ProjectSettings/ColliderForgeSettings.asset", FilePathAttribute.Location.ProjectFolder)]
    public sealed class ColliderForgeProjectSettings : ScriptableSingleton<ColliderForgeProjectSettings>
    {
        public bool initialized;
        public int schemaVersion = 1;
        public List<LogicalLayerMapping> layers = new List<LogicalLayerMapping>();
        public List<string> partTags = new List<string>();
        public List<LayerPairRule> matrix = new List<LayerPairRule>();
        public void Persist() { Save(true); }
        public string LayerName(PhysicsLayerKey key) => layers.SingleOrDefault(m => m.key == key)?.layerName;
        public int Resolve(PhysicsLayerKey key) => initialized && !string.IsNullOrWhiteSpace(LayerName(key)) ? LayerMask.NameToLayer(LayerName(key)) : -1;

        public void UseRoR2Preset()
        {
            initialized = true;
            int[] slots = {11,12,22,23,14,29,17};
            layers = Enum.GetValues(typeof(PhysicsLayerKey)).Cast<PhysicsLayerKey>().Select(k => new LogicalLayerMapping {key=k,layerName=k.ToString(),preferredSlot=slots[(int)k]}).ToList();
            partTags = new List<string> {"head","chest","abdomen","pelvis","arm","hand","leg","foot","tail","wing"};
            // Verified RoR2 logical subset. World/World was not specified by the PRD: leave it undefined.
            int[,] values = {{0,0,1,1,1,1,1},{0,0,0,0,1,0,0},{1,0,1,1,0,0,0},{1,0,1,0,0,0,0},{1,1,0,0,0,0,0},{1,0,0,0,0,0,0},{1,0,0,0,0,0,1}};
            matrix = new List<LayerPairRule>();
            for(int a=0;a<7;a++) for(int b=a;b<7;b++) matrix.Add(new LayerPairRule {a=(PhysicsLayerKey)a,b=(PhysicsLayerKey)b,defined=a!=0||b!=0,collide=values[a,b]!=0});
        }
        public static bool IsBodyProtection(PhysicsLayerKey a, PhysicsLayerKey b)
        {
            bool Body(PhysicsLayerKey k) => k==PhysicsLayerKey.PlayerBody||k==PhysicsLayerKey.EnemyBody;
            bool Limb(PhysicsLayerKey k) => k==PhysicsLayerKey.EntityPrecise||k==PhysicsLayerKey.Ragdoll;
            return Body(a)&&Limb(b)||Body(b)&&Limb(a);
        }
        public IEnumerable<string> Errors()
        {
            if(!initialized) {yield return "尚未创建项目物理设置。";yield break;}
            foreach(PhysicsLayerKey key in Enum.GetValues(typeof(PhysicsLayerKey)))
                if(layers.Count(m=>m.key==key)!=1)yield return "逻辑层必须唯一且完整："+key;
            if(layers.Any(m=>string.IsNullOrWhiteSpace(m.layerName)||m.layerName!=m.layerName.Trim()))yield return "Layer 名称不能为空或含首尾空白。";
            if(layers.Select(m=>m.layerName).Distinct().Count()!=layers.Count)yield return "不同逻辑层不能映射到同一 Layer。";
            var seen=new HashSet<int>();
            foreach(var rule in matrix) {
                int key=Math.Min((int)rule.a,(int)rule.b)*7+Math.Max((int)rule.a,(int)rule.b);
                if(!seen.Add(key))yield return "重复矩阵层对："+rule.a+" / "+rule.b;
                if(IsBodyProtection(rule.a,rule.b)&&(!rule.defined||rule.collide))yield return "身体层保护必须定义为关闭："+rule.a+" / "+rule.b;
            }
            foreach(var body in new[]{PhysicsLayerKey.PlayerBody,PhysicsLayerKey.EnemyBody})
                foreach(var limb in new[]{PhysicsLayerKey.EntityPrecise,PhysicsLayerKey.Ragdoll})
                    if(!matrix.Any(r=>(r.a==body&&r.b==limb||r.b==body&&r.a==limb)&&r.defined&&!r.collide))yield return "缺少身体层保护："+body+" / "+limb;
        }
    }
}
