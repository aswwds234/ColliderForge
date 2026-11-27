using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;
namespace ColliderForge {
// Only saved batch transactions defer creation records. Unity captures local
// fileID hints when the unique Created record is registered after first save.
internal sealed class SavedCreationScope:IDisposable {
    static SavedCreationScope current;
    static readonly MethodInfo componentCreation=typeof(Undo).GetMethod("RecordCreatedObject",BindingFlags.Static|BindingFlags.NonPublic,null,new[]{typeof(Object),typeof(string)},null);
    static readonly MethodInfo clearScene=typeof(EditorSceneManager).GetMethod("ClearSceneDirtiness",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public,null,new[]{typeof(Scene)},null);
    internal static Action BeforeInitialize;
    internal static Action<int> AfterRegister;
    readonly List<Object> created=new List<Object>();
    readonly HashSet<GameObject> componentOwners=new HashSet<GameObject>();
    bool committed,disposed;
    public SavedCreationScope(){if(componentCreation==null||componentCreation.ReturnType!=typeof(void))throw new NotSupportedException("当前Unity不支持唯一组件Creation记录。");if(clearScene==null||clearScene.ReturnType!=typeof(void))throw new NotSupportedException("当前Unity不支持明确场景的保存状态恢复。");BeforeInitialize?.Invoke();if(current!=null)throw new InvalidOperationException("Nested saved creation scope");current=this;}
    public static void RegisterCreated(GameObject go,string label){if(current==null)Undo.RegisterCreatedObjectUndo(go,label);else current.Track(go);}
    void Track(Object obj){if(obj&&!created.Contains(obj))created.Add(obj);}
    static bool New(Object obj)=>current!=null&&obj&&(current.created.Contains(obj)||obj is Component c&&current.created.Contains(c.gameObject));
    public static void RecordObject(Object obj,string label){if(!New(obj))Undo.RecordObject(obj,label);}
    public static void RecordObjects(Object[] objects,string label){var existing=objects.Where(o=>!New(o)).ToArray();if(existing.Length>0)Undo.RecordObjects(existing,label);}
    public static void RegisterCompleteObjectUndo(Object obj,string label){if(!New(obj))Undo.RegisterCompleteObjectUndo(obj,label);}
    public static void RegisterCompleteObjectUndo(Object[] objects,string label){var existing=objects.Where(o=>!New(o)).ToArray();if(existing.Length>0)Undo.RegisterCompleteObjectUndo(existing,label);}
    public static void SetTransformParent(Transform child,Transform parent,string label){if(New(child))child.SetParent(parent,true);else Undo.SetTransformParent(child,parent,label);}
    public static T AddComponent<T>(GameObject go) where T:Component =>(T)AddComponent(go,typeof(T));
    public static Component AddComponent(GameObject go,Type type){
        if(current==null)return Undo.AddComponent(go,type);
        if(!New(go)&&current.componentOwners.Add(go))Undo.RegisterCompleteObjectUndo(go,"ColliderForge 新增组件前对象状态");
        var before=new HashSet<Component>(go.GetComponents<Component>());
        try{return go.AddComponent(type);}finally{foreach(var c in go.GetComponents<Component>())if(c&&!before.Contains(c))current.Track(c);}
    }
    public void Commit(string label){
        var gameObjects=new HashSet<GameObject>(created.OfType<GameObject>().Where(g=>g));
        bool InCreatedHierarchy(Transform t){for(;t;t=t.parent)if(gameObjects.Contains(t.gameObject))return true;return false;}
        var roots=created.Where(o=>o).Where(o=>o is GameObject g?!InCreatedHierarchy(g.transform.parent):o is Component c&&!InCreatedHierarchy(c.transform)).ToArray();
        var scenes=roots.Select(o=>o is GameObject g?g.scene:((Component)o).gameObject.scene).Where(s=>s.IsValid()&&s.isLoaded).Distinct().ToArray();
        if(scenes.Any(s=>s.isDirty))throw new InvalidOperationException("保存后目标仍含未保存修改，未登记持久Creation。");
        int registered=0;foreach(var obj in roots){if(obj is GameObject)Undo.RegisterCreatedObjectUndo(obj,label);else componentCreation.Invoke(null,new object[]{obj,label});AfterRegister?.Invoke(++registered);}
        Undo.FlushUndoRecordObjects();
        foreach(var scene in scenes)clearScene.Invoke(null,new object[]{scene});
        committed=true;
    }
    public void RollbackCreated(){
        if(committed)return;
        for(int i=created.Count-1;i>=0;i--)if(created[i])Object.DestroyImmediate(created[i]);
        created.Clear();
    }
    public void Dispose(){if(disposed)return;disposed=true;try{RollbackCreated();}finally{if(current==this)current=null;}}
}
}
