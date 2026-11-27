using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace ColliderForge {
    public enum MirrorNamePosition { [UnityEngine.InspectorName("任意位置")] Anywhere, [UnityEngine.InspectorName("前缀")] Prefix, [UnityEngine.InspectorName("后缀")] Suffix }
    [Serializable] public sealed class MirrorNameRule {
        public string left="Left",right="Right";public MirrorNamePosition position;
        public MirrorNameRule(){} public MirrorNameRule(string l,string r,MirrorNamePosition p){left=l;right=r;position=p;}
        public string Swap(string name,bool leftToRight) {
            var a=leftToRight?left:right;var b=leftToRight?right:left;if(string.IsNullOrEmpty(a)||string.IsNullOrEmpty(b))return null;
            if(position==MirrorNamePosition.Prefix)return name.StartsWith(a,StringComparison.Ordinal)?b+name.Substring(a.Length):null;
            if(position==MirrorNamePosition.Suffix)return name.EndsWith(a,StringComparison.Ordinal)?name.Substring(0,name.Length-a.Length)+b:null;
            return name.Contains(a)?name.Replace(a,b):null;
        }
    }
    [Serializable] public sealed class MirrorOverride {public string regionId,boneId;public bool left=true;}
    [Serializable] public sealed class MirrorSettings {
        public Vector3 normal=Vector3.right;public float offset,positionTolerance=.02f,surfaceTolerance=.01f;public bool linked;
        public List<MirrorOverride> overrides=new List<MirrorOverride>();
        public List<MirrorNameRule> names=new List<MirrorNameRule>{new MirrorNameRule("Left","Right",MirrorNamePosition.Anywhere),new MirrorNameRule("left","right",MirrorNamePosition.Anywhere),new MirrorNameRule("L_","R_",MirrorNamePosition.Prefix),new MirrorNameRule("L","R",MirrorNamePosition.Prefix),new MirrorNameRule("_l","_r",MirrorNamePosition.Suffix),new MirrorNameRule(".L",".R",MirrorNamePosition.Suffix),new MirrorNameRule(".l",".r",MirrorNamePosition.Suffix),new MirrorNameRule("_L","_R",MirrorNamePosition.Suffix),new MirrorNameRule("L","R",MirrorNamePosition.Suffix)};
    }
    public partial class CharacterWorkspace {public MirrorSettings mirror=new MirrorSettings();}
    public sealed class MirrorPair {
        public string regionId;public Transform source,target;public bool left;public string method,problem;
        public bool Ready=>source&&target&&string.IsNullOrEmpty(problem);
    }
    public static class AuthoringTransaction {
        public static T Run<T>(CharacterWorkspace w,string label,Func<T> action) {
            Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName(label);
            try{var result=action();Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);return result;}
            catch{Undo.FlushUndoRecordObjects();Undo.RevertAllDownToGroup(group);if(w)w.AttachReferences();throw;}
            finally{Undo.IncrementCurrentGroup();}
        }
    }
    public static class MirrorOperations {
        public static List<MirrorPair> Pairs(CharacterWorkspace w) {
            if(!w||!w.Root)throw new InvalidOperationException("角色根节点丢失。");w.AttachReferences();var settings=w.mirror;
            if(settings.normal.sqrMagnitude<1e-8f||settings.positionTolerance<=0||settings.surfaceTolerance<=0)throw new InvalidOperationException("镜面法线或容差无效。");
            var bones=w.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true).SelectMany(s=>s.bones).Concat(w.regions.Select(r=>r.Bone)).Where(b=>b&&b.IsChildOf(w.Root)).Distinct().ToArray();
            // Static rigs may have no Skin; only scene bone candidates, never generated CF nodes.
            if(!w.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any())bones=w.Root.GetComponentsInChildren<Transform>(true).Where(b=>!b.GetComponent<Collider>()&&!b.name.StartsWith("CF_")).ToArray();
            var humans=new Dictionary<Transform,Tuple<Transform,bool>>();
            foreach(var animator in w.Root.GetComponentsInChildren<Animator>(true).Where(a=>a.avatar&&a.avatar.isHuman&&a.avatar.isValid))
                foreach(HumanBodyBones key in Enum.GetValues(typeof(HumanBodyBones))) {
                    var name=key.ToString();if(!name.StartsWith("Left"))continue;
                    if(!Enum.TryParse(name.Replace("Left","Right"),out HumanBodyBones other))continue;
                    var l=animator.GetBoneTransform(key);var r=animator.GetBoneTransform(other);if(l&&r){humans[l]=Tuple.Create(r,true);humans[r]=Tuple.Create(l,false);}
                }
            var rows=new List<MirrorPair>();
            foreach(var region in w.regions) {
                var row=new MirrorPair{regionId=region.regionId,source=region.Bone,method="位置"};rows.Add(row);
                if(!row.source){row.problem="源骨骼失效";continue;}
                row.left=Vector3.Dot(w.Root.InverseTransformPoint(row.source.position),settings.normal.normalized)>settings.offset;
                var manual=settings.overrides.Where(o=>o.regionId==region.regionId).ToArray();
                if(manual.Length>0){row.method="人工";if(manual.Length!=1){row.problem="重复人工映射";continue;}row.left=manual[0].left;row.target=w.ResolveReference<Transform>(manual[0].boneId);if(!row.target||row.target==row.source||!row.target.IsChildOf(w.Root))row.problem="请明确指定同角色对侧骨骼";continue;}
                var reverse=settings.overrides.Where(o=>w.ResolveReference<Transform>(o.boneId)==row.source).ToArray();
                if(reverse.Length>0){row.method="人工反向";if(reverse.Length!=1){row.problem="人工配对反向歧义";continue;}row.target=w.regions.SingleOrDefault(r=>r.regionId==reverse[0].regionId)?.Bone;row.left=!reverse[0].left;if(!row.target||row.target==row.source)row.problem="人工对侧区域已失效";continue;}
                if(humans.TryGetValue(row.source,out var pair)){row.method="Humanoid";row.target=pair.Item1;row.left=pair.Item2;continue;}
                var named=new List<Tuple<Transform,bool>>();
                foreach(var rule in settings.names)foreach(bool left in new[]{true,false}){var name=rule.Swap(row.source.name,left);if(name==null)continue;named.AddRange(bones.Where(b=>b!=row.source&&b.name==name).Select(b=>Tuple.Create(b,left)));}
                var candidates=named.Distinct().ToArray();
                if(candidates.Length>0){row.method="名称规则";if(candidates.Length==1){row.target=candidates[0].Item1;row.left=candidates[0].Item2;}else row.problem="名称歧义："+candidates.Length+" 个候选，需人工指定";continue;}
                var p=w.Root.InverseTransformPoint(row.source.position);float side=Vector3.Dot(p,settings.normal.normalized)-settings.offset;
                if(Mathf.Abs(side)<.00001f){row.problem="中线区域，无对侧";continue;}
                var reflected=ShapeEditing.Reflect(p,settings.normal,settings.offset);
                var spatial=bones.Where(b=>b!=row.source).Where(b=>{var q=w.Root.InverseTransformPoint(b.position);return (Vector3.Dot(q,settings.normal.normalized)-settings.offset)*side<0&&Vector3.Distance(reflected,q)<=settings.positionTolerance;}).ToArray();
                if(spatial.Length==1)row.target=spatial[0];else row.problem=spatial.Length==0?"未找到对侧":"位置歧义："+spatial.Length+" 个候选，需人工指定";
            }
            foreach(var row in rows.Where(r=>r.Ready)){
                if(w.regions.Count(r=>r.Bone==row.target)>1){row.problem="对侧骨骼有多个区域，需先消解区域身份";continue;}
                var target=w.regions.SingleOrDefault(r=>r.Bone==row.target);
                if(w.sets.Any(s=>s.proxies.Count(b=>b&&b.draft.regionId==row.regionId)>1||(target!=null&&s.proxies.Count(b=>b&&b.draft.regionId==target.regionId)>1)))row.problem="集合内同一区域有多个代理，需先消解镜像对应关系";
            }
            return rows;
        }
        public static void SetPair(CharacterWorkspace w,string regionId,Transform target,bool left) {
            if(target&&(!target.IsChildOf(w.Root)||target==w.regions.Single(r=>r.regionId==regionId).Bone))throw new InvalidOperationException("请选择同角色对侧骨骼。");
            WorkspaceOperations.Edit(w,"人工镜像配对");w.mirror.overrides.RemoveAll(o=>o.regionId==regionId);
            if(target)w.mirror.overrides.Add(new MirrorOverride{regionId=regionId,boneId=w.ReferenceId(target),left=left});
        }
        public static int Apply(CharacterWorkspace w,IEnumerable<MirrorPair> confirmed,bool leftToRight) {
            var selected=confirmed.Where(p=>p.left==leftToRight).ToArray();if(selected.Length==0)throw new InvalidOperationException("此方向没有已确认配对。");
            // Revalidate identities against the current model; a stale table cannot authorize a different bone.
            var current=Pairs(w);foreach(var row in selected){var now=current.SingleOrDefault(p=>p.regionId==row.regionId);if(now==null||!now.Ready||now.target!=row.target||now.source!=row.source||now.left!=row.left)throw new InvalidOperationException("配对表已失效，请重新确认。");}
            if(selected.GroupBy(r=>r.target).Any(g=>g.Count()>1))throw new InvalidOperationException("多个源区域指向同一对侧，禁止覆盖。");
            return AuthoringTransaction.Run(w,"批量镜像",()=>{
                var context=new SelectionMirror.Context(w);var done=new List<CharacterBinding>();
                foreach(var row in selected){
                    var source=w.regions.Single(r=>r.regionId==row.regionId);var target=w.regions.SingleOrDefault(r=>r.Bone==row.target);
                    if(target==null){target=WorkspaceOperations.AddRegion(w,row.target);target.weightThreshold=source.weightThreshold;target.includeChildren=source.includeChildren;target.hurt=JsonUtility.FromJson<HurtMetadata>(JsonUtility.ToJson(source.hurt));}
                    bool rematch=true;
                    foreach(var set in w.sets){if(set.profile.purpose==OutputPurpose.MovementHull)continue;var original=set.proxies.SingleOrDefault(b=>b.draft.regionId==source.regionId);if(!original)continue;
                        var from=w.ForTarget(original);var prototype=set.proxies.SingleOrDefault(b=>b.draft.regionId==target.regionId);var to=prototype?w.ForTarget(prototype):WorkspaceOperations.AddProxy(w,set,target,from.draft.shape.kind);
                        SelectionMirror.ApplyCore(from,to,w.mirror.normal,w.mirror.offset,w.mirror.surfaceTolerance,context,rematch);rematch=false;done.Add(to);
                    }
                }
                foreach(var b in done)if(!b.draft.selectionPending)SelectionMirror.RefreshBaseline(b);
                return done.Count;
            });
        }
        public static CharacterBinding LinkedTarget(CharacterBinding b) {
            var w=b.workspace;if(MovementHull.Is(b)||!w||!w.mirror.linked)return null;using var scope=w.UseTarget(b.targetId);
            var row=Pairs(w).Single(r=>r.regionId==b.draft.regionId);if(!row.Ready)throw new InvalidOperationException("左右联动需要唯一配对："+row.problem);
            var region=w.regions.SingleOrDefault(r=>r.Bone==row.target);var set=w.sets.Single(s=>s.setId==b.draft.setId);
            var other=region==null?null:set.proxies.SingleOrDefault(p=>p.draft.regionId==region.regionId);
            if(!other)throw new InvalidOperationException("请先确认配对并镜像创建对侧代理，再启用联动。");return w.ForTarget(other);
        }
        // Parameter-only edits. No mesh snapshots, surface rematching or refit in a drag.
        public static void EditShape(CharacterBinding b,CapsuleShape shape,CharacterBinding linked=null) {
            if(MovementHull.Is(b)){if(linked)throw new InvalidOperationException("主胶囊不支持左右联动。");MovementHull.Edit(b,shape.radius,shape.height,shape.center.y,out _);return;}
            if(!shape.IsValid)throw new InvalidOperationException("形状尺寸或旋转无效。");NativeShapeGeometry.World(b.Bone,shape);
            CapsuleShape mirrored=default;if(linked)mirrored=ShapeEditing.Mirror(shape,b.Bone,linked.Bone,b.Root,b.workspace.mirror.normal,b.workspace.mirror.offset);
            Undo.RecordObject(b.draft,"手调代理");b.draft.shape=shape;EditorUtility.SetDirty(b.draft);
            if(linked){Undo.RecordObject(linked.draft,"左右联动");linked.draft.shape=mirrored;EditorUtility.SetDirty(linked.draft);}
        }
    }
}
