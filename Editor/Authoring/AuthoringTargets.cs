using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ColliderForge
{
    [Serializable] public sealed class AuthoringReference { public string key, prefabObjectId; }
    [Serializable] public sealed class TargetReference { public string key, objectId; }
    [Serializable] public sealed class AuthoringTarget
    {
        public string targetId=Guid.NewGuid().ToString("N"), rootId;
        public List<TargetReference> references=new List<TargetReference>();
        public List<CharacterBinding> bindings=new List<CharacterBinding>();
    }
    public partial class CharacterWorkspace
    {
        public string prefabGuid, activeTargetId;
        public string[] copiedFromRoots=Array.Empty<string>();
        public List<AuthoringReference> references=new List<AuthoringReference>();
        public List<AuthoringTarget> targets=new List<AuthoringTarget>();
        [NonSerialized] string scopedTargetId;
        public AuthoringTarget CurrentTarget { get {var matches=targets.Where(t=>t.targetId==(scopedTargetId??activeTargetId)).ToArray();return matches.Length==1?matches[0]:null;} }
        public IEnumerable<CharacterBinding> AllBindings => sets.SelectMany(s=>s.proxies).Concat(targets.SelectMany(t=>t.bindings)).Where(b=>b).Distinct();
        public IEnumerable<CharacterBinding> ActiveBindings => sets.SelectMany(s=>s.proxies).Select(p=>ForTarget(p));
        protected virtual void OnEnable() => AttachReferences();
        public void AttachReferences() { foreach(var s in sources)s.workspace=this;foreach(var r in regions)r.workspace=this; }
        sealed class TargetScope : IDisposable
        {
            readonly CharacterWorkspace w; readonly string previous;
            public TargetScope(CharacterWorkspace w,string id){this.w=w;previous=w.scopedTargetId;w.scopedTargetId=id;w.AttachReferences();}
            public void Dispose(){w.scopedTargetId=previous;}
        }
        public IDisposable UseTarget(string id) => new TargetScope(this,id??"");
        public T ResolveReference<T>(string key) where T:Object
        {
            if(CurrentTarget==null)return CharacterBinding.Resolve<T>(key);
            var entries=CurrentTarget.references.Where(x=>x.key==key).ToArray();
            return entries.Length==1?CharacterBinding.Resolve<T>(entries[0].objectId):null;
        }
        public string ReferenceId(Object value)
        {
            if(!value)return "";
            var id=CharacterBinding.Id(value);
            if(CurrentTarget==null)return id;
            var known=CurrentTarget.references.Where(x=>x.objectId==id).ToArray();
            if(known.Length>1)throw new InvalidOperationException("引用身份歧义，请显式恢复。");
            if(known.Length==1)return known[0].key;
            var sourceId=AuthoringTargets.SourceIdentity(value,AssetDatabase.GUIDToAssetPath(prefabGuid));
            var reference=new AuthoringReference{key=id,prefabObjectId=sourceId};references.Add(reference);
            foreach(var target in targets) {
                var candidate=target==CurrentTarget?value:AuthoringTargets.FindSourceObject(CharacterBinding.Resolve<Transform>(target.rootId),sourceId,AssetDatabase.GUIDToAssetPath(prefabGuid));
                if(candidate)target.references.Add(new TargetReference{key=id,objectId=CharacterBinding.Id(candidate)});
            }
            EditorUtility.SetDirty(this);return id;
        }
        public CharacterBinding ForTarget(CharacterBinding prototype)
        {
            if(!prototype||CurrentTarget==null||prototype.targetId==CurrentTarget.targetId)return prototype;
            return CurrentTarget.bindings.SingleOrDefault(b=>b&&b.draft==prototype.draft);
        }
    }
    public static class AuthoringTargets
    {
        [ThreadStatic] static Dictionary<(Transform root,string path),(Object value,string source)[]> sourceLookup;
        sealed class SourceLookupScope : IDisposable {
            readonly Dictionary<(Transform root,string path),(Object value,string source)[]> previous;
            public SourceLookupScope(){previous=sourceLookup;if(previous==null)sourceLookup=new Dictionary<(Transform root,string path),(Object value,string source)[]>();}
            public void Dispose(){sourceLookup=previous;}
        }
        public static string PrefabPath(Transform root)
        {
            if(!root)return "";
            var stage=PrefabStageUtility.GetPrefabStage(root.gameObject);
            if(stage!=null)return stage.assetPath;
            if(root.gameObject.scene.path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))return root.gameObject.scene.path;
            return EditorUtility.IsPersistent(root)?AssetDatabase.GetAssetPath(root):PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root.gameObject);
        }
        internal static string SourceIdentity(Object value,string path)
        {
            if(!value||string.IsNullOrEmpty(path))return "";
            if(EditorUtility.IsPersistent(value)&&AssetDatabase.GetAssetPath(value)==path)return CharacterBinding.Id(value);
            var source=PrefabUtility.GetCorrespondingObjectFromSourceAtPath(value,path);
            if(source)return CharacterBinding.Id(source);
            // A Variant stage is an unpacked editing context. Resolve its persistent
            // variant component by localFileId before asking Unity for its Base source.
            var valueId=GlobalObjectId.GetGlobalObjectIdSlow(value);
            var ownPath=AssetDatabase.GUIDToAssetPath(valueId.assetGUID.ToString());
            if(!EditorUtility.IsPersistent(value)&&!string.IsNullOrEmpty(ownPath)) {
                var assetRoot=AssetDatabase.LoadAssetAtPath<GameObject>(ownPath);
                var counterpart=Objects(assetRoot?assetRoot.transform:null).Where(x=>x.GetType()==value.GetType()&&GlobalObjectId.GetGlobalObjectIdSlow(x).targetObjectId==valueId.targetObjectId).ToArray();
                if(counterpart.Length==0){var original=PrefabUtility.GetCorrespondingObjectFromOriginalSource(value);if(original)counterpart=Objects(assetRoot?assetRoot.transform:null).Where(x=>x.GetType()==value.GetType()&&PrefabUtility.GetCorrespondingObjectFromOriginalSource(x)==original).ToArray();}
                if(counterpart.Length==1){if(ownPath==path)return CharacterBinding.Id(counterpart[0]);var inherited=PrefabUtility.GetCorrespondingObjectFromSourceAtPath(counterpart[0],path);if(inherited)return CharacterBinding.Id(inherited);}
            }
            // Stage/LoadPrefabContents objects retain GUID/localFileId with a different identifierType.
            var gid=GlobalObjectId.GetGlobalObjectIdSlow(value);
            if(gid.assetGUID.ToString()==AssetDatabase.AssetPathToGUID(path)&&gid.targetObjectId!=0)
                return "file:"+gid.assetGUID+":"+gid.targetObjectId+":"+gid.targetPrefabId+":"+value.GetType().FullName;
            return "";
        }
        static bool SameSource(string a,string b)
        {
            if(a==b)return !string.IsNullOrEmpty(a);
            string Normalize(string id){if(GlobalObjectId.TryParse(id,out var g))return g.assetGUID+":"+g.targetObjectId+":"+g.targetPrefabId;return id.StartsWith("file:")?string.Join(":",id.Split(':').Skip(1).Take(3)):id;}
            return !string.IsNullOrEmpty(a)&&!string.IsNullOrEmpty(b)&&Normalize(a)==Normalize(b);
        }
        static IEnumerable<Object> Objects(Transform root)
        {
            if(!root)yield break;
            foreach(var t in root.GetComponentsInChildren<Transform>(true)) {
                yield return t.gameObject;
                foreach(var c in t.GetComponents<Component>())if(c)yield return c;
            }
        }
        internal static Object FindSourceObject(Transform root,string sourceId,string path)
        {
            if(string.IsNullOrEmpty(sourceId))return null;
            if(sourceLookup!=null){
                var key=(root,path);
                if(!sourceLookup.TryGetValue(key,out var table)){table=Objects(root).Select(x=>(x,SourceIdentity(x,path))).ToArray();sourceLookup[key]=table;}
                var exact=table.Where(x=>SameSource(x.source,sourceId)).ToArray();return exact.Length==1?exact[0].value:null;
            }
            var matches=Objects(root).Where(x=>SameSource(SourceIdentity(x,path),sourceId)).ToArray();
            return matches.Length==1?matches[0]:null;
        }
        public static CharacterWorkspace Find(Transform root)
        {
            var path=PrefabPath(root);var guid=AssetDatabase.AssetPathToGUID(path);var id=root?CharacterBinding.Id(root):"";
            var matches=AssetDatabase.FindAssets("t:CharacterWorkspace").Select(g=>AssetDatabase.LoadAssetAtPath<CharacterWorkspace>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(w=>w&&(!string.IsNullOrEmpty(guid)?w.prefabGuid==guid:w.rootId==id||w.targets.Any(t=>t.rootId==id))).ToArray();
            if(matches.Length>1)throw new InvalidOperationException("多个工作集认领同一目标，请先为复制工作集重建全部身份。");
            return matches.SingleOrDefault();
        }
        public static CharacterWorkspace CreateOrFind(Transform root,string assetPath)
        {
            if(!root||EditorUtility.IsPersistent(root)||string.IsNullOrEmpty(root.gameObject.scene.path))throw new InvalidOperationException("请先保存场景，或在Prefab模式打开可编辑角色。");
            var existing=Find(root);if(existing){Bind(existing,root);return existing;}
            if(!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(assetPath)))throw new InvalidOperationException("工作集路径已存在，禁止覆盖。");
            var w=ScriptableObject.CreateInstance<CharacterAuthoringAsset>();w.rootId=CharacterBinding.Id(root);w.prefabGuid=AssetDatabase.AssetPathToGUID(PrefabPath(root));
            AssetDatabase.CreateAsset(w,assetPath);Bind(w,root);WorkspaceOperations.AddSet(w);return w;
        }
        public static AuthoringTarget Bind(CharacterWorkspace w,Transform root)
        {
            // One synchronous mapping transaction: index exact prefab identities
            // once, instead of rescanning every hierarchy for every reference.
            // The table is discarded before any user event/import can change it.
            using var sourceScope=new SourceLookupScope();
            if(!w||!root||EditorUtility.IsPersistent(root)||string.IsNullOrEmpty(root.gameObject.scene.path))throw new InvalidOperationException("目标必须是已保存场景或Prefab内容。");
            string path=PrefabPath(root),guid=AssetDatabase.AssetPathToGUID(path);
            if(!string.IsNullOrEmpty(w.prefabGuid)&&w.prefabGuid!=guid)throw new InvalidOperationException("目标不是此工作集的Prefab；请显式复制并重建身份。");
            Undo.RecordObject(w,"绑定角色目标");w.AttachReferences();
            if(w.targets.Count==0) {
                var original=CharacterBinding.Resolve<Transform>(w.rootId);
                if(!original)throw new InvalidOperationException("旧根节点丢失，请先显式恢复。");
                w.prefabGuid=AssetDatabase.AssetPathToGUID(PrefabPath(original));
                var initial=new AuthoringTarget{rootId=w.rootId};w.targets.Add(initial);w.activeTargetId=initial.targetId;
                foreach(var obj in Objects(original))w.ReferenceId(obj);
                foreach(var b in w.sets.SelectMany(s=>s.proxies)){Undo.RecordObject(b,"登记原目标");b.targetId=initial.targetId;EditorUtility.SetDirty(b);}
            }
            var id=CharacterBinding.Id(root);var target=w.targets.SingleOrDefault(t=>t.rootId==id);
            if(target==null) {
                if(string.IsNullOrEmpty(w.prefabGuid)||w.prefabGuid!=guid)throw new InvalidOperationException("不同场景角色必须显式恢复映射，禁止按名称认领。");
                target=new AuthoringTarget{rootId=id};
                foreach(var reference in w.references) {
                    var candidate=FindSourceObject(root,reference.prefabObjectId,path);
                    if(candidate)target.references.Add(new TargetReference{key=reference.key,objectId=CharacterBinding.Id(candidate)});
                }
                w.targets.Add(target);
            }
            w.activeTargetId=target.targetId;EnsureBindings(w);RefreshInheritedOutputs(w,target);EditorUtility.SetDirty(w);return target;
        }
        public static void EnsureBindings(CharacterWorkspace w)
        {
            foreach(var target in w.targets)foreach(var prototype in w.sets.SelectMany(s=>s.proxies)) {
                if(prototype.targetId==target.targetId||target.bindings.Any(b=>b&&b.draft==prototype.draft))continue;
                using var scope=w.UseTarget(target.targetId);
                var region=w.regions.Single(r=>r.regionId==prototype.draft.regionId);
                var b=ScriptableObject.CreateInstance<CharacterBinding>();b.name=prototype.name+" 目标";b.workspace=w;b.targetId=target.targetId;b.draft=prototype.draft;
                b.rootId=target.rootId;b.boneId=region.Bone?CharacterBinding.Id(region.Bone):"";b.regionRevision=prototype.regionRevision;b.posePoints=(Vector3[])prototype.posePoints.Clone();b.poseSignature=prototype.poseSignature;
                AssetDatabase.AddObjectToAsset(b,w);Undo.RegisterCreatedObjectUndo(b,"新增独立输出账本");target.bindings.Add(b);EditorUtility.SetDirty(b);EditorUtility.SetDirty(w);
            }
        }
        public static void ConfirmInstance(CharacterWorkspace w,bool confirmed) { foreach(var b in w.ActiveBindings)if(b)b.instanceWriteConfirmed=confirmed; }
        static bool AssetIdentity(string id,string guid)=>GlobalObjectId.TryParse(id,out var value)&&value.assetGUID.ToString()==guid;
        public static string MapPrefabReference(CharacterBinding target,string id)
        {
            if(string.IsNullOrEmpty(id))return id;
            var mapped=FindSourceObject(target.Root,id,PrefabPath(target.Root));return mapped?CharacterBinding.Id(mapped):id;
        }
        public static bool OwnsInheritedComponent(CharacterBinding b,Component component)
        {
            if(string.IsNullOrEmpty(b.inheritedBindingId)||!b.workspace||!component)return false;
            var source=b.workspace.AllBindings.SingleOrDefault(x=>x.bindingId==b.inheritedBindingId&&x.draft==b.draft);
            if(!source||!AssetIdentity(source.rootId,b.workspace.prefabGuid))return false;
            var sourceCollider=CharacterBinding.Resolve<Collider>(source.outputId);if(!sourceCollider)return false;
            var corresponding=PrefabUtility.GetCorrespondingObjectFromSourceAtPath(component,PrefabPath(b.Root));
            return corresponding&&SameSource(SourceIdentity(corresponding.gameObject,PrefabPath(b.Root)),SourceIdentity(sourceCollider.gameObject,PrefabPath(b.Root)));
        }
        static void RefreshInheritedOutputs(CharacterWorkspace w,AuthoringTarget target)
        {
            var root=CharacterBinding.Resolve<Transform>(target.rootId);if(!IsInstance(root))return;
            foreach(var b in w.ActiveBindings.Where(b=>b&&string.IsNullOrEmpty(b.outputId)&&!b.requiresRetarget)) {
                var sources=w.AllBindings.Where(s=>s!=b&&s.draft==b.draft&&AssetIdentity(s.rootId,w.prefabGuid)&&!string.IsNullOrEmpty(s.outputId)&&!string.IsNullOrEmpty(s.lastApplied)).ToArray();
                if(sources.Length!=1)continue;
                var source=sources[0];if(AttackOutput.HasLedger(source)){var data=FindSourceObject(root,source.outputId,PrefabPath(root)) as Runtime.CFHitBoxGroup;if(data&&data.transform.parent==b.Root)AttackOutput.Inherit(source,b,data);continue;} var output=FindSourceObject(root,source.outputId,PrefabPath(root)) as Collider;
                if(output&&output.transform.parent==b.Bone)CapsuleWriter.InheritPrefabLedger(source,b,output);
            }
        }
        public static bool IsInstance(Transform root)=>root&&!EditorUtility.IsPersistent(root)&&PrefabStageUtility.GetPrefabStage(root.gameObject)==null&&!root.gameObject.scene.path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase)&&PrefabUtility.IsPartOfPrefabInstance(root);
        public static string BasePath(Transform root,Transform bone)
        {
            var path=PrefabPath(root);var asset=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if(!asset||PrefabUtility.GetPrefabAssetType(asset)!=PrefabAssetType.Variant)return "";
            var source=PrefabUtility.GetCorrespondingObjectFromSource(asset);
            var basePath=AssetDatabase.GetAssetPath(source);
            return !string.IsNullOrEmpty(SourceIdentity(bone,basePath))?basePath:"";
        }
        public static void ValidateWrite(CharacterBinding b,bool detachedOutputOperation=false)
        {
            if(b.workspace&&b.workspace.copiedFromRoots.Contains(b.rootId))throw new InvalidOperationException("复制工作集禁止写入原角色，请显式指定新角色。");
            if(b.requiresRetarget)throw new InvalidOperationException("复制工作集尚未指定新角色。请显式恢复新根节点、来源与骨骼，禁止改动原角色。");
            if(IsInstance(b.Root)&&!b.instanceWriteConfirmed)throw new InvalidOperationException("默认写入Prefab资产；请在Prefab模式打开，或勾选“仅写入此实例”。");
            if(!string.IsNullOrEmpty(BasePath(b.Root,b.Bone))&&!b.variantWriteConfirmed)throw new InvalidOperationException("写入会成为 Variant 覆盖，建议在 Base 写入。请先确认或打开 Base。");
            if(PrefabUtility.IsPartOfModelPrefab(b.Root)&&EditorUtility.IsPersistent(b.Root))throw new InvalidOperationException("模型Prefab只读，请创建包装Prefab。");
            if(!b.workspace||b.workspace.targets.Count==0)return;
            var w=b.workspace;
            var bindings=detachedOutputOperation?w.AllBindings.Concat(w.detachedOutputBindings):w.AllBindings;
            if(w.targets.Count(t=>t.targetId==b.targetId)!=1||bindings.Count(x=>x.bindingId==b.bindingId)!=1)throw new InvalidOperationException("目标或绑定身份重复，禁止写入。");
        }
        public static string CreateWrapper(GameObject model,string path)
        {
            if(!model||PrefabUtility.GetPrefabAssetType(model)!=PrefabAssetType.Model)throw new InvalidOperationException("请选择模型Prefab资产。");
            if(!path.StartsWith("Assets/",StringComparison.Ordinal)||!path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase)||!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path)))throw new InvalidOperationException("请选择未占用的Assets内Prefab路径。");
            var scene=EditorSceneManager.NewPreviewScene();var wrapper=new GameObject(model.name+" Wrapper");UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(wrapper,scene);
            try {var child=(GameObject)PrefabUtility.InstantiatePrefab(model,scene);child.transform.SetParent(wrapper.transform,false);PrefabUtility.SaveAsPrefabAsset(wrapper,path,out bool success);if(!success)throw new InvalidOperationException("包装Prefab保存失败。");return path;}
            finally{EditorSceneManager.ClosePreviewScene(scene);}
        }
    }
}
