using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
namespace ColliderForge {
public sealed class BatchWindow : EditorWindow {
        VisualElement embeddedRoot;
        internal bool EmbeddedActive=true;
        VisualElement ContentRoot=>embeddedRoot??rootVisualElement;
        internal void Mount(VisualElement host){embeddedRoot=host;CreateGUI();}

    CharacterWorkspace[] discovered=Array.Empty<CharacterWorkspace>();
    readonly HashSet<CharacterWorkspace> selected=new HashSet<CharacterWorkspace>();
    TextField filter,exportPath;ScrollView list,results;Label count,status,summary;EnumField operation;ObjectField template;Toggle instances,variants;
    public BatchReport Report {get;private set;}
    public int SelectedCount=>selected.Count;
    public static void Open()=>WorkspaceWindow.OpenPage("batch");
    UnityEngine.UIElements.IVisualElementScheduledItem pendingStatus;
    public void CreateGUI() {
        pendingStatus?.Pause();
        titleContent=new GUIContent("ColliderForge 批量");minSize=new Vector2(800,650);var root=ContentRoot;root.Clear();
        var sheet=AssetDatabase.LoadAssetAtPath<StyleSheet>("Packages/com.colliderforge/Editor/Batch/BatchWindow.uss");if(sheet)root.styleSheets.Add(sheet);root.AddToClassList("cf-batch");
        root.Add(new Label("批量处理与报告"){name="batch-title"});
        root.Add(new Label("按角色继续 · 精确目标身份 · 跳过冲突、无效与替换"){name="batch-subtitle"});
        var toolbar=new VisualElement();toolbar.AddToClassList("batch-row");root.Add(toolbar);
        filter=new TextField("筛选名称 / 路径"){name="batch-filter"};filter.style.flexGrow=1;filter.RegisterValueChangedCallback(_=>RebuildList());toolbar.Add(filter);
        toolbar.Add(new Button(Discover){text="重新发现",name="batch-discover"});toolbar.Add(new Button(()=>{foreach(var w in Visible())selected.Add(w);RebuildList();}){text="全选筛选结果",name="batch-select-all"});toolbar.Add(new Button(()=>{selected.Clear();RebuildList();}){text="清空选择",name="batch-select-none"});
        count=new Label();root.Add(count);list=new ScrollView{name="batch-workspaces"};list.style.height=180;root.Add(list);
        var controls=new VisualElement();controls.AddToClassList("batch-controls");root.Add(controls);
        operation=new EnumField("操作",BatchOperation.Plan){name="batch-operation"};controls.Add(operation);
        template=new ObjectField("套用模板（保留已有手调）"){objectType=typeof(CharacterTemplate),allowSceneObjects=false,name="batch-template"};controls.Add(template);
        instances=new Toggle("明确允许写入已登记场景实例覆盖"){name="batch-instances"};variants=new Toggle("明确允许写入 Variant 覆盖"){name="batch-variants"};controls.Add(instances);controls.Add(variants);
        controls.Add(new HelpBox("默认保存后仍可用 Ctrl+Z/Ctrl+Y：每次处理一个角色的完整批量计划，多角色按处理顺序反向撤销。目标文件、Authoring 及全部子资产一起恢复。磁盘外改、未保存编辑、缺失或只读会拒绝操作并报告。撤销栈限当前编辑器会话。",HelpBoxMessageType.Info));
        exportPath=new TextField("CSV 报告路径"){name="batch-report-path",value=System.IO.Path.GetFullPath("Logs/ColliderForge-batch.csv")};controls.Add(exportPath);
        var actions=new VisualElement();actions.AddToClassList("batch-row");controls.Add(actions);
        actions.Add(new Button(Execute){text="执行所选角色",name="batch-run"});actions.Add(new Button(()=>{if(Report==null)return;try{Report.Export(exportPath.value);status.text="报告已导出："+exportPath.value;}catch(Exception e){status.text=e.Message;}}){text="导出 CSV",name="batch-export"});
        summary=new Label(){name="batch-summary"};root.Add(summary);
        status=new Label("选择工作集和操作后执行。每个失败均保留定位信息。"){name="batch-status"};root.Add(status);
        results=new ScrollView{name="batch-results"};results.style.flexGrow=1;root.Add(results);Discover();RenderReport();
        pendingStatus=root.schedule.Execute(()=>{if(PersistentBatchUndo.IsPending)status.text="正在处理持久撤销/重做，请等待本次操作完成。";else if(!string.IsNullOrEmpty(PersistentBatchUndo.LastError))status.text=PersistentBatchUndo.LastError;else if(!string.IsNullOrEmpty(PersistentUndoRoute.LastError))status.text=PersistentUndoRoute.LastError;}).Every(100);
    }
    void OnDisable(){pendingStatus?.Pause();}
    CharacterWorkspace[] Visible()=>discovered.Where(w=>w&&(string.IsNullOrEmpty(filter?.value)||(w.name+" "+AssetDatabase.GetAssetPath(w)).IndexOf(filter.value,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
    public void Discover(){discovered=Batch.Discover();selected.RemoveWhere(w=>!w||!discovered.Contains(w));RebuildList();}
    void RebuildList(){if(list==null)return;list.Clear();foreach(var w in Visible()){var toggle=new Toggle(w.name+" · "+AssetDatabase.GetAssetPath(w)){value=selected.Contains(w),name="batch-workspace-"+w.workspaceId};toggle.tooltip=CharacterBinding.Id(w);toggle.RegisterValueChangedCallback(e=>{if(e.newValue)selected.Add(w);else selected.Remove(w);UpdateCount();});list.Add(toggle);}UpdateCount();}
    void UpdateCount()=>count.text=$"工程工作集 {discovered.Length} · 筛选 {Visible().Length} · 已选 {selected.Count}";
    public void Execute(){try{if(selected.Count==0){status.text="请至少选择一个工作集。";return;}Report=Batch.Run(discovered.Where(selected.Contains),new BatchOptions{operation=(BatchOperation)operation.value,template=template.value as CharacterTemplate,allowInstances=instances.value,allowVariants=variants.value,progress=(i,n,path)=>EditorUtility.DisplayProgressBar("ColliderForge 批量",$"{i+1}/{n} {path}",(float)i/n)});RenderReport();}catch(Exception e){status.text=e.Message;}finally{EditorUtility.ClearProgressBar();}}
    void RenderReport(){if(Report==null||results==null)return;results.Clear();summary.text=EditorText.Text(Report.Summary);status.text="计划动作记录执行前状态；应用后的物理统计显示当前结果。";foreach(var group in Report.entries.GroupBy(e=>(e.workspace,e.target,e.set))){var first=group.First();var fold=new Foldout{text=System.IO.Path.GetFileNameWithoutExtension(first.path)+" / "+first.set.Split(new[]{" ["},StringSplitOptions.None)[0]+" · "+(group.All(e=>e.proxy=="(空集)")?"空集":string.Join(" ",group.GroupBy(e=>e.action).Select(g=>EditorText.Word(g.Key)+":"+g.Count()))),value=group.Any(e=>e.invalid||e.conflict)};fold.tooltip=first.path+"\n"+first.workspace+"\nSet: "+first.set+"\nTarget: "+first.target;results.Add(fold);foreach(var row in group){var label=new Label(row.proxy+" · "+EditorText.Word(row.action)+" / "+EditorText.Word(row.sync)+" / "+EditorText.Word(row.validation)+" · 覆盖 "+(row.points==0?"不适用":row.Coverage.ToString("P1"))+"\n"+EditorText.Text(row.message)){name="batch-report-entry"};label.style.whiteSpace=WhiteSpace.Normal;if(row.invalid||row.conflict)label.AddToClassList("batch-error");fold.Add(label);}}}
}
}



