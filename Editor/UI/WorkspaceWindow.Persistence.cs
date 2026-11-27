using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace ColliderForge
{
    public sealed partial class WorkspaceWindow
    {
        AuthoringEditSession editSession;
        CharacterWorkspace sessionWorkspace;
        bool navigating;
        bool saveIndicatorInvalid=true;
        int saveIndicatorStamp;
        void InvalidateSaveIndicator()=>saveIndicatorInvalid=true;
        void OnAuthoringObjectsChanged(ref ObjectChangeEventStream changes)=>InvalidateSaveIndicator();
        void OnFocus()=>InvalidateSaveIndicator();
        void UpdateSaveIndicator()
        {
            // Cheap dirty counts catch SetDirty callers; native undoable object changes,
            // hierarchy/project events and UI edits invalidate the full plan separately.
            // ConfirmLeave always evaluates NeedsDecision directly, without this display cache.
            int stamp=17;
            if(workspace)unchecked{foreach(var asset in AuthoringPersistence.Assets(workspace))stamp=stamp*31+EditorUtility.GetDirtyCount(asset);}
            if(!saveIndicatorInvalid&&stamp==saveIndicatorStamp)return;
            saveIndicatorInvalid=false;saveIndicatorStamp=stamp;
            hasUnsavedChanges=editSession!=null&&editSession.NeedsDecision;
        }
        string externalNavigationMessage;
        public Func<string,LeaveChoice> LeavePrompt;
        public const string LeaveMeaning="保存：保存 Authoring 与当前目标文件，保留未应用计划，不自动应用。\n放弃：恢复进入窗口/最近保存/最近应用后的 Authoring 检查点，保留已应用输出账本及场景修改。\n取消：留在当前工作集，不执行离开操作。";
        public const string NativeNavigationLimit="原生外部场景/Prefab 导航无法被 Unity 公开事件取消。发生后本窗口保留未保存草稿；重新打开原目标可继续编辑。请用本窗口导航按钮获得保存/放弃/取消。";
        void EnsureEditSession()
        {
            if(sessionWorkspace==workspace&&editSession!=null)return;
            InvalidateSaveIndicator();editSession?.Dispose();sessionWorkspace=workspace;editSession=workspace?new AuthoringEditSession(workspace):null;
        }
        void EnablePersistence(){ObjectChangeEvents.changesPublished+=OnAuthoringObjectsChanged;EditorApplication.playModeStateChanged+=BeforePlay;EditorSceneManager.sceneOpened+=SceneOpened;PrefabStage.prefabStageClosing+=ExternalStageClosing;}
        void DisablePersistence(){ObjectChangeEvents.changesPublished-=OnAuthoringObjectsChanged;EditorApplication.playModeStateChanged-=BeforePlay;EditorSceneManager.sceneOpened-=SceneOpened;PrefabStage.prefabStageClosing-=ExternalStageClosing;editSession?.Dispose();editSession=null;sessionWorkspace=null;}
        void BeforePlay(PlayModeStateChange state)
        {
            if(state!=PlayModeStateChange.ExitingEditMode)return;
            ClosePosePreview();
            try{if(!ConfirmLeave("进入 Play"))EditorApplication.isPlaying=false;}
            catch(Exception e){EditorApplication.isPlaying=false;externalNavigationMessage="进入 Play 已取消："+e.Message;CreateGUI();}
        }
        void SceneOpened(Scene scene,OpenSceneMode mode){if(!navigating)RetainAfterExternalNavigation("原生场景已切换");}
        void ExternalStageClosing(PrefabStage stage){if(!navigating)RetainAfterExternalNavigation("原生 Prefab Stage 已切换");}
        void RetainAfterExternalNavigation(string reason)
        {
            EnsureEditSession();if(editSession==null||!editSession.NeedsDecision)return;
            externalNavigationMessage=reason+"；未保存 Authoring 仍保留。没有取消或恢复原生导航。";
        }
        bool RetainForExternalStage()
        {
            EnsureEditSession();if(editSession==null||!editSession.NeedsDecision||navigating)return false;
            RetainAfterExternalNavigation("原生 Prefab Stage 已打开");CreateGUI();return true;
        }
        public bool ConfirmLeave(string reason)
        {
            EnsureEditSession();editSession?.ObserveApplied();
            if(editSession==null||!editSession.NeedsDecision)return true;
            var choice=LeavePrompt!=null?LeavePrompt(reason):PromptLeave(reason);
            return editSession.Decide(choice);
        }
        static LeaveChoice PromptLeave(string reason)
        {
            int answer=EditorUtility.DisplayDialogComplex("ColliderForge · "+reason,LeaveMeaning,"保存","取消","放弃");
            return answer==0?LeaveChoice.Save:answer==2?LeaveChoice.Discard:LeaveChoice.Cancel;
        }
        public bool Navigate(string reason,Action action)
        {
            if(!ConfirmLeave(reason))return false;
            navigating=true;try{action();externalNavigationMessage=null;return true;}finally{navigating=false;}
        }
        public bool OpenSceneSafely(string path)
        {
            if(!ConfirmLeave("切换场景"))return false;
            // Unity separately asks about dirty scene contents; the authoring
            // Discard choice never discards user scene changes implicitly.
            bool dirty=false;for(int i=0;i<SceneManager.sceneCount;i++)dirty|=SceneManager.GetSceneAt(i).isDirty;
            if(dirty&&!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return false;
            navigating=true;try{var opened=EditorSceneManager.OpenScene(path,OpenSceneMode.Single);if(!opened.IsValid()||!opened.isLoaded)return false;externalNavigationMessage=null;return true;}finally{navigating=false;}
        }
        void AddPersistenceControls(VisualElement parent)
        {
            parent.Add(new HelpBox(NativeNavigationLimit,HelpBoxMessageType.Info){name="native-navigation-limit"});
            if(!string.IsNullOrEmpty(externalNavigationMessage))parent.Add(new HelpBox(externalNavigationMessage,HelpBoxMessageType.Warning){name="retained-authoring"});
            parent.Add(new Button(()=>Run(()=>{var path=EditorUtility.OpenFilePanel("打开场景（工作集安全导航）","Assets","unity");if(string.IsNullOrEmpty(path))return;path=FileUtil.GetProjectRelativePath(path);if(string.IsNullOrEmpty(path))throw new InvalidOperationException("请选择当前工程的场景。");OpenSceneSafely(path);})) {text="打开场景（保存 / 放弃 / 取消）",name="open-scene-safely"});
            parent.Add(new Button(()=>Run(()=>Navigate("离开 Prefab Stage",StageUtility.GoToMainStage))){text="离开 Prefab Stage（保存 / 放弃 / 取消）",name="leave-stage-safely"});
            if(workspace&&workspace.schemaVersion<AuthoringMigration.CurrentSchema)
            {
                parent.Add(new HelpBox("旧工作集可迁移到 schema 4：共享目标、受击分组及紧凑选区/姿态基线。先处理未保存资产和目标；自动备份原文件与 meta。",HelpBoxMessageType.Warning));
                parent.Add(new Button(()=>Run(()=>{
                    if(!EditorUtility.DisplayDialog("备份并迁移工作集","保留原脚本与 GUID；转换共享目标、受击分组、独立刚体及紧凑选区/姿态基线。","备份并迁移","取消"))return;
                    var result=AuthoringMigration.Upgrade(workspace,true,AuthoringMigration.CurrentSchema);editSession?.CaptureCheckpoint();CreateGUI();status.text="迁移完成；备份："+result.backupDirectory;
                })){text="备份并迁移旧工作集",name="migrate-workspace"});
            }
        }
        public override void DiscardChanges(){EnsureEditSession();editSession?.Discard();InvalidateSaveIndicator();base.DiscardChanges();}
    }
}
