using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace ColliderForge {
public sealed partial class WorkspaceWindow {
    [SerializeField] string activePage="home";
    readonly Dictionary<string,ScrollView> pages=new Dictionary<string,ScrollView>();
    readonly Dictionary<string,Button> navigation=new Dictionary<string,Button>();
    readonly Dictionary<string,bool> expandedSections=new Dictionary<string,bool>();
    BatchWindow batchView;
    ProjectPhysicsWindow physicsView;
    ColliderForgeWindow legacyView;
    VisualElement batchHost,physicsHost,legacyHost,shellFooter;
    Label contextLabel;
    static readonly string[] PageIds={"home","template","geometry","shapes","poses","write","batch","physics","help","legacy"};
    static readonly string[] PageTitles={"开始制作","模板生成","网格与选区","形状编辑","动画检查","写入与保存","批量处理","项目物理","帮助与说明","旧版资产编辑"};
    static readonly string[] PageHints={"选择角色，建立工作集，开始制作碰撞体。","从骨架规则生成整套形状，再按需要细调。","登记网格，为每个身体区域指定面选区。","选择用途和形状，调整尺寸、拟合与镜像。","采样动画姿态，检查覆盖并修正遗漏。","先检查差异，再应用输出，最后保存。","对多个工作集执行同一操作，并查看逐角色报告。","配置项目共用的物理层和碰撞关系。","了解工作流程，查看说明与内置模板。","继续编辑旧版单形状草稿与绑定。"};
    public string CurrentPage=>activePage;
    public static void OpenPage(string page){var win=GetWindow<WorkspaceWindow>("ColliderForge 碰撞体工具");win.ShowPage(page);win.Show();}
    ScrollView Page(string key)=>pages[key];
    Foldout Advanced(VisualElement parent,string title){var fold=new Foldout{text=title,value=expandedSections.TryGetValue(title,out var expanded)&&expanded};fold.RegisterValueChangedCallback(e=>{if(e.target==fold)expandedSections[title]=e.newValue;});fold.AddToClassList("cf-advanced");parent.Add(fold);return fold;}
    void RememberSections(){rootVisualElement.Query<Foldout>().ForEach(f=>{if(f.ClassListContains("cf-advanced"))expandedSections[f.text]=f.value;});}
    VisualElement BuildShell(){
        titleContent=new GUIContent("ColliderForge 碰撞体工具");
        pages.Clear();navigation.Clear();
        var targetHeader=rootVisualElement.Q("write-target-header");targetHeader?.RemoveFromHierarchy();
        rootVisualElement.AddToClassList("cf-shell");
        rootVisualElement.EnableInClassList("cf-light",!EditorGUIUtility.isProSkin);
        var css=AssetDatabase.LoadAssetAtPath<StyleSheet>("Packages/com.colliderforge/Editor/UI/ColliderForgeShell.uss");
        if(css&&!rootVisualElement.styleSheets.Contains(css))rootVisualElement.styleSheets.Add(css);
        var top=new VisualElement{name="cf-topbar"};rootVisualElement.Add(top);
        var mark=new Label("CF");mark.AddToClassList("cf-mark");top.Add(mark);
        var identity=new VisualElement();identity.Add(new Label("ColliderForge"){name="cf-brand"});identity.Add(new Label("角色碰撞体制作工具"){name="cf-tagline"});top.Add(identity);
        contextLabel=new Label(workspace?workspace.name:"尚未选择工作集"){name="cf-context"};top.Add(contextLabel);
        var body=new VisualElement{name="cf-body"};rootVisualElement.Add(body);
        var nav=new ScrollView(ScrollViewMode.Vertical){name="cf-sidebar"};nav.horizontalScrollerVisibility=ScrollerVisibility.Hidden;body.Add(nav);
        var content=new VisualElement{name="cf-content"};body.Add(content);
        for(int i=0;i<PageIds.Length;i++){
            var id=PageIds[i];
            if(i==0||i==6){var group=new Label(i==0?"角色制作":"项目工具");group.AddToClassList("cf-nav-group");nav.Add(group);}
            if(id!="legacy"){
                var button=new Button(()=>ShowPage(id)){text=PageTitles[i],name="cf-nav-"+id,tooltip=PageHints[i]};
                button.AddToClassList("cf-nav-item");navigation.Add(id,button);nav.Add(button);
            }
            var page=new ScrollView(ScrollViewMode.Vertical){name="cf-page-"+id,viewDataKey="cf-page-scroll-"+id};
            page.horizontalScrollerVisibility=ScrollerVisibility.Hidden;page.AddToClassList("cf-page");pages.Add(id,page);content.Add(page);
            var heading=new Label(PageTitles[i]);heading.AddToClassList("cf-page-title");page.Add(heading);
            var hint=new Label(PageHints[i]);hint.AddToClassList("cf-page-hint");page.Add(hint);
        }
        shellFooter=new VisualElement{name="cf-footer"};rootVisualElement.Add(shellFooter);
        var hero=new VisualElement{name="cf-workflow"};Page("home").Add(hero);
        AddStep(hero,"01","选定角色","在层级或预制体模式中选中角色根节点。");
        AddStep(hero,"02","生成形状","人形使用默认模板，其他骨架使用通用规则。");
        AddStep(hero,"03","预览并应用","确认差异后写入，再保存工作集与目标。");
        if(targetHeader!=null){Page("home").Add(targetHeader);}
        var start=new Button(()=>ShowPage("template")){text="进入模板生成",name="cf-start-template"};start.AddToClassList("cf-primary");start.SetEnabled(workspace);Page("home").Add(start);
        var context=new Label("已有工作集可直接拖入下方；新角色请先指定根节点。");context.AddToClassList("cf-caption");Page("home").Add(context);
        var preset=new Button(()=>Run(()=>{DeliveryHubWindow.ApplyPhysicsPreset();if(physicsView)physicsView.CreateGUI();EditorText.Localize(Page("physics"));})){text="载入 RoR2 逻辑预设（随后预览确认）",name="delivery-preset"};Page("physics").Add(preset);
        BuildHelp();
        return Page("home");
    }
    static void AddStep(VisualElement parent,string number,string title,string text){var card=new VisualElement();card.AddToClassList("cf-step");var n=new Label(number);n.AddToClassList("cf-step-number");card.Add(n);var h=new Label(title);h.AddToClassList("cf-step-title");card.Add(h);var d=new Label(text);d.AddToClassList("cf-caption");card.Add(d);parent.Add(card);}
    void BuildHelp(){
        var page=Page("help");
        var terms=new Label("工作集：一个角色的制作数据\n区域：头、胸、手臂等身体部位\n输出集：通用碰撞、受击、布娃娃、移动或攻击用途\n形状（代理）：可拟合和手动调整的碰撞体草稿\n应用：把草稿写入目标；保存：把已有修改存到磁盘");terms.AddToClassList("cf-card");page.Add(terms);
        Button(page,"阅读中文使用说明",()=>DeliveryHubWindow.OpenText("ColliderForge_使用说明_v1.0.txt"));
        var templates=Advanced(page,"内置模板");
        Button(templates,"定位内置人形模板",()=>Selection.activeObject=AssetDatabase.LoadAssetAtPath<CharacterTemplate>(TemplateDefaults.AssetPath));
        var old=Advanced(page,"旧版资产兼容");
        Button(old,"打开旧版单形状资产编辑",()=>ShowPage("legacy"));
        Button(old,"迁移所选工作集的受击分组",HurtGroupingMigration.Menu);
    }
    void FinishShell(){
        foreach(var id in new[]{"template","geometry","shapes","poses"})if(!workspace){var message=new Label("先在「开始制作」选择或新建工作集，即可使用此功能。");message.AddToClassList("cf-empty");Page(id).Add(message);Button(Page(id),"选择角色与工作集",()=>ShowPage("home"));}
        if(status!=null){status.RemoveFromHierarchy();status.name="cf-status";shellFooter.Add(status);}
        var save=new Button(()=>Run(()=>{SaveChanges();if(status!=null)status.text="已保存工作集与当前目标；尚未应用的计划仍保留。";})){text="保存工作集与目标",name="cf-save",tooltip="只保存，不会自动应用未写入的计划。"};save.SetEnabled(workspace);save.AddToClassList("cf-primary");shellFooter.Add(save);
        rootVisualElement.Query<Button>().ForEach(button=>{if(button.name=="template-generate"||button.text=="应用全部集合"||button.name=="confirm-project-physics")button.AddToClassList("cf-primary");});
        EditorText.Localize(rootVisualElement);
        ShowPage(activePage);
    }
    public void ShowPage(string id){
        if(!PageIds.Contains(id))id="home";
        if(id!=activePage){EndStroke();EndShapeEdit();picking=false;axisPick=0;if(id!="poses")ClosePosePreview();}
        activePage=id;
        if(pages.Count==0){CreateGUI();return;}
        foreach(var entry in pages)entry.Value.style.display=entry.Key==id?DisplayStyle.Flex:DisplayStyle.None;
        foreach(var entry in navigation)entry.Value.EnableInClassList("cf-nav-selected",entry.Key==id||(id=="legacy"&&entry.Key=="help"));
        if(legacyView)legacyView.EmbeddedActive=id=="legacy";
        if(id=="batch"){
            if(!batchView){batchView=CreateInstance<BatchWindow>();batchView.hideFlags=HideFlags.HideAndDontSave;batchHost=new VisualElement();batchHost.AddToClassList("cf-embedded");batchView.Mount(batchHost);}
            if(batchHost.parent!=Page(id))Page(id).Add(batchHost);
        }
        if(id=="physics"){
            if(!physicsView){physicsView=CreateInstance<ProjectPhysicsWindow>();physicsView.hideFlags=HideFlags.HideAndDontSave;physicsHost=new VisualElement();physicsHost.AddToClassList("cf-embedded");physicsView.Mount(physicsHost);}
            if(physicsHost.parent!=Page(id))Page(id).Add(physicsHost);
        }
        if(id=="legacy"){
            if(!legacyView){legacyView=CreateInstance<ColliderForgeWindow>();legacyView.hideFlags=HideFlags.HideAndDontSave;legacyHost=new VisualElement();legacyHost.AddToClassList("cf-embedded");legacyView.Mount(legacyHost);}
            legacyView.EmbeddedActive=true;if(legacyHost.parent!=Page(id))Page(id).Add(legacyHost);
        }
        if(id=="batch"&&batchHost!=null)EditorText.Localize(batchHost);
        if(id=="physics"&&physicsHost!=null)EditorText.Localize(physicsHost);
        if(id=="legacy"&&legacyHost!=null)EditorText.Localize(legacyHost);
        SceneView.RepaintAll();
    }
    void DisposeEmbeddedViews(){if(batchView)DestroyImmediate(batchView);if(physicsView)DestroyImmediate(physicsView);if(legacyView)DestroyImmediate(legacyView);batchView=null;physicsView=null;legacyView=null;batchHost=physicsHost=legacyHost=null;}
}
}
