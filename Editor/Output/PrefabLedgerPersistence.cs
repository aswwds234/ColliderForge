using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
namespace ColliderForge {
// Save imports provide the persistent component IDs. Map by structural index in the
// explicitly saved hierarchy, never by user object names. No runtime marker is added.
public sealed class PrefabLedgerPersistence : AssetPostprocessor {
    internal static Action CaptureDetachedForSave(CharacterWorkspace w) {
        var snapshots=AuthoringPersistence.Assets(w).OfType<CharacterBinding>().Where(b=>b.Root&&b.Root==w.Root).Select(b=>new {binding=b,group=OutputOwnership.DetachedGroup(b),components=string.IsNullOrEmpty(b.detachedGroupId)?Array.Empty<Component>():OutputOwnership.DetachedComponents(b),orphans=b.orphanIds.Select(id=>(id,collider:BindingRecovery.Orphan(b,id))).ToArray()}).ToArray();
        return ()=>{foreach(var snapshot in snapshots){var b=snapshot.binding;bool changed=false;if(snapshot.group){var id=SavedId(snapshot.group);var components=snapshot.components.Select(SavedId).ToArray();changed|=b.detachedGroupId!=id||!b.detachedComponents.SequenceEqual(components);b.detachedGroupId=id;b.detachedComponents=components;b.detachedCacheId=id;b.detachedCache=snapshot.components;}foreach(var orphan in snapshot.orphans){if(!orphan.collider)continue;var id=SavedId(orphan.collider);b.orphanCache??=new Dictionary<string,Collider>();b.orphanCache[id]=orphan.collider;if(id==orphan.id)continue;b.orphanIds=b.orphanIds.Select(old=>old==orphan.id?id:old).ToArray();changed=true;}if(changed)EditorUtility.SetDirty(b);}};
    }
    internal static string SavedId(Component component) {
        if(!component)throw new InvalidOperationException("保存过程中孤立组件丢失，未刷新归属。");
        var direct=CharacterBinding.Id(component);if(direct!="GlobalObjectId_V1-0-00000000000000000000000000000000-0-0")return direct;
        var root=component.transform;while(root.parent)root=root.parent;var path=root.gameObject.scene.path;if(!path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))return CharacterBinding.Id(component);
        var asset=AssetDatabase.LoadAssetAtPath<GameObject>(path);if(!asset)throw new InvalidOperationException("保存目标不存在。");
        var indices=new Stack<int>();for(var t=component.transform;t!=root;t=t.parent)indices.Push(t.GetSiblingIndex());var target=asset.transform;foreach(var index in indices){if(index>=target.childCount)throw new InvalidOperationException("保存后孤立节点结构不符。");target=target.GetChild(index);}
        var live=component.GetComponents(component.GetType());int slot=Array.IndexOf(live,component);var saved=target.GetComponents(component.GetType());if(slot<0||slot>=saved.Length)throw new InvalidOperationException("保存后孤立组件结构不符。");return CharacterBinding.Id(saved[slot]);
    }
    static CharacterWorkspace saveWorkspace;
    static int suspended;
    internal static IDisposable SuspendRefresh()=>new RefreshSuspension();
    sealed class RefreshSuspension:IDisposable {public RefreshSuspension(){suspended++;}public void Dispose(){suspended--;}}
    public static IDisposable ForWorkspace(CharacterWorkspace w)=>new WorkspaceScope(w);
    sealed class WorkspaceScope:IDisposable { readonly CharacterWorkspace previous; public WorkspaceScope(CharacterWorkspace w){previous=saveWorkspace;saveWorkspace=w;} public void Dispose(){saveWorkspace=previous;} }
    static void OnPostprocessAllAssets(string[] imported,string[] deleted,string[] moved,string[] from) {
        foreach(var path in imported.Where(p=>p.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))) Refresh(path);
    }
    public static void Refresh(string path) {
        if(suspended>0)return;
        var saved=AssetDatabase.LoadAssetAtPath<GameObject>(path);if(!saved)return;
        foreach(var b in AssetDatabase.FindAssets("t:CharacterBinding").Concat(AssetDatabase.FindAssets("t:CharacterWorkspace")).Distinct().SelectMany(g=>AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(g))).OfType<CharacterBinding>()) {
            if(saveWorkspace&&b.workspace!=saveWorkspace)continue;
            var root=b.Root;if(!root||root.gameObject.scene.path!=path)continue;
            Component output=AttackOutput.HasLedger(b)?(Component)AttackOutput.Output(b):b.OutputCollider;if(!output)continue;
            var contextRoot=root;while(contextRoot.parent)contextRoot=contextRoot.parent;
            var indices=new Stack<int>();var cursor=output.transform;
            while(cursor!=contextRoot&&cursor){indices.Push(cursor.GetSiblingIndex());cursor=cursor.parent;}if(cursor!=contextRoot)continue;
            var destination=saved.transform;bool valid=true;
            foreach(int index in indices){if(index>=destination.childCount){valid=false;break;}destination=destination.GetChild(index);}if(!valid)continue;
            var candidates=destination.GetComponents(output.GetType());var live=output.GetComponents(output.GetType());int component=Array.IndexOf(live,output);if(component<0||component>=candidates.Length)continue;
            var oldId=b.outputId;b.outputId=CharacterBinding.Id(candidates[component]);foreach(var reference in b.replacementReferences)if(reference.replacementId==oldId)reference.replacementId=b.outputId;b.outputNodeToken="";if(output is Collider collider){b.CacheOutput(collider);HurtOutput.RefreshManifest(b);}EditorUtility.SetDirty(b);
        }
    }
}
}

