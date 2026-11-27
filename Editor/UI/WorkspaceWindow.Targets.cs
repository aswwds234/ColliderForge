using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace ColliderForge
{
    public sealed partial class WorkspaceWindow
    {
        bool onlyInstance;
        string observedRoot;
        PrefabStage pendingStage;
        void EnableTargets(){titleContent=new GUIContent("ColliderForge 碰撞体工具");Selection.selectionChanged+=SelectionTargetChanged;PrefabStage.prefabStageOpened+=StageOpened;EditorApplication.update+=PollStageReady;EditorApplication.delayCall+=SelectionTargetChanged;}
        void DisableTargets(){Selection.selectionChanged-=SelectionTargetChanged;PrefabStage.prefabStageOpened-=StageOpened;EditorApplication.update-=PollStageReady;EditorApplication.delayCall-=SelectionTargetChanged;pendingStage=null;}
        void StageOpened(PrefabStage stage){pendingStage=stage;}
        void PollStageReady(){if(!this||pendingStage==null)return;if(pendingStage!=PrefabStageUtility.GetCurrentPrefabStage()){pendingStage=null;return;}if(!pendingStage.scene.IsValid()||!pendingStage.scene.isLoaded)return;GameObject ready;try{ready=pendingStage.prefabContentsRoot;}catch(InvalidOperationException){return;}if(!ready)return;pendingStage=null;if(RetainForExternalStage())return;Run(()=>SelectTarget(ready.transform));}
        void SelectionTargetChanged()
        {
            if(!this)return;
            var selected=Selection.activeGameObject;if(!selected)return;
            if(EditorSceneManager.IsPreviewScene(selected.scene))return;
            var stage=PrefabStageUtility.GetPrefabStage(selected);var outer=PrefabUtility.GetOutermostPrefabInstanceRoot(selected);
            if(stage!=null){pendingStage=stage;return;}
            var chosen=outer?outer.transform:selected.transform.root;
            if(workspace&&workspace.Root&&selected.transform.IsChildOf(workspace.Root))chosen=workspace.Root;
            if(CharacterBinding.Id(chosen)==observedRoot)return;
            Run(()=>SelectTarget(chosen));
        }
        public void SelectTarget(Transform chosen)
        {
            if(!chosen)return;
            if(workspace&&workspace.Root!=chosen&&!ConfirmLeave("切换角色目标"))return;
            if(workspace)AuthoringTargets.ConfirmInstance(workspace,false);
            onlyInstance=false;root=chosen;observedRoot=CharacterBinding.Id(chosen);
            var found=AuthoringTargets.Find(chosen);
            if(found){workspace=found;if(!EditorUtility.IsPersistent(chosen))AuthoringTargets.Bind(workspace,chosen);AuthoringTargets.ConfirmInstance(workspace,false);}
            else if(workspace&&workspace.Root!=chosen)workspace=null;
            EnsureEditSession();RefreshSnapshot();CreateGUI();
        }
        void AddTargetHeader()
        {
            var current=workspace?workspace.Root:root;
            var path=AuthoringTargets.PrefabPath(current);bool instance=AuthoringTargets.IsInstance(current);
            bool prefab=!string.IsNullOrEmpty(path)&&(!instance||!onlyInstance);
            var header=new VisualElement{name="write-target-header"};header.style.flexShrink=0;header.style.paddingLeft=8;header.style.paddingRight=8;header.style.paddingTop=6;header.style.paddingBottom=6;
            var label=new Label(prefab?"Prefab 资产："+path:instance?"Prefab 实例（仅实例覆盖）":"普通场景对象"+ (current?"："+current.name:"（未指定）")){name="write-target-label"};
            label.style.whiteSpace=WhiteSpace.Normal;label.style.unityFontStyleAndWeight=FontStyle.Bold;label.style.color=prefab?new Color(.43f,.72f,.81f):instance?new Color(.9f,.65f,.29f):new Color(.55f,.72f,.62f);header.Add(label);rootVisualElement.Add(header);
            var targetField=new ObjectField("当前角色目标"){name="authoring-target",objectType=typeof(Transform),allowSceneObjects=true,value=current};targetField.RegisterValueChangedCallback(e=>Run(()=>SelectTarget(e.newValue as Transform)));header.Add(targetField);
            if(!current)return;
            var asset=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if(asset&&PrefabUtility.GetPrefabAssetType(asset)==PrefabAssetType.Model) {
                header.Add(new HelpBox("模型Prefab只读；创建包装Prefab后编辑。",HelpBoxMessageType.Info));
                var wrap=new Button(()=>Run(()=>Navigate("创建并打开包装Prefab",()=>{var destination=EditorUtility.SaveFilePanelInProject("创建包装Prefab",asset.name+" Wrapper","prefab","选择新包装资产路径");if(string.IsNullOrEmpty(destination))return;PrefabStageUtility.OpenPrefab(AuthoringTargets.CreateWrapper(asset,destination));}))){name="create-wrapper",text="创建包装 Prefab 并打开"};header.Add(wrap);
            }
            else if(instance||EditorUtility.IsPersistent(current))header.Add(new Button(()=>Run(()=>Navigate("打开 Prefab",()=>PrefabStageUtility.OpenPrefab(path)))){name="open-prefab-primary",text="在 Prefab 模式中打开并编辑"});
            if(instance) {
                var opt=new Toggle("仅写入此实例"){name="instance-write-opt-in",value=onlyInstance};opt.RegisterValueChangedCallback(e=>Run(()=>{onlyInstance=e.newValue;if(workspace){AuthoringTargets.Bind(workspace,current);AuthoringTargets.ConfirmInstance(workspace,onlyInstance);}CreateGUI();}));header.Add(opt);
            }
            if(workspace&&workspace.targets.Count>0) {
                string TargetLabel(AuthoringTarget t,int index){var value=CharacterBinding.Resolve<Transform>(t.rootId);var scenePath=value?value.gameObject.scene.path:GlobalObjectId.TryParse(t.rootId,out var id)?AssetDatabase.GUIDToAssetPath(id.assetGUID.ToString()):"";var hierarchy=value?value.name:"目标未加载";for(var parent=value?value.parent:null;parent;parent=parent.parent)hierarchy=parent.name+"/"+hierarchy;return (index+1)+". "+System.IO.Path.GetFileNameWithoutExtension(scenePath)+" / "+hierarchy;}
                var choices=workspace.targets.Select(TargetLabel).ToList();
                var picker=new PopupField<string>("已登记目标",choices,Math.Max(0,workspace.targets.FindIndex(t=>t.targetId==workspace.activeTargetId))){name="target-binding-list"};
                picker.tooltip="诊断目标 ID："+workspace.activeTargetId;
                picker.RegisterValueChangedCallback(_=>Run(()=>{if(!ConfirmLeave("切换已登记目标")){CreateGUI();return;}AuthoringTargets.ConfirmInstance(workspace,false);workspace.activeTargetId=workspace.targets[picker.index].targetId;onlyInstance=false;root=workspace.Root;observedRoot=root?CharacterBinding.Id(root):"";EditorUtility.SetDirty(workspace);CreateGUI();}));header.Add(picker);
            }
            var bone=Proxy?Proxy.Bone:current;var basePath=AuthoringTargets.BasePath(current,bone);
            if(!string.IsNullOrEmpty(basePath)) {
                header.Add(new HelpBox("写入会成为 Variant 覆盖，建议在 Base 写入",HelpBoxMessageType.Warning));
                header.Add(new Button(()=>Run(()=>Navigate("打开 Base",()=>PrefabStageUtility.OpenPrefab(basePath)))){name="open-base",text="打开 Base"});
                var confirm=new Toggle("已了解并确认写入 Variant 覆盖"){name="variant-write-confirm",value=Proxy&&Proxy.variantWriteConfirmed};confirm.RegisterValueChangedCallback(e=>{if(workspace)foreach(var b in workspace.ActiveBindings)if(b)b.variantWriteConfirmed=e.newValue;CreateGUI();});header.Add(confirm);
            }
        }
    }
}
