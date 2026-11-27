using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
namespace ColliderForge
{
    public static partial class WorkspaceOperations
    {
        public static int AutoSources(CharacterWorkspace w,out int ignored,Action<Renderer> prepare=null) {
            if(!w.Root)throw new InvalidOperationException("角色根丢失。");
            var excluded=new HashSet<Renderer>();var lod0=new HashSet<Renderer>();
            foreach(var group in w.Root.GetComponentsInChildren<LODGroup>(true)){
                var lods=group.GetLODs();if(lods.Length>0)foreach(var r in lods[0].renderers)lod0.Add(r);
                foreach(var lod in lods.Skip(1))foreach(var r in lod.renderers)excluded.Add(r);
            }
            excluded.ExceptWith(lod0);ignored=excluded.Count;int before=w.sources.Count;
            foreach(var r in w.Root.GetComponentsInChildren<Renderer>(true))if(!excluded.Contains(r)&&(r is SkinnedMeshRenderer||r is MeshRenderer&&r.GetComponent<MeshFilter>())){prepare?.Invoke(r);AddSource(w,r);}
            return w.sources.Count-before;
        }
        public static void RefreshReferencePose(CharacterWorkspace w) {
            foreach(var d in w.AllBindings.Where(b=>!AttackOutput.Is(b)).Select(b=>b.draft).Distinct()) {Undo.RecordObject(d,"刷新参考姿态，待拟合");d.needsRefit=true;EditorUtility.SetDirty(d);}
        }
        public static void ReferenceOnly(CharacterWorkspace w,MeshSource source,bool value) {
            Edit(w,"网格仅参考");source.referenceOnly=value;
            foreach(var r in w.regions.Where(r=>r.meshSelections.Any(s=>s.sourceId==source.sourceId))) {
                r.revision++;foreach(var d in w.AllBindings.Where(b=>b.draft.regionId==r.regionId&&!AttackOutput.Is(b)).Select(b=>b.draft).Distinct()){Undo.RecordObject(d,"参考来源变更");d.needsRefit=true;EditorUtility.SetDirty(d);}
            }
        }
        public static void SelectBone(CharacterWorkspace w,RegionSelection r,MeshSource source) {
            if(!(source.Renderer is SkinnedMeshRenderer skin))throw new InvalidOperationException("静态网格请使用全选或笔刷。");
            SetSelection(w,r,source,CapsuleGeometry.SelectTriangles(skin,r.Bone,r.weightThreshold,r.includeChildren,r.excludedBoneIds.Select(w.ResolveReference<Transform>).Where(t=>t).ToArray()));
        }
    }
    [InitializeOnLoad] public static class MeshReadAccess
    {
        sealed class Entry {public Mesh mesh;public Hash128 dependency;}
        static readonly Dictionary<string,Entry> readable=new Dictionary<string,Entry>();
        static MeshReadAccess(){AssemblyReloadEvents.beforeAssemblyReload+=Clear;}
        static void Clear(){foreach(var entry in readable.Values)if(entry.mesh)UnityEngine.Object.DestroyImmediate(entry.mesh);readable.Clear();}
        static string Key(Mesh mesh){AssetDatabase.TryGetGUIDAndLocalFileIdentifier(mesh,out string guid,out long id);return guid+":"+id;}
        public static Mesh Data(Mesh mesh) {
            if(!mesh)throw new InvalidOperationException("网格丢失。");
            if(mesh.isReadable)return mesh;
            if(readable.TryGetValue(Key(mesh),out var cached)&&cached.mesh&&cached.dependency==AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(mesh)))return cached.mesh;
            throw new InvalidOperationException("网格不可读；请确认临时开启 Read/Write 读取，或在导入设置中直接开启。");
        }
        public static T WithTemporaryRead<T>(Mesh mesh,bool confirmed,Func<Mesh,T> read) {
            if(!confirmed)throw new OperationCanceledException("未确认临时开启 Read/Write。");
            var path=AssetDatabase.GetAssetPath(mesh);var importer=AssetImporter.GetAtPath(path) as ModelImporter;
            if(!importer)throw new InvalidOperationException("临时读取仅支持模型导入器；请直接开启此网格可读。");
            bool previous=importer.isReadable;long localId;AssetDatabase.TryGetGUIDAndLocalFileIdentifier(mesh,out string guid,out localId);
            try {if(!previous){importer.isReadable=true;importer.SaveAndReimport();}
                var current=AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().Single(m=>{AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m,out string g,out long id);return id==localId;});return read(current);
            }finally {var restore=(ModelImporter)AssetImporter.GetAtPath(path);if(restore.isReadable!=previous){restore.isReadable=previous;restore.SaveAndReimport();}}
        }
        public static void Prepare(Mesh mesh,bool confirmed) {
            var key=Key(mesh);var path=AssetDatabase.GetAssetPath(mesh);
            var clone=WithTemporaryRead(mesh,confirmed,m=>UnityEngine.Object.Instantiate(m));clone.hideFlags=HideFlags.HideAndDontSave;
            if(readable.TryGetValue(key,out var old)&&old.mesh)UnityEngine.Object.DestroyImmediate(old.mesh);readable[key]=new Entry{mesh=clone,dependency=AssetDatabase.GetAssetDependencyHash(path)};
        }
    }
}
