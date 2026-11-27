using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
namespace ColliderForge
{
    public static class TargetWriteControls
    {
        public static void Legacy(VisualElement parent,CharacterBinding b,Transform root,System.Action refresh)
        {
            parent.Q("legacy-target-header")?.RemoveFromHierarchy();
            var header=new VisualElement{name="legacy-target-header"};header.style.flexShrink=0;parent.Insert(0,header);
            if(b)root=b.Root;bool instance=AuthoringTargets.IsInstance(root);var path=AuthoringTargets.PrefabPath(root);bool prefab=!string.IsNullOrEmpty(path)&&(!instance||!b||!b.instanceWriteConfirmed);
            var label=new Label(prefab?"Prefab 资产："+path:instance?"Prefab 实例（仅实例覆盖）":"普通场景对象");label.style.whiteSpace=WhiteSpace.Normal;label.style.color=prefab?new Color(.35f,.8f,1f):instance?new Color(1f,.7f,.25f):new Color(.45f,1f,.6f);header.Add(label);
            if(instance) {
                header.Add(new Button(()=>{PrefabStageUtility.OpenPrefab(path);WorkspaceWindow.Open();}){text="在 Prefab 模式中打开并编辑"});
                var toggle=new Toggle("仅写入此实例"){name="legacy-instance-write-opt-in",value=b&&b.instanceWriteConfirmed};toggle.SetEnabled(b);toggle.RegisterValueChangedCallback(e=>{b.instanceWriteConfirmed=e.newValue;refresh();});header.Add(toggle);
            }
            var basePath=AuthoringTargets.BasePath(root,b?b.Bone:root);
            if(!string.IsNullOrEmpty(basePath)) {
                header.Add(new HelpBox("写入会成为 Variant 覆盖，建议在 Base 写入",HelpBoxMessageType.Warning));header.Add(new Button(()=>PrefabStageUtility.OpenPrefab(basePath)){text="打开 Base"});
                var toggle=new Toggle("已了解并确认写入 Variant 覆盖"){value=b&&b.variantWriteConfirmed};toggle.SetEnabled(b);toggle.RegisterValueChangedCallback(e=>{b.variantWriteConfirmed=e.newValue;refresh();});header.Add(toggle);
            }
        }
    }
}
