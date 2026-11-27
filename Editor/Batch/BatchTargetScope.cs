using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ColliderForge {
// Opens only the exact asset GUID recorded in a target. No name lookup, Bind or
// activeTargetId mutation. Existing loaded contexts remain owned by the user.
public sealed class BatchTargetScope : IDisposable {
    readonly List<GameObject> prefabs=new List<GameObject>();
    readonly List<Scene> scenes=new List<Scene>();
    readonly Scene active=SceneManager.GetActiveScene();
    readonly UnityEngine.Object[] selection=Selection.objects;
    public readonly string[] paths;
    public BatchTargetScope(CharacterWorkspace w,bool writing) {
        try {
            var ids=w.targets.Count>0?w.targets.Select(t=>t.rootId):new[]{w.rootId};
            paths=ids.Select(PathFor).Distinct().ToArray();
            if(writing&&AuthoringPersistence.IsDirty(w))throw new InvalidOperationException("工作集含未保存编辑；批量不会自动保存已有草稿。");
            foreach(var path in paths) {
                var stage=PrefabStageUtility.GetCurrentPrefabStage();
                var loaded=Enumerable.Range(0,SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Where(s=>s.path==path&&s.isLoaded).ToArray();
                var contents=Resources.FindObjectsOfTypeAll<Transform>().Where(t=>!EditorUtility.IsPersistent(t)&&t.parent==null&&t.gameObject.scene.path==path).ToArray();
                if(writing) {
                    AuthoringPersistence.RequireWritable(path);
                    if(loaded.Any(s=>s.isDirty)||contents.Any(t=>t.gameObject.scene.isDirty)||stage!=null&&stage.assetPath==path&&stage.scene.isDirty)
                        throw new InvalidOperationException("目标含用户未保存编辑，未写入："+path);
                    if(path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase)&&AssetDatabase.LoadAllAssetsAtPath(path).Any(EditorUtility.IsDirty))throw new InvalidOperationException("目标资产含未保存编辑："+path);
                }
                if(path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase)) {
                    if(contents.Length==0)prefabs.Add(PrefabUtility.LoadPrefabContents(path));
                } else if(path.EndsWith(".unity",StringComparison.OrdinalIgnoreCase)) {
                    if(loaded.Length==0)scenes.Add(EditorSceneManager.OpenScene(path,OpenSceneMode.Additive));
                } else throw new InvalidOperationException("目标不是可编辑Prefab或场景："+path);
            }
            foreach(var id in ids) {
                var root=CharacterBinding.Resolve<Transform>(id);
                if(!root||EditorUtility.IsPersistent(root))throw new InvalidOperationException("目标精确身份失效，未按同名对象接管："+id);
            }
            if(active.IsValid()&&active.isLoaded)SceneManager.SetActiveScene(active);
        } catch {Dispose();throw;}
    }
    public static string PathFor(string id) {
        if(!GlobalObjectId.TryParse(id,out var gid)||gid.targetObjectId==0)throw new InvalidOperationException("无效目标身份："+id);
        var path=AssetDatabase.GUIDToAssetPath(gid.assetGUID.ToString());
        if(string.IsNullOrEmpty(path)||!File.Exists(path))throw new InvalidOperationException("目标资产丢失："+id);
        return path;
    }
    public void Dispose() {
        foreach(var p in prefabs)if(p)PrefabUtility.UnloadPrefabContents(p);prefabs.Clear();
        foreach(var s in scenes)if(s.IsValid()&&s.isLoaded)EditorSceneManager.CloseScene(s,true);scenes.Clear();
        if(active.IsValid()&&active.isLoaded)SceneManager.SetActiveScene(active);
        Selection.objects=selection.Where(x=>x).ToArray();
    }
}
}

