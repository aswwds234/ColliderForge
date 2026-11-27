using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace ColliderForge {
// Runtime menu descriptors only. Never removes Unity's native Undo menu object,
// changes a shortcut profile, writes a .mode file, or clears native history.
[InitializeOnLoad]
internal static class PersistentUndoRoute {
    const string Key="ColliderForge.PersistentUndoRoute";
    const string AliasMode="colliderforge_undo_commands";
    const string Alias="ColliderForgePersistentUndo/";
    const BindingFlags Static=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    const BindingFlags Instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly Type Mode=typeof(Editor).Assembly.GetType("UnityEditor.ModeService");
    static readonly Type Menus=typeof(Editor).Assembly.GetType("UnityEditor.MenuService");
    static readonly Type Shortcuts=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("UnityEditor.ShortcutManagement.ShortcutIntegration")).FirstOrDefault(t=>t!=null);
    static readonly PropertyInfo Modes=Mode?.GetProperty("modes",Static);
    static readonly MethodInfo SetIndex=Mode?.GetMethod("SetModeIndex",Static);
    static readonly MethodInfo CreateEntry=Mode?.GetMethod("CreateEntry",Static);
    static readonly MethodInfo RebuildMenus=typeof(EditorUtility).GetMethod("RebuildAllMenus",Static,null,Type.EmptyTypes,null);
    static readonly MethodInfo Panels=typeof(EditorWindow).GetMethod("UpdateWindowMenuListing",Static,null,Type.EmptyTypes,null);
    static readonly MethodInfo LayoutMenu=typeof(Editor).Assembly.GetType("UnityEditor.WindowLayout")?.GetMethod("UpdateWindowLayoutMenu",Static,null,Type.EmptyTypes,null);
    static readonly MethodInfo Records=typeof(Undo).GetMethod("GetRecords",Static,null,new[]{typeof(List<string>),typeof(List<string>)},null);
    static readonly MethodInfo HasUndo=typeof(Undo).GetMethod("HasUndo",Static,null,Type.EmptyTypes,null);
    static readonly MethodInfo HasRedo=typeof(Undo).GetMethod("HasRedo",Static,null,Type.EmptyTypes,null);
    static readonly FieldInfo Cache=Menus?.GetField("s_MenusFromModeFile",Static);
    static readonly MethodInfo MenuItems=typeof(Menu).GetMethod("GetMenuItems",Static,null,new[]{typeof(string),typeof(bool),typeof(bool)},null);
    static readonly MethodInfo MenuNames=typeof(Menu).GetMethod("GetMenuItemDefaultShortcuts",Static);
    static readonly MethodInfo ValidateMenu=typeof(EditorApplication).GetMethod("ValidateMenuItem",Static,null,new[]{typeof(string)},null);
    static readonly EventInfo MenusChanged=typeof(Menu).GetEvent("menuChanged",Static);
    static State state;
    static IDictionary original,installed;
    static bool changing;
    static bool probing;
    static Delegate modeChanged;
    static int undoValidation,redoValidation;
    internal static Action BeforeCapabilities;
    internal static Action BeforeRebuild;
    internal static string LastError {get;private set;}
    internal static bool Active=>state!=null;
    internal static string CurrentId=>(string)Mode.GetProperty("currentId",Static).GetValue(null);
    [Serializable] sealed class State {public string baseId,routeId;public Value original,installed;public bool recovery,transient;}
    // Preserve every JSON descriptor key and value, including unknown sections.
    [Serializable] sealed class Value {
        public string key,kind,text;public double number;public bool boolean;public Value[] children;
        public static Value Pack(object value,string key=null){
            var n=new Value{key=key};
            if(value==null)n.kind="null";
            else if(value is IDictionary map){if(value.GetType()!=typeof(Hashtable)&&value.GetType()!=typeof(Dictionary<string,object>))throw new NotSupportedException("模式描述符字典类型不支持："+value.GetType().FullName);n.kind=value is Hashtable?"map":"dictionary";n.children=map.Keys.Cast<object>().Select(k=>{if(!(k is string))throw new NotSupportedException("模式描述符包含非字符串键。");return Pack(map[k],(string)k);}).ToArray();}
            else if(value is IList list){if(value.GetType()!=typeof(ArrayList)&&value.GetType()!=typeof(List<object>)&&value.GetType()!=typeof(object[]))throw new NotSupportedException("模式描述符列表类型不支持："+value.GetType().FullName);n.kind=value is object[]?"array":value is ArrayList?"list":"genericList";n.children=list.Cast<object>().Select(v=>Pack(v)).ToArray();}
            else if(value is string s){n.kind="string";n.text=s;}
            else if(value is bool b){n.kind="bool";n.boolean=b;}
            else if(value is double d){n.kind="number";n.number=d;}
            else throw new NotSupportedException("模式描述符包含不支持的运行时值："+value.GetType().FullName);
            return n;
        }
        public object Unpack(){switch(kind){case "map":case "dictionary":IDictionary map=kind=="map"?(IDictionary)new Hashtable():new Dictionary<string,object>();foreach(var n in children)map[n.key]=n.Unpack();return map;case "array":return children.Select(n=>n.Unpack()).ToArray();case "list":case "genericList":IList list=kind=="list"?(IList)new ArrayList():new List<object>();foreach(var n in children)list.Add(n.Unpack());return list;case "string":return text;case "bool":return boolean;case "number":return number;case "null":return null;default:throw new InvalidOperationException("持久撤销菜单恢复状态失效。");}}
    }
    static PersistentUndoRoute(){
        if(Application.isBatchMode||AssetDatabase.IsAssetImportWorkerProcess())return;
        var saved=SessionState.GetString(Key,"");if(string.IsNullOrEmpty(saved))return;
        var prior=JsonUtility.FromJson<State>(saved);
        try{Capabilities();if(!HasOwnedHistory()){SessionState.EraseString(Key);return;}if(CurrentId==prior.routeId&&prior.routeId!=prior.baseId)SetCurrent(prior.baseId);Install();Subscribe();}
        catch(Exception e){
            // A changed plugin descriptor must not expose live guards to the
            // native command after reload. Reuse the last verified menus in a
            // separate runtime context; never overwrite the new base descriptor.
            var baseId=CurrentId;original=Data(Entries.Cast<object>().Single(x=>Id(x)==baseId));installed=(IDictionary)prior.installed.Unpack();
            state=new State{baseId=baseId,routeId="colliderforge_undo_recovery_"+Guid.NewGuid().ToString("N"),original=prior.original,installed=prior.installed,recovery=true};RestoreInstalled();Subscribe();
            LastError="当前模式变更后无法重新接入持久撤销，已启用上次兼容菜单的临时恢复上下文："+e.Message;Debug.LogWarning(LastError);
        }
    }
    [MenuItem(Alias+"Undo %z",editorModes=new[]{AliasMode})] static void UndoCommand()=>Dispatch(false);
    [MenuItem(Alias+"Redo %y",editorModes=new[]{AliasMode})] static void RedoCommand()=>Dispatch(true);
    [MenuItem(Alias+"Undo %z",true,editorModes=new[]{AliasMode})] static bool UndoValid(){undoValidation++;return Valid(false);}
    [MenuItem(Alias+"Redo %y",true,editorModes=new[]{AliasMode})] static bool RedoValid(){redoValidation++;return Valid(true);}
    static bool Valid(bool redo)=>Active&&!changing&&!PersistentBatchUndo.IsPending&&!Undo.isProcessing&&(bool)(redo?HasRedo:HasUndo).Invoke(null,null);
    static void Dispatch(bool redo){if(!Active||changing)return;if(!PersistentBatchUndo.TryHandleNativeCommand(redo)){if(redo)Undo.PerformRedo();else Undo.PerformUndo();}ReleaseIfUnused();}
    internal static IDisposable Enter(){
        if(Application.isBatchMode)return new Lease();
        Capabilities();
        if(!Active){try{Install();Subscribe();}catch{if(Active)Restore();throw;}}
        else if(!IsInstalled())ModeChanged<object>(null);
        if(state.recovery)throw new InvalidOperationException("当前处于持久撤销恢复菜单；请先切换到兼容编辑模式，本次修改未保存。");
        return new Lease();
    }
    sealed class Lease:IDisposable {public void Dispose(){if(!Application.isBatchMode)ReleaseIfUnused();}}
    static void Capabilities(){
        BeforeCapabilities?.Invoke();
        if(Mode==null||Modes==null||SetIndex==null||CreateEntry==null||RebuildMenus==null||Panels==null||LayoutMenu==null||Records==null||Cache==null||MenuItems==null||MenuNames==null||ValidateMenu?.ReturnType!=typeof(bool)||MenusChanged?.GetAddMethod(true)==null||MenusChanged.GetRemoveMethod(true)==null||HasUndo?.ReturnType!=typeof(bool)||HasRedo?.ReturnType!=typeof(bool)||Shortcuts==null)
            throw new NotSupportedException("当前Unity缺少持久撤销菜单所需接口，未保存本次修改。");
        var controller=Shortcuts.GetProperty("instance",Static)?.GetValue(null);if(controller==null||controller.GetType().GetMethod("RebuildShortcuts",Instance,null,Type.EmptyTypes,null)==null)throw new NotSupportedException("快捷键路由重建接口不可用。");
        foreach(var name in new[]{"Undo","Redo"})if(!ShortcutManager.instance.GetAvailableShortcutIds().Contains("Main Menu/Edit/"+name))throw new NotSupportedException("当前模式缺少原生撤销快捷键标识："+name);
    }
    static Array Entries=>(Array)Modes.GetValue(null);
    static string Id(object entry)=>(string)entry.GetType().GetField("id",Instance).GetValue(entry);
    static IDictionary Data(object entry)=>(IDictionary)entry.GetType().GetField("data",Instance).GetValue(entry);
    static bool CurrentContext=>Active&&CurrentId==(state.transient?state.baseId:state.routeId);
    static bool DescriptorIntact()=>Entries.Cast<object>().Any(e=>Id(e)==state.routeId&&ReferenceEquals(Data(e),installed))&&(!state.transient||Entries.Cast<object>().Any(e=>Id(e)==state.baseId&&ReferenceEquals(Data(e),original)));
    static bool AliasesActive(){if(probing)return false;probing=true;try{int u=undoValidation,r=redoValidation;ValidateMenu.Invoke(null,new object[]{"Edit/Undo"});ValidateMenu.Invoke(null,new object[]{"Edit/Redo"});return undoValidation!=u&&redoValidation!=r;}finally{probing=false;}}
    static bool IsInstalled()=>CurrentContext&&DescriptorIntact()&&AliasesActive();
    static void SetData(string id,IDictionary data){var entries=Entries;for(int i=0;i<entries.Length;i++){var entry=entries.GetValue(i);if(Id(entry)!=id)continue;entry.GetType().GetField("data",Instance).SetValue(entry,data);entries.SetValue(entry,i);Modes.SetValue(null,entries);return;}throw new InvalidOperationException("原编辑模式已移除："+id);}
    static void SetCurrent(string id){var entries=Entries;for(int i=0;i<entries.Length;i++)if(Id(entries.GetValue(i))==id){SetIndex.Invoke(null,new object[]{i});return;}throw new InvalidOperationException("编辑模式不存在："+id);}
    static void Invalidate(string id){if(Cache.GetValue(null) is IDictionary cache)cache.Remove(id);}
    static void Rebuild(){BeforeRebuild?.Invoke();RebuildMenus.Invoke(null,null);var controller=Shortcuts.GetProperty("instance",Static).GetValue(null);controller.GetType().GetMethod("RebuildShortcuts",Instance).Invoke(controller,null);LayoutMenu.Invoke(null,null);Panels.Invoke(null,null);}
    static void BuildActiveMenus(){
        bool priorChanging=changing;changing=true;
        try{
            if(state.transient)SetCurrent(state.routeId);
            try{BeforeRebuild?.Invoke();RebuildMenus.Invoke(null,null);var controller=Shortcuts.GetProperty("instance",Static).GetValue(null);controller.GetType().GetMethod("RebuildShortcuts",Instance).Invoke(controller,null);}
            finally{if(state.transient)SetCurrent(state.baseId);}
            // The menu objects retain their aliases after returning to default.
            // Layout callbacks and all subsequent user commands see the real mode.
            LayoutMenu.Invoke(null,null);Panels.Invoke(null,null);
            if(!AliasesActive())throw new InvalidOperationException("撤销/重做菜单未接入本事务的前置检查。");
        }finally{changing=priorChanging;}
    }
    static void SaveState()=>SessionState.SetString(Key,JsonUtility.ToJson(state));
    static void Install(){
        changing=true;bool assigned=false;
        try{
            string baseId=CurrentId;var entry=Entries.Cast<object>().Single(e=>Id(e)==baseId);original=Data(entry);installed=(IDictionary)Value.Pack(original).Unpack();
            installed["menus"]=BuildMenus(original["menus"]);
            var next=new State{baseId=baseId,routeId=baseId=="default"?"colliderforge_undo_"+Guid.NewGuid().ToString("N"):baseId,original=Value.Pack(original),installed=Value.Pack(installed),transient=baseId=="default"};
            state=next;assigned=true;SaveState();
            if(next.routeId==baseId)SetData(baseId,installed);
            else{var entries=Entries;var array=Array.CreateInstance(entries.GetType().GetElementType(),entries.Length+1);Array.Copy(entries,array,entries.Length);array.SetValue(CreateEntry.Invoke(null,new object[]{next.routeId,installed}),entries.Length);Modes.SetValue(null,array);SetCurrent(next.routeId);}
            Invalidate(next.routeId);BuildActiveMenus();LastError=null;
        }catch(Exception installError){
            if(assigned){try{RestoreDescriptor(true);Rebuild();state=null;SessionState.EraseString(Key);}catch(Exception restoreError){throw new AggregateException("撤销菜单安装失败且恢复未完成。",installError,restoreError);}}
            throw;
        }finally{changing=false;}
    }
    static IList BuildMenus(object source){
        var menus=source is IList list?(IList)Value.Pack(list).Unpack():NativeMenus();
        var edit=menus.Cast<object>().OfType<IDictionary>().SingleOrDefault(n=>(string)n["name"]=="Edit");
        if(edit==null)throw new NotSupportedException("当前编辑模式没有可安全接入的Edit菜单，未保存本次修改。");
        if(edit["children"] is string wildcard&&wildcard=="*")edit["children"]=NativeEdit();
        if(!(edit["children"] is IList children))throw new NotSupportedException("当前Edit菜单结构不支持安全撤销。");
        foreach(string name in new[]{"Undo","Redo"}){
            var item=children.Cast<object>().OfType<IDictionary>().SingleOrDefault(n=>(string)n["name"]==name);
            if(item==null||item.Contains("command_id")||item.Contains("menu_item_id")||item.Contains("original_full_name")||item.Contains("original_name")||item.Contains("children")||item.Contains("exclude"))throw new NotSupportedException("当前"+name+"菜单由其它模式或插件定义，未保存本次修改。");
            item["original_full_name"]=Alias+name;
        }
        return menus;
    }
    static ArrayList NativeMenus(){
        var names=new List<string>();var keys=new List<string>();MenuNames.Invoke(null,new object[]{names,keys});
        var roots=new[]{"File","Edit","Assets","GameObject","Component"}.Concat(names.Select(n=>n.Split('/')[0])).Concat(TypeCache.GetMethodsWithAttribute<MenuItem>().SelectMany(m=>m.GetCustomAttributes(typeof(MenuItem),false).Cast<MenuItem>()).Where(a=>a.editorModes.Contains("default")).Select(a=>a.menuItem.TrimStart('/').Split('/')[0])).Where(n=>n!="CONTEXT"&&n!="Window"&&n!="Help"&&n!="ColliderForgePersistentUndo").Distinct().Concat(new[]{"Window","Help"});
        var result=new ArrayList();double priority=100;foreach(var root in roots){if(Unsupported.GetSubmenus(root).Length==0)continue;result.Add(new Hashtable{{"name",root},{"children",root=="Edit"?(object)NativeEdit():"*"},{"priority",priority}});priority+=100;}return result;
    }
    static ArrayList NativeEdit(){
        var result=new ArrayList();foreach(var item in (Array)MenuItems.Invoke(null,new object[]{"Edit",true,false})){
            var type=item.GetType();var path=(string)type.GetProperty("path").GetValue(item);var parts=path.TrimEnd('/').Split('/');if(parts.Length!=2)continue;
            var node=new Hashtable{{"name",parts[1]},{"priority",Convert.ToDouble(type.GetProperty("priority").GetValue(item))}};if((bool)type.GetProperty("isSeparator").GetValue(item))node["children"]="*";result.Add(node);
        }return result;
    }
    static void Subscribe(){
        if(modeChanged==null){var evt=Mode.GetEvent("modeChanged",Static);modeChanged=Delegate.CreateDelegate(evt.EventHandlerType,typeof(PersistentUndoRoute).GetMethod(nameof(ModeChanged),Static).MakeGenericMethod(evt.EventHandlerType.GetGenericArguments()[0]));evt.AddEventHandler(null,modeChanged);}
        AssemblyReloadEvents.beforeAssemblyReload-=BeforeReload;AssemblyReloadEvents.beforeAssemblyReload+=BeforeReload;
        EditorApplication.update-=ReleaseIfUnused;EditorApplication.update+=ReleaseIfUnused;
        MenusChanged.GetRemoveMethod(true).Invoke(null,new object[]{(Action)MenuChanged});MenusChanged.GetAddMethod(true).Invoke(null,new object[]{(Action)MenuChanged});
    }
    static void MenuChanged(){
        if(!Active||changing||probing||!CurrentContext)return;
        if(!DescriptorIntact()){ModeChanged<object>(null);return;}
        // A layout/panel/plugin menu update leaves both aliases intact. Only a
        // rebuild that replaced either command requires synchronous reattachment.
        if(AliasesActive())return;
        BuildActiveMenus();
    }
    static void BeforeReload(){if(Active)SessionState.SetString("mode-current-id",state.baseId);}
    static void ModeChanged<T>(T args){
        if(!Active||changing||IsInstalled())return;
        var prior=state;var priorOriginal=original;var priorInstalled=installed;
        try{RestoreDescriptor(false);state=null;Install();}
        catch(Exception e){
            // Existing history cannot be exposed to the unsafe native callback.
            // Keep the last compatible menu context; native user layout changes
            // already performed by ModeService are not undone or hidden.
            state=prior;original=priorOriginal;installed=priorInstalled;RestoreInstalled();LastError="切换后的模式无法安全使用现有持久撤销，已保留上一菜单模式（布局变化不撤回）："+e.Message;Debug.LogWarning(LastError);
        }
    }
    static void RestoreInstalled(){
        if(state.routeId==state.baseId)SetData(state.baseId,installed);
        else if(!Entries.Cast<object>().Any(e=>Id(e)==state.routeId)){var entries=Entries;var array=Array.CreateInstance(entries.GetType().GetElementType(),entries.Length+1);Array.Copy(entries,array,entries.Length);array.SetValue(CreateEntry.Invoke(null,new object[]{state.routeId,installed}),entries.Length);Modes.SetValue(null,array);}
        SetCurrent(state.routeId);Invalidate(state.routeId);SaveState();BuildActiveMenus();
    }
    static bool HasOwnedHistory(){var u=new List<string>();var r=new List<string>();Records.Invoke(null,new object[]{u,r});var names=new HashSet<string>(u.Concat(r));return Resources.FindObjectsOfTypeAll<PersistentUndoMarker>().Any(m=>names.Contains(m.name));}
    internal static void ReleaseIfUnused(){if(!Active||changing||PersistentBatchUndo.IsPending||Undo.isProcessing)return;if(!HasOwnedHistory())Restore();}
    static void RestoreDescriptor(bool setBase){
        if(state.routeId==state.baseId){var entry=Entries.Cast<object>().SingleOrDefault(e=>Id(e)==state.baseId);if(entry!=null&&ReferenceEquals(Data(entry),installed))SetData(state.baseId,original);}
        else{
            var retiredId=state.routeId;
            if(setBase){if(CurrentId==retiredId)SetCurrent(state.baseId);RemoveRetiredEntry(retiredId);}
            else EditorApplication.delayCall+=()=>{
                // ModeChanged listeners still consume the original array indices.
                // A failed or rapid switch may have reused this exact entry.
                if((state!=null&&state.routeId==retiredId)||CurrentId==retiredId)return;
                RemoveRetiredEntry(retiredId);
            };
        }
        Invalidate(state.routeId);
    }
    static void RemoveRetiredEntry(string id){
        var entries=Entries;if(!entries.Cast<object>().Any(e=>Id(e)==id))return;
        var current=CurrentId;var keep=entries.Cast<object>().Where(e=>Id(e)!=id).ToArray();
        var array=Array.CreateInstance(entries.GetType().GetElementType(),keep.Length);Array.Copy(keep,array,keep.Length);
        Modes.SetValue(null,array);SetCurrent(current);Invalidate(id);
    }
    static void Restore(){
        changing=true;try{RestoreDescriptor(true);Rebuild();state=null;original=installed=null;SessionState.EraseString(Key);if(modeChanged!=null){Mode.GetEvent("modeChanged",Static).RemoveEventHandler(null,modeChanged);modeChanged=null;}MenusChanged.GetRemoveMethod(true).Invoke(null,new object[]{(Action)MenuChanged});AssemblyReloadEvents.beforeAssemblyReload-=BeforeReload;EditorApplication.update-=ReleaseIfUnused;}finally{changing=false;}
    }
}
}
