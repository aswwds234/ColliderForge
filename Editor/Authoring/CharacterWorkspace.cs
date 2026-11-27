using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ColliderForge
{
    [Serializable] public sealed class MeshSource
    {
        public string sourceId = Guid.NewGuid().ToString("N");
        public string rendererId;
        public bool referenceOnly;
        [NonSerialized] internal CharacterWorkspace workspace;
        public Renderer Renderer => workspace ? workspace.ResolveReference<Renderer>(rendererId) : CharacterBinding.Resolve<Renderer>(rendererId);
        public Mesh Mesh => Renderer is SkinnedMeshRenderer skin ? skin.sharedMesh : Renderer ? Renderer.GetComponent<MeshFilter>()?.sharedMesh : null;
    }
    [Serializable] public sealed class MeshSelection
    {
        public string sourceId, topology;
        public Mesh mesh;
        [SerializeField,HideInInspector,UnityEngine.Serialization.FormerlySerializedAs("triangles")] int[] legacyTriangles=Array.Empty<int>();
        public FaceRun[] faceRuns=Array.Empty<FaceRun>();
        public int[] triangles { get=>legacyTriangles!=null&&legacyTriangles.Length>0?legacyTriangles:CompactSelection.Decode(faceRuns); set {faceRuns=CompactSelection.Encode(value);legacyTriangles=Array.Empty<int>();} }
    }
    [Serializable] public sealed class RegionSelection
    {
        public string templateKey;
        public TemplateRegion templateRule;
        public List<string> templateSelectionBoneIds=new List<string>();
        public string regionId = Guid.NewGuid().ToString("N");
        public string name = "区域", boneId;
        public int revision;
        public float weightThreshold=.5f;
        public bool includeChildren;
        public List<string> excludedBoneIds=new List<string>();
        public HurtMetadata hurt = new HurtMetadata();
        public List<MeshSelection> meshSelections = new List<MeshSelection>();
        [NonSerialized] internal CharacterWorkspace workspace;
        public Transform Bone => workspace ? workspace.ResolveReference<Transform>(boneId) : CharacterBinding.Resolve<Transform>(boneId);
    }
    [Serializable] public sealed class ShapeSet
    {
        public string templateKey;
        public string setId = Guid.NewGuid().ToString("N");
        public string name = "普通碰撞";
        public bool visible = true;
        public Color color = new Color(.2f,.85f,1f,1);
        public OutputProfile profile = new OutputProfile();
        public CoveragePolicy defaultCoverage;
        public float defaultQuantile=.90f;
        public List<CharacterBinding> proxies = new List<CharacterBinding>();
    }
    // Scene references are durable identifiers, never bare object references.
    public partial class CharacterWorkspace : ScriptableObject
    {
        public int schemaVersion = 1;
        public string workspaceId = Guid.NewGuid().ToString("N"), rootId;
        public List<MeshSource> sources = new List<MeshSource>();
        public List<RegionSelection> regions = new List<RegionSelection>();
        public List<ShapeSet> sets = new List<ShapeSet>();
        public List<ResolvedRagdollBone> ragdollBones = new List<ResolvedRagdollBone>();
        public RagdollSettings ragdoll = new RagdollSettings();
        public List<ResolvedTemplateBone> templateBones = new List<ResolvedTemplateBone>();
        public string templateRulesJson;
        // Explicitly retired tool-owned subassets, persisted so a later window can
        // finish deletion after a checkpoint accepted another successful Apply.
        [HideInInspector] public List<ScriptableObject> retiredAuthoringAssets = new List<ScriptableObject>();
        public List<CharacterBinding> detachedOutputBindings = new List<CharacterBinding>();
        public Transform Root => CurrentTarget == null ? CharacterBinding.Resolve<Transform>(rootId) : CharacterBinding.Resolve<Transform>(CurrentTarget.rootId);
    }
    public static partial class WorkspaceOperations
    {
        public static void Edit(CharacterWorkspace w, string label) { Undo.RecordObject(w, label); EditorUtility.SetDirty(w); }
        public static MeshSource AddSource(CharacterWorkspace w, Renderer renderer)
        {
            if (!w.Root || !renderer || !renderer.transform.IsChildOf(w.Root)) throw new InvalidOperationException("Renderer 必须属于角色。");
            w.AttachReferences();var existing = w.sources.FirstOrDefault(s => s.Renderer == renderer);
            if (existing != null) return existing;
            var source = new MeshSource { rendererId = w.ReferenceId(renderer), workspace=w };
            if (!source.Mesh) throw new InvalidOperationException("需要 MeshRenderer + MeshFilter 或 SkinnedMeshRenderer。");
            CapsuleGeometry.Topology(source.Mesh);
            Edit(w, "添加网格"); w.sources.Add(source); return source;
        }
        public static RegionSelection AddRegion(CharacterWorkspace w, Transform bone)
        {
            if (!bone || !w.Root || !bone.IsChildOf(w.Root)) throw new InvalidOperationException("目标必须属于角色。");
            Edit(w, "新增区域"); var r = new RegionSelection { name = bone.name, boneId = w.ReferenceId(bone), workspace=w }; w.regions.Add(r); return r;
        }
        public static ShapeSet AddSet(CharacterWorkspace w)
        { Edit(w, "新增输出集"); var s = new ShapeSet(); w.sets.Add(s); return s; }
        public static void SetSelection(CharacterWorkspace w, RegionSelection r, MeshSource source, int[] faces) => SetSelectionPrepared(w,r,source,faces,null);
        internal static void SetSelectionPrepared(CharacterWorkspace w,RegionSelection r,MeshSource source,int[] faces,string topology) {
            if (!w.regions.Contains(r) || !w.sources.Contains(source) || !source.Mesh) throw new InvalidOperationException("区域或网格不属于此工作集。");
            if(source.referenceOnly&&faces.Length>0)throw new InvalidOperationException("仅参考网格不参与选区。");
            var unique = faces.Distinct().OrderBy(i => i).ToArray();
            int faceCount=MeshReadAccess.Data(source.Mesh).triangles.Length/3;
            if (unique.Any(i => i < 0 || i >= faceCount)) throw new InvalidOperationException("面索引越界。");
            Edit(w, "编辑区域选区");
            var selection = r.meshSelections.FirstOrDefault(s => s.sourceId == source.sourceId);
            if (selection == null) { selection = new MeshSelection { sourceId = source.sourceId }; r.meshSelections.Add(selection); }
            selection.mesh = source.Mesh; selection.topology = topology??CapsuleGeometry.Topology(source.Mesh); selection.triangles = unique;
            r.revision++;
            foreach (var b in w.sets.SelectMany(s => s.proxies).Where(b => b && b.draft.regionId == r.regionId))
            { Undo.RecordObject(b.draft, "选区依赖过期"); if(!AttackOutput.Is(b))b.draft.needsRefit = true; EditorUtility.SetDirty(b.draft); }
        }
        public static Vector3[] Snapshot(MeshSource source, Transform target)
        {
            var renderer=source.Renderer;var mesh=source.Mesh;
            if (!renderer || !mesh) throw new InvalidOperationException("网格丢失或不可读。");
            CapsuleGeometry.ValidateTransform(target); CapsuleGeometry.ValidateTransform(renderer.transform);
            if (renderer is SkinnedMeshRenderer skin) return CapsuleGeometry.Snapshot(skin, target);
            var matrix=target.worldToLocalMatrix*renderer.transform.localToWorldMatrix;
            return MeshReadAccess.Data(mesh).vertices.Select(matrix.MultiplyPoint3x4).ToArray();
        }
        public static Vector3[] Points(CharacterWorkspace w, RegionSelection r) => PointsPrepared(w,r,null);
        internal static Vector3[] PointsPrepared(CharacterWorkspace w,RegionSelection r,Func<Mesh,string> topologyReader) {
            if (!w.Root || !r.Bone || !r.Bone.IsChildOf(w.Root)) throw new InvalidOperationException("角色或区域目标丢失。");
            var points = new List<Vector3>();
            foreach (var selection in r.meshSelections.Where(s => s.triangles.Length > 0))
            {
                var source = w.sources.SingleOrDefault(s => s.sourceId == selection.sourceId);
                if(source!=null&&source.referenceOnly)continue;
                if (source == null || !source.Renderer || !source.Renderer.transform.IsChildOf(w.Root) || source.Mesh != selection.mesh || (topologyReader!=null?topologyReader(source.Mesh):CapsuleGeometry.Topology(source.Mesh)) != selection.topology)
                    throw new InvalidOperationException("网格绑定或拓扑改变；旧面集合保留，请重新选择该网格。");
                points.AddRange(CapsuleGeometry.SelectedPoints(source.Mesh, Snapshot(source, r.Bone), selection.triangles));
            }
            if (points.Count == 0) throw new InvalidOperationException("区域选区为空。");
            return points.ToArray();
        }
                public static string PoseSignature(CharacterWorkspace w, RegionSelection r)
        {
            using var stream = new System.IO.MemoryStream(); using var writer = new System.IO.BinaryWriter(stream);
            foreach (var point in Points(w, r)) { writer.Write(point.x); writer.Write(point.y); writer.Write(point.z); }
            writer.Flush(); using var sha = System.Security.Cryptography.SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(stream.ToArray()));
        }
        public static string Signature(CharacterWorkspace w, RegionSelection r) => string.Join("|", r.meshSelections.Where(s => s.triangles.Length > 0 && !w.sources.Single(m=>m.sourceId==s.sourceId).referenceOnly).Select(s => s.sourceId + ":" + CapsuleGeometry.ContentSignature(s.mesh)));
        public static CharacterBinding AddProxy(CharacterWorkspace w, ShapeSet set, RegionSelection r, ShapeKind kind)
        {
            if (!w.sets.Contains(set) || !w.regions.Contains(r) || string.IsNullOrEmpty(AssetDatabase.GetAssetPath(w))) throw new InvalidOperationException("请先保存工作集。");
            var d = ScriptableObject.CreateInstance<CapsuleDraft>(); d.name = r.name + " Shape"; d.regionId = r.regionId; d.setId = set.setId; d.shape.kind = kind; d.needsRefit = true;
            d.coveragePolicy=set.defaultCoverage;d.fitQuantile=set.defaultQuantile; if(set.profile.purpose==OutputPurpose.AttackHitBox){d.shape=new CapsuleShape{kind=kind,rotation=Quaternion.identity,radius=.25f,height=1,size=Vector3.one};d.needsRefit=false;}
            var b = ScriptableObject.CreateInstance<CharacterBinding>(); b.name = r.name + " Binding"; b.draft = d; b.workspace = w; b.targetId=w.CurrentTarget?.targetId; b.rootId = CharacterBinding.Id(w.Root); b.boneId = CharacterBinding.Id(r.Bone);
            AssetDatabase.AddObjectToAsset(d, w); AssetDatabase.AddObjectToAsset(b, w);
            Undo.RegisterCreatedObjectUndo(d, "新增形状"); Undo.RegisterCreatedObjectUndo(b, "新增绑定");
            Edit(w, "新增区域代理"); set.proxies.Add(b); AuthoringTargets.EnsureBindings(w); return b;
        }
        public static void Refit(CharacterBinding b, bool preserveAdjustments = false)
        {
            if(AttackOutput.Is(b))throw new InvalidOperationException("攻击形状只允许手动摆放，不从网格拟合。"); if(MovementHull.Is(b)){MovementHull.Refit(b,preserveAdjustments);return;}
            using var context=b.workspace.UseTarget(b.targetId);
            var w = b.workspace; var r = w.regions.Single(r => r.regionId == b.draft.regionId);
            var points = Points(w, r); RefitPrepared(b,r,points,Signature(w,r),preserveAdjustments);
        }
        internal static void RefitPrepared(CharacterBinding b,RegionSelection r,Vector3[] points,string signature,bool preserveAdjustments=false) {
            var w=b.workspace; var shape = CoverageFit.Fit(points, FitAxes.Resolve(b,points), b.draft);
            shape=NativeShapeGeometry.AdaptFit(r.Bone,shape);
            if(preserveAdjustments&&b.draft.fittedAxisSource!=b.draft.axisSource)throw new InvalidOperationException("拟合轴来源已改变，不能保留调整；请重置调整。");
            var adjusted = ShapeEditing.Refitted(b.draft.fitted, b.draft.shape, shape, preserveAdjustments); Undo.RecordObject(b.draft, "跨网格拟合"); Undo.RecordObject(b, "记录选区版本");
            b.draft.shape = adjusted; b.draft.fitted = shape; b.draft.selectionPending = false; b.draft.needsRefit = false; b.draft.contentSignature = signature; b.draft.sampledAt = DateTime.Now.ToString("s");
            b.draft.fittedAxisSource=b.draft.axisSource;
            foreach(var peer in w.AllBindings.Where(p=>p.draft==b.draft)) { Undo.RecordObject(peer,"共享形状拟合基线"); peer.poseSignature=""; peer.posePoints=(Vector3[])points.Clone();peer.regionRevision=r.revision;EditorUtility.SetDirty(peer); }
            b.boneId = CharacterBinding.Id(r.Bone); EditorUtility.SetDirty(b); EditorUtility.SetDirty(b.draft);
        }
                static void Unique(System.Collections.Generic.IEnumerable<string> ids)
        {
            var values = ids.ToArray();
            if (values.Any(string.IsNullOrEmpty) || values.Distinct().Count() != values.Length) throw new InvalidOperationException("发现重复或空身份标识，禁止自动写入。");
        }
        public static void Validate(CharacterBinding b)
        {
            var w = b.workspace;
            using var context=w.UseTarget(b.targetId);
                        Unique(w.sources.Select(s => s.sourceId)); Unique(w.regions.Select(r => r.regionId)); Unique(w.sets.Select(s => s.setId));
            Unique(w.sets.SelectMany(s => s.proxies).Select(p => p.draft.proxyId));
            Unique(w.sets.SelectMany(s => s.proxies).Select(p => p.bindingId));
            foreach (var region in w.regions) Unique(region.meshSelections.Select(s => s.sourceId));
            var set = w.sets.SingleOrDefault(s => s.setId == b.draft.setId);
            var r = w.regions.SingleOrDefault(r => r.regionId == b.draft.regionId);
            if (set == null || !set.proxies.Any(p=>p.draft==b.draft) || !w.AllBindings.Contains(b) || r == null || b.Root != w.Root || b.Bone != r.Bone) throw new InvalidOperationException("工作集绑定不一致。");
            if(set.profile.purpose==OutputPurpose.AttackHitBox){if(!b.draft.shape.IsValid)throw new InvalidOperationException("攻击形状无效。");return;} if(b.draft.selectionPending)throw new InvalidOperationException("镜像选区待绑定：请重新选择目标面并拟合。");
            var currentPoints=Points(w, r);
            var baseline=b.posePoints;
            bool samePose=baseline!=null&&baseline.Length>0 ? baseline.Length==currentPoints.Length&&baseline.Zip(currentPoints,(a,c)=>(a-c).sqrMagnitude<=1e-10f).All(equal=>equal) : b.poseSignature==PoseSignature(w,r);
            if (b.draft.needsRefit || b.regionRevision != r.revision || b.draft.contentSignature != Signature(w, r) || !samePose || !b.draft.shape.IsValid) throw new InvalidOperationException("选区或几何已改变，请重新拟合当前代理。");
        }
        public static ShapeSet CopySet(CharacterWorkspace w, ShapeSet from)
        {
            if(!w.sets.Contains(from))throw new InvalidOperationException("输出集不属于此工作集。");
            return AuthoringTransaction.Run(w,"复制输出集",()=>{
            var copy = AddSet(w); copy.name = from.name + " 副本"; copy.visible=from.visible;copy.color=from.color;copy.profile=JsonUtility.FromJson<OutputProfile>(JsonUtility.ToJson(from.profile)); copy.profile.profileId=Guid.NewGuid().ToString("N");
            copy.defaultCoverage=from.defaultCoverage;copy.defaultQuantile=from.defaultQuantile;
            foreach (var prototype in from.proxies)
            {
                var old=w.ForTarget(prototype);
                var b = AddProxy(w, copy, w.regions.Single(r => r.regionId == old.draft.regionId), old.draft.shape.kind);
                var id = b.draft.proxyId;
                EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(old.draft), b.draft);
                b.draft.proxyId = id; b.draft.setId = copy.setId; b.regionRevision = old.regionRevision; b.poseSignature = old.poseSignature; b.posePoints=old.posePoints==null?Array.Empty<Vector3>():(Vector3[])old.posePoints.Clone();
                EditorUtility.SetDirty(b.draft); EditorUtility.SetDirty(b);
                foreach(var peer in w.AllBindings.Where(p=>p!=b&&p.draft==b.draft)){Undo.RecordObject(peer,"复制集合拟合基线");peer.regionRevision=b.regionRevision;peer.poseSignature=b.poseSignature;peer.posePoints=(Vector3[])b.posePoints.Clone();EditorUtility.SetDirty(peer);}
            }
            return copy;
            });
        }
        public static void RemoveSet(CharacterWorkspace w,ShapeSet set) {
            if(!w.sets.Contains(set)||set.proxies.Count>0)throw new InvalidOperationException("请先清空此集合代理，再删除输出集。");
            Edit(w,"删除空输出集");w.sets.Remove(set);
        }
        public static void ClearSet(CharacterWorkspace w,ShapeSet set) {
            AuthoringTransaction.Run(w,"清空集合代理",()=>{foreach(var b in set.proxies.ToArray())RemoveProxy(w,set,b);return true;});
        }
        public static void RemoveProxy(CharacterWorkspace w, ShapeSet set, CharacterBinding b)
        {
            if(w.targets.Count>0) {
                var peers=w.AllBindings.Where(p=>p.draft==b.draft).ToArray();if(peers.Any(p=>p.orphanIds.Length>0||!string.IsNullOrEmpty(p.outputId)))throw new InvalidOperationException("某目标仍有输出或孤立账本，禁止移除共享代理。");
                Edit(w,"移除共享代理与空目标账本");var draft=b.draft;set.proxies.RemoveAll(p=>p.draft==draft);foreach(var target in w.targets)target.bindings.RemoveAll(p=>p.draft==draft);foreach(var peer in peers)AuthoringEditSession.DestroyOrRetain(peer);AuthoringEditSession.DestroyOrRetain(draft);return;
            }
            if(b.orphanIds.Length>0)throw new InvalidOperationException("请先显式清理孤立输出；保留恢复账本。");
            if (!string.IsNullOrEmpty(b.outputId)) throw new InvalidOperationException("已写入代理不能移除；请保留账本，后续安全清理阶段处理。");
            Edit(w, "移除代理"); set.proxies.Remove(b); AuthoringEditSession.DestroyOrRetain(b.draft); AuthoringEditSession.DestroyOrRetain(b);
        }
    }
}









