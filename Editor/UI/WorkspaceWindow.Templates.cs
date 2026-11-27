using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace ColliderForge {
public sealed partial class WorkspaceWindow {
    [SerializeField] CharacterTemplate template;
    readonly Dictionary<string,Transform> templateOverrides=new Dictionary<string,Transform>();
    List<TemplateMapping> templateMapping;
    GenerationReport templateReport;
    bool templateOverwrite;
    int genericThreshold=30,genericMerge=1;
    void AddTemplateControls(VisualElement parent) {
        var panel=new Foldout{text="模板 · 映射与一键生成",value=true,name="template-panel"};parent.Add(panel);
        var asset=new ObjectField("角色模板"){objectType=typeof(CharacterTemplate),allowSceneObjects=false,value=template,name="template-asset"};asset.RegisterValueChangedCallback(e=>{template=e.newValue as CharacterTemplate;templateOverrides.Clear();templateMapping=null;templateReport=null;CreateGUI();});panel.Add(asset);
        Button(panel,"使用内置人形模板",()=>{template=AssetDatabase.LoadAssetAtPath<CharacterTemplate>(TemplateDefaults.AssetPath);if(!template)throw new InvalidOperationException("内置模板资产缺失");templateOverrides.Clear();templateMapping=TemplateOperations.Map(template,workspace.Root);CreateGUI();});
        panel.Add(new HelpBox("默认选取命名为 body / torso / head / skin 的身体网格；仅一个非衣物蒙皮网格时自动使用它。多个未知来源保守排除，请在网格来源中取消身体的“仅参考”。已有来源选择保持不变。",HelpBoxMessageType.Info));
        var humanPanel=panel;var genericPanel=new Foldout{text="非人形 / 通用骨架生成",value=template&&template.rig==TemplateRig.Generic};panel.Add(genericPanel);panel=genericPanel;
        var threshold=new IntegerField("通用骨架：主导顶点数大于"){value=genericThreshold,name="generic-threshold"};threshold.RegisterValueChangedCallback(e=>genericThreshold=Math.Max(0,e.newValue));panel.Add(threshold);
        var merge=new IntegerField("骨骼链每 N 段合并"){value=genericMerge,name="generic-merge"};merge.RegisterValueChangedCallback(e=>genericMerge=Math.Max(1,e.newValue));panel.Add(merge);
        Button(panel,"通用骨架自动生成",()=>{
            var policy=template?template:ScriptableObject.CreateInstance<CharacterTemplate>();var bodies=TemplateOperations.BodySkins(workspace,policy);foreach(var skin in bodies)PrepareSource(skin);
            var generated=GenericTemplateBuilder.Build(bodies,genericThreshold,genericMerge);generated.bodyPattern=policy.bodyPattern;generated.referencePattern=policy.referencePattern;if(!template)DestroyImmediate(policy);template=generated;templateOverrides.Clear();
            templateMapping=TemplateOperations.Map(template,workspace.Root);templateReport=TemplateOperations.Generate(workspace,template,templateOverwrite,templateOverrides,PrepareSource);CreateGUI();
        });
        panel=humanPanel;
        if(template) {
            var options=new Foldout{text="生成选项与说明",value=false};panel.Add(options);options.Add(new HelpBox("模板仅保存规则。选中资产可在 Inspector 编辑区域、正则、输出集和关节初值；Ragdoll 配置默认不生成物理输出。",HelpBoxMessageType.Info));
            var overwrite=new Toggle("覆盖全部（重新选区/拟合，替换手调）"){value=templateOverwrite,name="template-overwrite"};overwrite.RegisterValueChangedCallback(e=>templateOverwrite=e.newValue);options.Add(overwrite);
            Button(panel,"预览骨骼映射",()=>{templateMapping=TemplateOperations.Map(template,workspace.Root,templateOverrides);CreateGUI();});
            var mappings=new ScrollView{ name="template-mappings" };mappings.style.maxHeight=240;panel.Add(mappings);
            foreach(var row in templateMapping??new List<TemplateMapping>()) {
                var line=new VisualElement{name="mapping-"+row.rule.key};line.style.flexDirection=FlexDirection.Row;line.style.minHeight=24;line.style.marginBottom=2;mappings.Add(line);
                var label=new Label(row.rule.key.Split('/' ).Last()+(row.rule.optional?"（可选）":"")){tooltip=row.rule.key+" · "+row.message};label.style.width=155;label.style.unityTextAlign=TextAnchor.MiddleLeft;label.style.color=row.bone?new Color(.6f,.9f,.7f):row.rule.optional?new Color(.9f,.7f,.3f):new Color(1,.35f,.35f);line.Add(label);
                var field=new ObjectField{objectType=typeof(Transform),allowSceneObjects=true,value=row.bone,name="map-"+row.rule.key};field.style.flexGrow=1;field.RegisterValueChangedCallback(e=>Run(()=>{var bone=e.newValue as Transform;if(bone&&!bone.IsChildOf(workspace.Root))throw new InvalidOperationException("骨骼不属于角色");templateOverrides[row.rule.key]=bone;templateMapping=TemplateOperations.Map(template,workspace.Root,templateOverrides);CreateGUI();}));line.Add(field);
                if(template.rig==TemplateRig.Generic){var regex=new TextField{value=row.rule.pattern,isDelayed=true,name="regex-"+row.rule.key};regex.style.flexGrow=1;regex.RegisterValueChangedCallback(e=>Run(()=>{Undo.RecordObject(template,"骨骼名称规则");row.rule.pattern=e.newValue;EditorUtility.SetDirty(template);templateOverrides.Remove(row.rule.key);templateMapping=TemplateOperations.Map(template,workspace.Root,templateOverrides);CreateGUI();}));line.Add(regex);}
            }
            var generate=new Button(()=>Run(()=>{templateReport=TemplateOperations.Generate(workspace,template,templateOverwrite,templateOverrides,PrepareSource);templateMapping=TemplateOperations.Map(template,workspace.Root,templateOverrides);CreateGUI();})){text="一键生成（登记 → 映射 → 选区 → 拟合 → 报告）",name="template-generate"};panel.Add(generate);
        }
        Button(panel,"从当前工作集保存为模板",()=>{var path=EditorUtility.SaveFilePanelInProject("保存规则模板","CharacterTemplate","asset","不保存面选区和手调偏移");if(string.IsNullOrEmpty(path))return;var saved=TemplateOperations.FromWorkspace(workspace,template?template.rig:TemplateRig.Generic);AssetDatabase.CreateAsset(saved,path);AssetDatabase.SaveAssetIfDirty(saved);template=saved;templateMapping=null;templateOverrides.Clear();CreateGUI();});
        if(templateReport!=null){panel.Add(new Label("生成报告 · 点击定位区域/映射"));var reports=new ScrollView{name="template-report"};reports.style.maxHeight=200;reports.style.paddingTop=3;reports.style.paddingBottom=3;panel.Add(reports);foreach(var row in templateReport.entries){var entry=row;var button=new Button(()=>{var index=workspace.regions.FindIndex(r=>r.regionId==entry.regionId);if(index>=0){regionIndex=index;var r=workspace.regions[index];Selection.activeTransform=r.Bone;for(int s=0;s<workspace.sets.Count;s++){int p=workspace.sets[s].proxies.FindIndex(b=>b.draft.regionId==r.regionId);if(p>=0){setIndex=s;proxyIndex=p;break;}}CreateGUI();}else{var field=rootVisualElement.Q<ObjectField>("map-"+entry.boneKey);if(field!=null){var table=rootVisualElement.Q<ScrollView>("template-mappings");Page("template").ScrollTo(table);table.ScrollTo(field);field.Focus();}}}){text=$"{workspace.regions.FirstOrDefault(r=>r.regionId==entry.regionId)?.name??entry.key}: {StatusName(entry.status)} · {entry.message}",name="report-"+entry.key};if(entry.status==GenerationStatus.UnmappedBone||entry.status==GenerationStatus.EmptySelection)button.style.color=new Color(1,.35f,.35f);else if(entry.status==GenerationStatus.LowCoverage)button.style.color=new Color(1,.7f,.3f);button.style.whiteSpace=WhiteSpace.Normal;button.style.minHeight=26;button.style.height=StyleKeyword.Auto;reports.Add(button);}}
    }
    static string StatusName(GenerationStatus status)=>status==GenerationStatus.Success?"成功":status==GenerationStatus.UnmappedBone?"骨骼未映射":status==GenerationStatus.EmptySelection?"选区为空":"覆盖低于阈值";
}
}



