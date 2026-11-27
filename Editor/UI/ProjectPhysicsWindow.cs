using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace ColliderForge
{
    public sealed class ProjectPhysicsWindow : EditorWindow
    {
        VisualElement embeddedRoot;
        internal bool EmbeddedActive=true;
        VisualElement ContentRoot=>embeddedRoot??rootVisualElement;
        internal void Mount(VisualElement host){embeddedRoot=host;CreateGUI();}

        PhysicsConfigurationPlan preview;
        Label result;
        public static void Open()=>WorkspaceWindow.OpenPage("physics");
        void OnEnable(){Undo.undoRedoPerformed+=RefreshAfterUndo;}
        void OnDisable(){Undo.undoRedoPerformed-=RefreshAfterUndo;}
        void RefreshAfterUndo(){preview=null;CreateGUI();}
        void Edit(Action change) {
            var s=ColliderForgeProjectSettings.instance;
            Undo.RecordObject(s,"编辑 ColliderForge 项目物理设置");change();EditorUtility.SetDirty(s);s.Persist();preview=null;
        }
        void Run(Action change){try{change();}catch(Exception e){result.text=e.Message;}}
        public void CreateGUI()
        {
            minSize=new Vector2(600,520);ContentRoot.Clear();
            var css=AssetDatabase.LoadAssetAtPath<StyleSheet>("Packages/com.colliderforge/Editor/UI/ColliderForge.uss");if(css)ContentRoot.styleSheets.Add(css);
            var scroll=new ScrollView(ScrollViewMode.Vertical);ContentRoot.Add(scroll);
            scroll.Add(new Label("COLLIDERFORGE · 项目物理设置"){name="title"});
            var s=ColliderForgeProjectSettings.instance;
            scroll.Add(new HelpBox("全项目共用一份设置。创建预设与编辑映射不会修改 Unity Layer；请先预览差异，再确认应用。未定义层对始终保持当前值。",HelpBoxMessageType.Info));
            result=new Label();result.AddToClassList("status");scroll.Add(result);
            if(!s.initialized) {
                scroll.Add(new HelpBox("首次使用：创建 RoR2 式设置后，选择环境 World 或 Default，随后预览项目差异。未配置时仍可选区、拟合和保存草稿。",HelpBoxMessageType.Warning));
                scroll.Add(new Button(()=>Run(()=>{Edit(s.UseRoR2Preset);CreateGUI();})){name="create-project-settings",text="创建 RoR2 式项目设置"});return;
            }
            scroll.Add(new Label("逻辑键 → Layer 名称（已有同名层复用，槽位冲突回退到 8–31 第一个空位）"));
            foreach(var m in s.layers) {
                var row=new VisualElement();row.AddToClassList("physics-row");scroll.Add(row);
                var name=new TextField(EditorText.Name(m.key)){value=m.layerName,isDelayed=true,name="layer-"+m.key};name.style.flexGrow=1;name.RegisterValueChangedCallback(e=>Edit(()=>m.layerName=e.newValue));row.Add(name);
                var slot=new IntegerField("首选槽位"){value=m.preferredSlot,isDelayed=true,name="slot-"+m.key};slot.style.width=170;slot.RegisterValueChangedCallback(e=>Edit(()=>m.preferredSlot=e.newValue));row.Add(slot);
            }
            scroll.Add(new Button(()=>{Edit(()=>s.layers.Single(m=>m.key==PhysicsLayerKey.World).layerName="Default");CreateGUI();}){name="world-default",text="环境在 Default：将 World 映射到 Default"});
            var tags=new TextField("部位表（逗号分隔，可空，不参与伤害结算）"){value=string.Join(",",s.partTags),isDelayed=true,name="part-table"};tags.RegisterValueChangedCallback(e=>Edit(()=>s.partTags=e.newValue.Split(',').Select(x=>x.Trim()).Where(x=>x.Length>0).Distinct().ToList()));scroll.Add(tags);
            var matrix=new Foldout {text="目标矩阵（27 个已定义层对；身体保护四对固定关闭）",value=false};scroll.Add(matrix);
            foreach(var rule in s.matrix) {
                var row=new VisualElement();row.AddToClassList("physics-row");matrix.Add(row);
                var defined=new Toggle(EditorText.Name(rule.a)+" ↔ "+EditorText.Name(rule.b)+" 已定义"){value=rule.defined};defined.style.flexGrow=1;
                var collide=new Toggle("碰撞"){value=rule.collide};
                bool locked=ColliderForgeProjectSettings.IsBodyProtection(rule.a,rule.b);defined.SetEnabled(!locked);collide.SetEnabled(!locked&&rule.defined);
                defined.RegisterValueChangedCallback(e=>{Edit(()=>rule.defined=e.newValue);collide.SetEnabled(e.newValue);});collide.RegisterValueChangedCallback(e=>Edit(()=>rule.collide=e.newValue));row.Add(defined);row.Add(collide);
            }
            scroll.Add(new HelpBox("身体层、投射物层只创建并配置矩阵。HurtBox 输出使用 EntityPrecise；Ragdoll Collider 使用 Ragdoll 层。角色根节点 Layer 不由本页或受击写入修改。",HelpBoxMessageType.Info));
            scroll.Add(new Button(()=>Run(()=>{preview=ProjectPhysics.Preview();CreateGUI();})){name="preview-project-physics",text="预览一键配置项目物理层 的差异"});
            if(preview!=null) {
                var diff=new Label(preview.Summary){name="physics-differences"};diff.AddToClassList("status");scroll.Add(diff);
                var apply=new Button(()=>Run(()=>{bool changed=ProjectPhysics.Apply(preview,true);preview=null;CreateGUI();result.text=changed?"项目 Layer / 矩阵已应用，可 Ctrl+Z 撤销。":"无差异，项目未修改。";})){name="confirm-project-physics",text="确认以上差异并应用"};apply.SetEnabled(preview.CanApply);scroll.Add(apply);
                scroll.Add(new Button(()=>{ProjectPhysics.Apply(preview,false);preview=null;CreateGUI();result.text="已取消；未修改项目 Layer 或矩阵。";}){name="cancel-project-physics",text="取消（不修改项目）"});
            }
        }
        public static void AddGuide(VisualElement parent)
        {
            bool missing=!ColliderForgeProjectSettings.instance.initialized;
            if(missing)parent.Add(new HelpBox("首次使用：尚未创建项目物理设置。草稿可继续编辑，HurtBox 写入前请配置逻辑层与碰撞矩阵。",HelpBoxMessageType.Warning));
            parent.Add(new Button(Open){name="open-project-physics",text=missing?"创建 / 配置项目物理设置":"项目物理设置 / Layer 差异"});
        }
        [SettingsProvider] public static SettingsProvider Provider() => new SettingsProvider("Project/ColliderForge",SettingsScope.Project) {label="ColliderForge",activateHandler=(_,root)=>{root.Add(new HelpBox("项目唯一设置保存在 ProjectSettings/ColliderForgeSettings.asset。",HelpBoxMessageType.Info));root.Add(new Button(Open){text="打开项目物理设置"});}};
    }
    public static class PlanStatusControls
    {
        public static VisualElement Row(WritePlan p,string label=null)
        {
            var row=new VisualElement {name="plan-status-columns"};row.AddToClassList("plan-row");
            if(label!=null){var name=new Label(label);name.AddToClassList("plan-cell");row.Add(name);}
            void Cell(string title,string value,string key){var cell=new VisualElement();cell.AddToClassList("plan-cell");cell.Add(new Label(title));cell.Add(new Label(value){name=key});row.Add(cell);}
            Cell("计划动作",EditorText.Name(p.plannedAction),"plan-action");Cell("同步状态",EditorText.Name(p.syncStatus),"plan-sync");Cell("校验状态",string.Join(" + ",p.validationStatuses.Select(x=>EditorText.Name(x))),"plan-validation");
            return row;
        }
    }
}
