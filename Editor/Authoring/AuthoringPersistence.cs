using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ColliderForge
{
    public static class AuthoringPersistence
    {
        internal static Action BeforeTargetSave;
        // All subassets of the authoring file, plus explicitly referenced legacy
        // binding/draft files. Never SaveAssets(), SaveOpenScenes(), or all targets.
        public static string[] AssetPaths(CharacterWorkspace workspace)
        {
            if(!workspace)throw new InvalidOperationException("请选择工作集。");
            return new[]{AssetDatabase.GetAssetPath(workspace)}
                .Concat(workspace.AllBindings.SelectMany(b=>new[]{AssetDatabase.GetAssetPath(b),AssetDatabase.GetAssetPath(b.draft)}))
                .Where(p=>!string.IsNullOrEmpty(p)).Distinct().OrderBy(p=>p,StringComparer.Ordinal).ToArray();
        }
        public static Object[] Assets(CharacterWorkspace workspace) => AssetPaths(workspace).SelectMany(AssetDatabase.LoadAllAssetsAtPath).Where(o=>o).Distinct().ToArray();
        public static bool IsDirty(CharacterWorkspace workspace) => workspace && Assets(workspace).Any(EditorUtility.IsDirty);
        public static void RequireWritable(string path)
        {
            if(string.IsNullOrEmpty(path)||!File.Exists(path))throw new IOException("保存路径不存在："+path);
            if((File.GetAttributes(path)&FileAttributes.ReadOnly)!=0)throw new IOException("文件只读，未保存："+path);
            if(!AssetDatabase.IsOpenForEdit(path,out string reason,StatusQueryOptions.ForceUpdate))throw new IOException("文件不可编辑："+path+"\n"+reason);
        }
        public static string DescribeScope(CharacterWorkspace workspace)
        {
            if(!workspace)return "请选择工作集";
            var root=workspace.Root;
            var stage=root?PrefabStageUtility.GetPrefabStage(root.gameObject):null;
            return "保存 Authoring 及其全部子资产/旧绑定草稿：\n"+string.Join("\n",AssetPaths(workspace))+"\n当前输出目标："+
                (stage!=null?stage.assetPath:root?root.gameObject.scene.path:"目标未加载（不能全部保存）")+
                "\n将保存该目标文件中的全部编辑；其他场景/目标和无关资产不保存。不会应用计划。";
        }
        public static void SaveAssets(CharacterWorkspace workspace)
        {
            var paths=AssetPaths(workspace);foreach(var path in paths)RequireWritable(path);
            foreach(var path in paths)
            {
                AssetDatabase.SaveAssetIfDirty(new GUID(AssetDatabase.AssetPathToGUID(path)));
                if(AssetDatabase.LoadAllAssetsAtPath(path).Any(EditorUtility.IsDirty))throw new IOException("编辑资产保存后仍为 dirty："+path);
            }
        }
        public static void SaveAll(CharacterWorkspace workspace)
        {
            if(!workspace||!workspace.Root)throw new InvalidOperationException("当前目标未加载，不能宣称全部保存。请打开目标场景或 Prefab。");
            var root=workspace.Root;
            if(EditorUtility.IsPersistent(root))throw new InvalidOperationException("请在 Prefab 模式中打开当前目标后保存。");
            var stage=PrefabStageUtility.GetPrefabStage(root.gameObject);
            var scene=root.gameObject.scene;
            if(!scene.IsValid()||!scene.isLoaded||string.IsNullOrEmpty(scene.path))throw new InvalidOperationException("当前目标场景尚无保存路径，请先为场景指定路径。");
            if(stage!=null&&stage!=PrefabStageUtility.GetCurrentPrefabStage())throw new InvalidOperationException("当前绑定不是正在编辑的 Prefab Stage，未保存。");
            foreach(var path in AssetPaths(workspace))RequireWritable(path);
            RequireWritable(stage!=null?stage.assetPath:scene.path);
            foreach(var binding in workspace.ActiveBindings.Where(RagdollOutput.HasLedger))RagdollOutput.ValidateManifest(binding);
            var refreshDetached=PrefabLedgerPersistence.CaptureDetachedForSave(workspace);
            using var saveScope=ScopedAuthoringSave.Enter(AssetPaths(workspace).Concat(new[]{stage!=null?stage.assetPath:scene.path}),()=>stage!=null?stage.assetPath:scene.path);
            BeforeTargetSave?.Invoke();
            if(stage!=null)
            {
                // Unity 6000.5 exposes no public PrefabStage.Save. Invoke the native
                // Stage save implementation (including rename/failure handling),
                // never clear dirty state ourselves or bypass its result.
                var save=typeof(PrefabStage).GetMethod("Save",BindingFlags.NonPublic|BindingFlags.Instance, null,Type.EmptyTypes,null);
                if(save==null||save.ReturnType!=typeof(bool))throw new NotSupportedException("当前 Unity 没有可识别的 Prefab Stage 保存接口；未保存。");
                bool saved;
                try{saved=(bool)save.Invoke(stage,null);}catch(TargetInvocationException e){throw new IOException("Prefab Stage 保存失败。",e.InnerException??e);}
                if(!saved)throw new IOException("Prefab Stage 保存已取消或失败；Authoring 尚未保存。");
                PrefabLedgerPersistence.Refresh(stage.assetPath);
            }
            else if(scene.path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))
            {
                var contents=root;while(contents.parent)contents=contents.parent;
                PrefabUtility.SaveAsPrefabAsset(contents.gameObject,scene.path,out bool saved);
                if(!saved)throw new IOException("Prefab内容保存失败："+scene.path);
                PrefabLedgerPersistence.Refresh(scene.path);
            }
            else if(!EditorSceneManager.SaveScene(scene))throw new IOException("目标场景保存已取消或失败；Authoring 尚未保存。");
            refreshDetached();
            // Prefab save/import assigns durable output IDs and dirties the ledger.
            // It must precede the last authoring-file save.
            SaveAssets(workspace);
        }
    }
}

