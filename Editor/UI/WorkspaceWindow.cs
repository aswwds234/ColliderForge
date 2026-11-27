using System;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEditor.IMGUI.Controls;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
namespace ColliderForge
{
    public sealed partial class WorkspaceWindow : EditorWindow
    {
        [SerializeField] CharacterWorkspace workspace;
        [SerializeField] int regionIndex, setIndex, proxyIndex;
        Transform root, target;
        Renderer source;
        readonly Dictionary<string,SurfaceSelection> surfaces=new Dictionary<string,SurfaceSelection>();
        readonly Dictionary<string,MeshTopologyWitness> topologyWitnesses=new Dictionary<string,MeshTopologyWitness>();
        readonly Dictionary<string,SelectionOverlay> selectionOverlays=new Dictionary<string,SelectionOverlay>();
        readonly Dictionary<string,string> topologies=new Dictionary<string,string>();
        readonly BoxBoundsHandle boxHandle=new BoxBoundsHandle();
        readonly SphereBoundsHandle sphereHandle=new SphereBoundsHandle();
        readonly CapsuleBoundsHandle capsuleHandle=new CapsuleBoundsHandle();
        string CurrentTopology(MeshSource source){if(!topologyWitnesses.TryGetValue(source.sourceId,out var witness))topologyWitnesses[source.sourceId]=witness=new MeshTopologyWitness();return witness.Read(source.Mesh);}
        void ClearOverlays(){topologyWitnesses.Clear();foreach(var overlay in selectionOverlays.Values)overlay.Dispose();selectionOverlays.Clear();}
        void RefreshStrokeSnapshot(RegionSelection region){var bone=region.Bone;foreach(var source in workspace.sources.Where(s=>!s.referenceOnly)){var vertices=WorkspaceOperations.Snapshot(source,bone).Select(bone.TransformPoint).ToArray();var indices=MeshReadAccess.Data(source.Mesh).triangles;surfaces.TryGetValue(source.sourceId,out var previous);surfaces[source.sourceId]=SurfaceSelection.Reuse(previous,vertices,indices);topologies[source.sourceId]=CurrentTopology(source);}selectionControls.ResetSnapshot();}
        void PruneOverlays(){var active=new HashSet<string>(workspace?workspace.sources.Select(s=>s.sourceId):Enumerable.Empty<string>());foreach(var key in selectionOverlays.Keys.Where(k=>!active.Contains(k)).ToArray()){selectionOverlays[key].Dispose();selectionOverlays.Remove(key);}foreach(var key in topologyWitnesses.Keys.Where(k=>!active.Contains(k)).ToArray())topologyWitnesses.Remove(key);}
        void RefreshSnapshot(){InvalidateSaveIndicator();PruneOverlays();surfaces.Clear();topologies.Clear();selectionControls.ResetSnapshot();SceneView.RepaintAll();}
        void Update(){CheckPoseContext();EnsureEditSession();UpdateSaveIndicator();saveChangesMessage=EditorText.Text(LeaveMeaning);}
        public override void SaveChanges(){EnsureEditSession();if(workspace)editSession.Save();InvalidateSaveIndicator();base.SaveChanges();}
        bool picking; readonly SelectionControls selectionControls = new SelectionControls(); int strokeGroup = -1, strokeControl;
        void EndStroke() { if(strokeGroup>=0){Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(strokeGroup);Undo.IncrementCurrentGroup();strokeGroup=-1;} if(strokeControl!=0 && GUIUtility.hotControl==strokeControl)GUIUtility.hotControl=0;strokeControl=0; }
        Label status;
        RegionSelection Region => workspace && workspace.regions.Count > 0 ? workspace.regions[Mathf.Clamp(regionIndex,0,workspace.regions.Count-1)] : null;
        ShapeSet Set => workspace && workspace.sets.Count > 0 ? workspace.sets[Mathf.Clamp(setIndex,0,workspace.sets.Count-1)] : null;
        CharacterBinding Proxy => Set != null && Set.proxies.Count > 0 ? workspace.ForTarget(Set.proxies[Mathf.Clamp(proxyIndex,0,Set.proxies.Count-1)]) : null;
        [MenuItem("Tools/ColliderForge", false, 200)]
        public static void Open() => GetWindow<WorkspaceWindow>("ColliderForge 碰撞体工具");
        public void Load(CharacterWorkspace value) { if(workspace!=value&&!ConfirmLeave("切换工作集"))return;if(workspace!=value)ClearOverlays();RefreshSnapshot();if(workspace)AuthoringTargets.ConfirmInstance(workspace,false);onlyInstance=false; workspace=value;if(workspace){workspace.AttachReferences();AuthoringTargets.ConfirmInstance(workspace,false);}EnsureEditSession(); regionIndex=setIndex=proxyIndex=0; CreateGUI(); }
        void OnEnable() { EnableTargets();EnablePersistence(); SceneView.duringSceneGui += SceneGUI; Undo.undoRedoPerformed += InvalidatePoseReport;Undo.undoRedoPerformed += CreateGUI; EditorApplication.projectChanged+=InvalidatePoseReport;EditorApplication.projectChanged+=RefreshSnapshot;EditorApplication.hierarchyChanged+=RefreshSnapshot; }
        void OnDisable() {DisposeEmbeddedViews();ClearOverlays(); InvalidatePoseReport();DisableTargets();DisablePersistence(); EndStroke(); EndShapeEdit(); SceneView.duringSceneGui -= SceneGUI; Undo.undoRedoPerformed -= InvalidatePoseReport;Undo.undoRedoPerformed -= CreateGUI; EditorApplication.projectChanged-=InvalidatePoseReport;EditorApplication.projectChanged-=RefreshSnapshot;EditorApplication.hierarchyChanged-=RefreshSnapshot; }
        void Run(Action action) { try { editSession?.ObserveApplied();action();editSession?.ObserveApplied(); } catch(Exception e) { if(status!=null) status.text=EditorText.Text(e.Message); } }
        void Button(VisualElement parent,string title,Action action) => parent.Add(new Button(()=>Run(action)){text=EditorText.Text(title)});
        void Field<T>(VisualElement parent,string label,T value,Action<T> action) where T:UnityEngine.Object
        { var f=new ObjectField(label){objectType=typeof(T),allowSceneObjects=true,value=value}; f.RegisterValueChangedCallback(e=>Run(()=>action(e.newValue as T))); parent.Add(f); }
        void Choice(VisualElement parent,string label,string[] values,int index,Action<int> change)
        { if(values.Length==0)return; var f=new PopupField<string>(label,values.Select((v,i)=>$"{i+1}. {EditorText.Text(v)}").ToList(),Mathf.Clamp(index,0,values.Length-1)); f.RegisterValueChangedCallback(_=>{change(f.index);CreateGUI();});parent.Add(f); }
        void Rename(VisualElement parent,string label,string value,Action<string> update)
        { var f=new TextField(label){value=value,isDelayed=true}; f.RegisterValueChangedCallback(e=>{WorkspaceOperations.Edit(workspace,"重命名");update(e.newValue);CreateGUI();});parent.Add(f); }
        public void CreateGUI()
        {
            if(workspace){workspace.AttachReferences();if(onlyInstance&&AuthoringTargets.IsInstance(workspace.Root))AuthoringTargets.ConfirmInstance(workspace,true);}
            RememberSections();EnsureEditSession();EndStroke(); EndShapeEdit(); RefreshSnapshot(); minSize=new Vector2(760,560); rootVisualElement.Clear();AddTargetHeader();
            var css=AssetDatabase.LoadAssetAtPath<StyleSheet>("Packages/com.colliderforge/Editor/UI/ColliderForge.uss");if(css)rootVisualElement.styleSheets.Add(css);
            VisualElement scroll=BuildShell();
            
            ProjectPhysicsWindow.AddGuide(scroll);
            Field(scroll,"工作集资产",workspace,Load);
            AddPersistenceControls(Advanced(Page("write"),"场景导航与旧数据迁移"));
            if(!workspace)
            {
                Field(scroll,"角色根节点",root,v=>root=v);
                Button(scroll,"新建工作集",()=>{
                    if(!root || string.IsNullOrEmpty(root.gameObject.scene.path))throw new InvalidOperationException("请指定已保存场景中的角色。");
                    var path=EditorUtility.SaveFilePanelInProject("工作集","CharacterWorkspace","asset","保存编辑资产");if(path.Length==0)return;
                    workspace=AuthoringTargets.CreateOrFind(root,path);CreateGUI();});
            }
            else
            {
                scroll=Page("template");AddTemplateControls(scroll);
                scroll=Page("geometry");
                scroll.Add(new HelpBox("区域共享选区；输出集各自保存形状。在场景视图左键添加面，Shift 移除，Alt 导航。修改选区后显式拟合。",HelpBoxMessageType.Info));
                var geometryPage=scroll;scroll=Advanced(scroll,"网格来源与恢复 · "+workspace.sources.Count+" 个来源");
                Transform recoveryRoot=workspace.Root;Field(scroll,"明确指定恢复角色根节点",recoveryRoot,v=>recoveryRoot=v);
                Button(scroll,"恢复角色根节点（逐项检查骨骼及网格）",()=>{BindingRecovery.RecoverWorkspaceRoot(workspace,recoveryRoot);CreateGUI();});
                Button(scroll,"为复制工作集重建全部身份（保留原输出）",()=>{BindingRecovery.NewWorkspaceIdentity(workspace);CreateGUI();});
                Field(scroll,"添加网格渲染器",source,v=>source=v);
                Button(scroll,"登记网格",()=>{PrepareSource(source);WorkspaceOperations.AddSource(workspace,source);CreateGUI();});
                Button(scroll,"自动登记角色网格（仅 LOD0）",()=>{int added=WorkspaceOperations.AutoSources(workspace,out int ignored,PrepareSource);CreateGUI();status.text=$"登记 {added} 个来源，忽略其余 LOD 的 {ignored} 个 Renderer。";});
                foreach(var mesh in workspace.sources.ToArray())
                {
                    Button(scroll,"重新读取此网格（恢复临时可读缓存）",()=>{PrepareSource(mesh.Renderer);RefreshSnapshot();CreateGUI();});
                    var reference=new Toggle("仅参考，不参与选区"){value=mesh.referenceOnly};reference.RegisterValueChangedCallback(e=>{WorkspaceOperations.ReferenceOnly(workspace,mesh,e.newValue);CreateGUI();});scroll.Add(reference);
                    Renderer replacement=null;Field<Renderer>(scroll,"明确指定恢复来源",null,v=>replacement=v);
                    Button(scroll,"恢复此来源并标记待拟合",()=>{BindingRecovery.RecoverSource(workspace,mesh,replacement);CreateGUI();});
                    scroll.Add(new Label($"{(mesh.Renderer?mesh.Renderer.name:"丢失")} · {mesh.sourceId.Substring(0,8)}"));
                    Button(scroll,"移除来源（无选区引用时）",()=>{if(workspace.regions.Any(r=>r.meshSelections.Any(s=>s.sourceId==mesh.sourceId)))throw new InvalidOperationException("先清空并移除此网格选区引用。");WorkspaceOperations.Edit(workspace,"移除来源");workspace.sources.Remove(mesh);CreateGUI();});
                }
                scroll=geometryPage;scroll.Add(new Label("区域与面选区"));
                scroll.Add(new HelpBox("笔刷使用固定参考姿态快照。修改姿态/BlendShape/网格后请刷新快照；每次开始笔刷也会刷新。写入始终重新检查实际几何。",HelpBoxMessageType.Info));
                Button(scroll,"刷新参考姿态快照",()=>{WorkspaceOperations.RefreshReferencePose(workspace);RefreshSnapshot();CreateGUI();});
                Field(scroll,"新区域目标骨骼/节点",target,v=>target=v);
                Button(scroll,"新增区域",()=>{WorkspaceOperations.AddRegion(workspace,target);regionIndex=workspace.regions.Count-1;CreateGUI();});
                Choice(scroll,"当前区域",workspace.regions.Select(r=>r.name).ToArray(),regionIndex,i=>regionIndex=i);
                if(Region!=null)
                {
                    var r=Region;Rename(scroll,"区域名称",r.name,v=>r.name=v);AddBoneSelectionControls(scroll,r);
                    scroll.Add(new Label($"目标：{(r.Bone?r.Bone.name:"丢失")} · ID {r.regionId.Substring(0,8)}"));
                    var toggle=new Toggle("场景视图半径笔刷"){value=picking};toggle.RegisterValueChangedCallback(e=>{EndStroke();picking=e.newValue;SceneView.RepaintAll();});scroll.Add(toggle);selectionControls.BrushUI(scroll);
                    foreach(var mesh in workspace.sources.Where(s=>!s.referenceOnly))
                    {
                        var selection=r.meshSelections.FirstOrDefault(s=>s.sourceId==mesh.sourceId);
                        scroll.Add(new Label($"{(mesh.Renderer?mesh.Renderer.name:"丢失")}：{selection?.triangles.Length??0} 面"));
                        Button(scroll,"全选此网格",()=>{WorkspaceOperations.SetSelection(workspace,r,mesh,Enumerable.Range(0,MeshReadAccess.Data(mesh.Mesh).triangles.Length/3).ToArray());CreateGUI();});
                        Button(scroll,"按目标骨骼选此网格",()=>{if(!(mesh.Renderer is SkinnedMeshRenderer skin))throw new InvalidOperationException("静态网格请使用全选或表面拾取。");WorkspaceOperations.SelectBone(workspace,r,mesh);CreateGUI();});
                        Button(scroll,"清空此网格选区",()=>{WorkspaceOperations.SetSelection(workspace,r,mesh,Array.Empty<int>());CreateGUI();});
                        Button(scroll,"解除空选区引用",()=>{if(selection!=null && selection.triangles.Length>0)throw new InvalidOperationException("请先清空选区。");WorkspaceOperations.Edit(workspace,"解除空选区引用");r.meshSelections.Remove(selection);CreateGUI();});
                    }
                    Button(scroll,"删除区域（无代理时）",()=>{if(workspace.sets.Any(s=>s.proxies.Any(b=>b.draft.regionId==r.regionId)))throw new InvalidOperationException("请先移除此区域代理。");WorkspaceOperations.Edit(workspace,"删除区域");workspace.regions.Remove(r);CreateGUI();});
                }
                scroll=Page("shapes");
                AddRagdollControls(scroll);
                Choice(scroll,"输出集",workspace.sets.Select(s=>s.name).ToArray(),setIndex,i=>{setIndex=i;proxyIndex=0;});
                if(Set==null)Button(scroll,"新增输出集",()=>{WorkspaceOperations.AddSet(workspace);setIndex=workspace.sets.Count-1;CreateGUI();});
                if(Set!=null)
                {
                    var set=Set;var setDetails=Advanced(scroll,"集合设置与管理");setDetails.RemoveFromHierarchy();Button(setDetails,"新增输出集",()=>{WorkspaceOperations.AddSet(workspace);setIndex=workspace.sets.Count-1;CreateGUI();});Rename(setDetails,"集合名称",set.name,v=>set.name=v);AddSetFitDefaults(setDetails,set);
                    var purpose=new EnumField("输出用途",set.profile.purpose);purpose.RegisterValueChangedCallback(e=>{WorkspaceOperations.Edit(workspace,"输出用途");set.profile.purpose=(OutputPurpose)e.newValue;CreateGUI();});scroll.Add(purpose);
                    foreach(var issue in HurtOutput.ValidateSet(workspace,set))scroll.Add(new HelpBox(issue.message,HelpBoxMessageType.Warning));
                    var visible=new Toggle("显示此集合预览"){value=set.visible};visible.RegisterValueChangedCallback(e=>{WorkspaceOperations.Edit(workspace,"集合显示");set.visible=e.newValue;SceneView.RepaintAll();});setDetails.Add(visible);
                    var color=new ColorField("集合颜色"){value=set.color};color.RegisterValueChangedCallback(e=>{WorkspaceOperations.Edit(workspace,"集合颜色");set.color=e.newValue;SceneView.RepaintAll();});setDetails.Add(color);
                    Button(setDetails,"复制输出集（独立形状）",()=>{WorkspaceOperations.CopySet(workspace,set);setIndex=workspace.sets.Count-1;CreateGUI();});
                    Button(setDetails,"清空集合代理（须先处理已写输出）",()=>{WorkspaceOperations.ClearSet(workspace,set);CreateGUI();});
                    Button(setDetails,"删除空输出集",()=>{WorkspaceOperations.RemoveSet(workspace,set);CreateGUI();});
                    Button(scroll,"为当前区域新增代理",()=>{WorkspaceOperations.AddProxy(workspace,set,Region,ShapeKind.Capsule);proxyIndex=set.proxies.Count-1;CreateGUI();});
                    Choice(scroll,"当前形状",set.proxies.Select(b=>b.name+(b.draft.needsRefit?" · 待拟合":"")+" / "+b.draft.proxyId.Substring(0,6)).ToArray(),proxyIndex,i=>proxyIndex=i);scroll.Add(setDetails);
                }
                if(Proxy)
                {
                    var b=Proxy; var d=b.draft;
                    if(MovementHull.Is(b)){AddMovementControls(scroll,b);AddFitButton(scroll,b,false);AddFitButton(scroll,b,true);Button(scroll,"移除此主胶囊代理",()=>{WorkspaceOperations.RemoveProxy(workspace,Set,b);CreateGUI();});}
                    else if(AttackOutput.Is(b)){AddAttackControls(scroll,b);} else {var shapePage=scroll;scroll=Advanced(scroll,"拟合与覆盖设置");AddAxisControls(scroll,b);
                    var policy=new EnumField("覆盖策略",d.coveragePolicy);policy.RegisterValueChangedCallback(e=>{Undo.RecordObject(d,"覆盖策略");d.coveragePolicy=(CoveragePolicy)e.newValue;d.needsRefit=true;EditorUtility.SetDirty(d);});scroll.Add(policy);
                    var quantile=new Slider("贴合优先分位数",.5f,1){value=d.fitQuantile,showInputField=true};quantile.RegisterValueChangedCallback(e=>{Undo.RecordObject(d,"拟合分位数");d.fitQuantile=e.newValue;d.needsRefit=true;EditorUtility.SetDirty(d);});scroll.Add(quantile);
                    scroll=shapePage;var kind=new EnumField("形状类型",d.shape.kind){name="workspace-shape-kind"};kind.RegisterValueChangedCallback(e=>{DraftOperations.ChangeShape(d,(ShapeKind)e.newValue);CreateGUI();});scroll.Add(kind);
                    AddManualShapeControls(scroll,b);
                    AddFitButton(scroll,b,false);
                    AddFitButton(scroll,b,true); AddMirrorControls(scroll); if(d.selectionPending)scroll.Add(new HelpBox("镜像选区待绑定：请先选择目标面再拟合。",HelpBoxMessageType.Warning));
                    Button(scroll,"检查覆盖",()=>{var r=workspace.regions.Single(r=>r.regionId==d.regionId);status.text=CoverageFit.Report(d,WorkspaceOperations.Points(workspace,r));});
                    SafeWriteControls.AddRemoval(scroll,workspace,Set,b,CreateGUI);}
                }
                scroll=Page("poses");if(Set!=null)AddPoseControls(scroll);
                scroll=Page("write");
                scroll.Add(new HelpBox(AuthoringPersistence.DescribeScope(workspace),HelpBoxMessageType.Info));
                var saveAll=new Button(()=>Run(()=>{SaveChanges();status.text="全部保存完成：Authoring 与当前目标已落盘；未应用计划仍保留。";})){text="全部保存",name="save-all"};scroll.Add(saveAll);
            }
            scroll=Page("write");SafeWriteControls.Add(scroll,Proxy,CreateGUI);
            var footer=new VisualElement();footer.AddToClassList("write-footer");scroll.Add(footer);
            var currentPlan=CapsuleWriter.Plan(Proxy);
            if(Proxy)footer.Add(PlanStatusControls.Row(currentPlan));
            status=new Label(Proxy ? currentPlan.Details : "请选择区域与代理");status.AddToClassList("status");footer.Add(status);
            Button(footer,"刷新当前形状计划",CreateGUI);
            var apply=new Button(()=>Run(()=>{CapsuleWriter.Apply(Proxy);CreateGUI();})){text="应用当前形状"};apply.SetEnabled(Proxy&&currentPlan.CanApply);footer.Add(apply);
            if(workspace){SafeWriteControls.AddDetached(footer,workspace,CreateGUI);Button(footer,"预览全部计划",()=>{var table=new ScrollView(ScrollViewMode.Vertical);table.name="all-plan-status";table.style.maxHeight=240;var old=footer.Q<ScrollView>("all-plan-status");old?.RemoveFromHierarchy();footer.Add(table);foreach(var set in workspace.sets)foreach(var issue in HurtOutput.ValidateSet(workspace,set))table.Add(PlanStatusControls.Row(new WritePlan(WriteAction.Keep,issue.message,PlanAction.Skip,SyncStatus.Draft,new[]{issue}),set.name));var bindings=workspace.ActiveBindings.ToArray();var plans=CapsuleWriter.PlanMany(bindings);for(int i=0;i<bindings.Length;i++){var p=plans[i];table.Add(PlanStatusControls.Row(p,bindings[i].name));table.Add(new Label(p.Details));}});Button(footer,"应用当前集合",()=>{ApplyMany(Set.proxies.Select(workspace.ForTarget));CreateGUI();});Button(footer,"应用全部集合",()=>{ApplyMany(workspace.ActiveBindings);CreateGUI();});}
            FinishShell();
        }
        public static void ApplyMany(IEnumerable<CharacterBinding> bindings){var list=bindings.ToArray();var plans=CapsuleWriter.PlanMany(list);for(int i=0;i<list.Length;i++)if(!plans[i].CanApply)throw new InvalidOperationException(list[i].name+": "+plans[i].Details);Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();bool success=false;AuthoringEditSession.BeginBatch();try{foreach(var b in CapsuleWriter.DistinctWriteUnits(list.Where((b,i)=>plans[i].action!=WriteAction.Keep)))CapsuleWriter.Apply(b);Undo.CollapseUndoOperations(group);success=true;}catch{Undo.FlushUndoRecordObjects();Undo.RevertAllDownToGroup(group);throw;}finally{AuthoringEditSession.EndBatch(success,list.Select(b=>b.workspace));Undo.IncrementCurrentGroup();}}
        void SceneGUI(SceneView view)
        {
            if(activePage=="legacy"||view is PosePreviewView||!workspace || Region==null)return;
            Run(()=>{
                var r=Region;var regionBone=r.Bone; if(!regionBone)return;
                if(HandleAxisPicking(view))return;
                var ev=Event.current; if(!picking&&ev.type==EventType.KeyDown&&(ev.keyCode==KeyCode.W||ev.keyCode==KeyCode.E||ev.keyCode==KeyCode.R)){EndShapeEdit();Tools.current=ev.keyCode==KeyCode.W?Tool.Move:ev.keyCode==KeyCode.E?Tool.Rotate:Tool.Scale;ev.Use();} int control=GUIUtility.GetControlID("CFWorkspaceBrush".GetHashCode(),FocusType.Passive); if(picking && ev.type==EventType.Layout)HandleUtility.AddDefaultControl(control); if(ev.alt || Tools.current==Tool.View){EndStroke();return;} if(picking && ev.type==EventType.MouseDown && ev.button==0 && GUIUtility.hotControl==0 && HandleUtility.nearestControl==control){GUIUtility.hotControl=control;strokeControl=control;} if(ev.rawType==EventType.MouseUp && ev.button==0){EndStroke();}
                var ray=HandleUtility.GUIPointToWorldRay(Event.current.mousePosition); float nearest=float.PositiveInfinity; MeshSource hitSource=null;SurfaceSelection hitSurface=null;int hit=-1;
                if(picking&&ev.type==EventType.MouseDown)RefreshStrokeSnapshot(r);
                foreach(var mesh in workspace.sources.Where(s=>!s.referenceOnly))
                {
                    if(ev.type!=EventType.Repaint && !(picking&&(ev.type==EventType.MouseDown||ev.type==EventType.MouseDrag)))continue;
                    if(!surfaces.TryGetValue(mesh.sourceId,out var surface)){surface=new SurfaceSelection(WorkspaceOperations.Snapshot(mesh,regionBone).Select(regionBone.TransformPoint).ToArray(),MeshReadAccess.Data(mesh.Mesh).triangles);surfaces[mesh.sourceId]=surface;topologies[mesh.sourceId]=CurrentTopology(mesh);}
                    var vertices=surface.vertices;var indices=surface.indices;
                    var selection=r.meshSelections.FirstOrDefault(s=>s.sourceId==mesh.sourceId);
                    if(selection!=null && selection.mesh==mesh.Mesh && selection.topology==topologies[mesh.sourceId] && Event.current.type==EventType.Repaint)
                    {if(!selectionOverlays.TryGetValue(mesh.sourceId,out var overlay))selectionOverlays[mesh.sourceId]=overlay=new SelectionOverlay();overlay.Draw(surface,selection.triangles,new Color(.2f,.85f,1f,.35f),Handles.zTest);}
                    if(picking && ev.type!=EventType.Repaint){var face=surface.Pick(ray,out float distance);if(face>=0&&distance<nearest){nearest=distance;hit=face;hitSource=mesh;hitSurface=surface;}}
                }
                var e=Event.current;
                if(picking && strokeControl==control && GUIUtility.hotControl==control && !e.alt && e.button==0 && (e.type==EventType.MouseDown || e.type==EventType.MouseDrag) && hitSource!=null)
                {
                    var selection=r.meshSelections.FirstOrDefault(s=>s.sourceId==hitSource.sourceId);
                    var eventTopology=e.type==EventType.MouseDown?topologies[hitSource.sourceId]:CurrentTopology(hitSource);
                    if(selection!=null && (selection.mesh!=hitSource.Mesh || selection.topology!=eventTopology))throw new InvalidOperationException("拓扑已改变，先清空此网格选区。");
                    var current=selection?.triangles??Array.Empty<int>(); var changed=selectionControls.Paint(hitSurface,hit,ray,nearest,view,current,e.shift); if(!current.SequenceEqual(changed)){if(strokeGroup<0){Undo.FlushUndoRecordObjects();Undo.IncrementCurrentGroup();strokeGroup=Undo.GetCurrentGroup();}WorkspaceOperations.SetSelectionPrepared(workspace,r,hitSource,changed,eventTopology);}e.Use();view.Repaint();
                }
                if(picking&&e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape){picking=false;CreateGUI();e.Use();}
                DrawExcludedPoints();DrawPoseCoverage();
                DrawRagdollAxes();
                if(!picking)foreach(var set in workspace.sets.Where(s=>s.visible))foreach(var b in set.proxies.Select(workspace.ForTarget).Where(b=>b&&b.Bone&&b.draft.shape.IsValid))DrawShape(b,set.color,b==Proxy);
            });
            if(Event.current.rawType==EventType.MouseUp)EndShapeEdit();
        }
        void DrawShape(CharacterBinding b,Color color,bool edit){if(MovementHull.Is(b)){DrawMovement(b,color,edit);return;}var scale=b.Bone.lossyScale;if(Mathf.Abs(scale.x-scale.y)+Mathf.Abs(scale.x-scale.z)>.00001f){DrawNativeShape(b,color,edit);return;}var s=b.draft.shape;bool changed=false;
            using(new Handles.DrawingScope(color,b.Bone.localToWorldMatrix)){if(edit&&Tools.current!=Tool.Scale){EditorGUI.BeginChangeCheck();if(Tools.current==Tool.Rotate)s.rotation=Handles.RotationHandle(s.rotation,s.center);else s.center=Handles.PositionHandle(s.center,s.rotation);changed=EditorGUI.EndChangeCheck();}}
            using(new Handles.DrawingScope(color,b.Bone.localToWorldMatrix*Matrix4x4.TRS(s.center,s.rotation,Vector3.one))){PrimitiveBoundsHandle handle;if(s.kind==ShapeKind.Box){boxHandle.size=s.size;handle=boxHandle;}else if(s.kind==ShapeKind.Sphere){sphereHandle.radius=s.radius;handle=sphereHandle;}else{capsuleHandle.radius=s.radius;capsuleHandle.height=s.height;handle=capsuleHandle;}handle.center=Vector3.zero;EditorGUI.BeginChangeCheck();using(new EditorGUI.DisabledScope(!edit))handle.DrawHandle();if(EditorGUI.EndChangeCheck()&&edit){s.center+=s.rotation*handle.center;if(s.kind==ShapeKind.Box)s.size=Vector3.Max(boxHandle.size,Vector3.one*.002f);else if(s.kind==ShapeKind.Sphere)s.radius=Mathf.Max(.001f,sphereHandle.radius);else{s.radius=Mathf.Max(.001f,capsuleHandle.radius);s.height=Mathf.Max(2*s.radius,capsuleHandle.height);}changed=true;}}
            if(changed)ApplyShapeHandle(b,s);
        }
    }
}








