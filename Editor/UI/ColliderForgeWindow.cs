using System;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor.UIElements;

namespace ColliderForge
{
    public sealed partial class ColliderForgeWindow : EditorWindow
    {
        VisualElement embeddedRoot;
        internal bool EmbeddedActive=true;
        VisualElement ContentRoot=>embeddedRoot??rootVisualElement;
        internal void Mount(VisualElement host){embeddedRoot=host;CreateGUI();}

        [SerializeField] CapsuleDraft draft;
        [SerializeField] CharacterBinding binding;
        [SerializeField] Transform root, bone;
        [SerializeField] SkinnedMeshRenderer rendererSource;
        readonly CapsuleBoundsHandle capsuleHandle = new CapsuleBoundsHandle();
        readonly BoxBoundsHandle boxHandle = new BoxBoundsHandle();
        readonly SphereBoundsHandle sphereHandle = new SphereBoundsHandle();
        Label status;
        VisualElement shapeFields;
        public static void Open()=>WorkspaceWindow.OpenPage("legacy");
        public static void OpenShapes() => Open();
        void OnEnable() { SceneView.duringSceneGui += SceneGUI; Undo.undoRedoPerformed += OnUndo; EditorApplication.projectChanged += InvalidateSurface; }
        void OnDisable() { selectionOverlay.Dispose();EndStroke(); SceneView.duringSceneGui -= SceneGUI; Undo.undoRedoPerformed -= OnUndo; EditorApplication.projectChanged -= InvalidateSurface; }
        void OnUndo() { EndStroke(); InvalidateSurface(); Refresh(); }
        public void CreateGUI()
        {
            minSize = new Vector2(480, 700);
            ContentRoot.Clear();
            EndStroke(); InvalidateSurface(); surfacePicking = false;
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>("Packages/com.colliderforge/Editor/UI/ColliderForge.uss");
            if (style) ContentRoot.styleSheets.Add(style);
            var scroll = new ScrollView(); ContentRoot.Add(scroll);
            scroll.Add(new Label("COLLIDERFORGE") { name = "title" });
            ProjectPhysicsWindow.AddGuide(scroll);
            scroll.Add(new Label("基础形状编辑 · Capsule / Box / Sphere") { name = "subtitle" });
            scroll.Add(new HelpBox("先保存场景。此版本每份草稿维护一个区域；保存草稿不会生成碰撞体。", HelpBoxMessageType.Info));
            Section(scroll, "01  编辑资产");
            ObjectField asset = Object<CapsuleDraft>(scroll, "草稿", draft, false, value => { draft = value; if (binding && binding.draft != draft) binding = null; CreateGUI(); });
            Button(scroll, "新建形状草稿", () => { var p = EditorUtility.SaveFilePanelInProject("保存草稿", "ShapeDraft", "asset", "选择编辑资产位置"); if (p.Length == 0) return; draft = CreateInstance<CapsuleDraft>(); AssetDatabase.CreateAsset(draft, p); binding = null; CreateGUI(); });
            Object<CharacterBinding>(scroll, "场景绑定", binding, false, value => { binding = value; if (value) { draft = value.draft; root = value.Root; bone = value.Bone; rendererSource = value.Renderer; } CreateGUI(); });
            if(binding)Button(scroll,"备份并迁移到角色工作集",()=>{
                if(!EditorUtility.DisplayDialog("迁移 Shape Authoring","先保存旧草稿和绑定。迁移自动备份，保留原资产/脚本/GUID及输出账本；schema 2不包含后续 Hurt 分组迁移。","备份并迁移","取消"))return;
                var result=AuthoringMigration.FromShape(binding,true);var window=GetWindow<WorkspaceWindow>();window.Load(result.workspace);Show("迁移完成；备份："+result.backupDirectory);
            });
            Section(scroll, "02  角色与骨骼");
            Object<Transform>(scroll, "角色根节点", root, true, v => { root = v; binding = null; Refresh(); });
            Object<SkinnedMeshRenderer>(scroll, "蒙皮网格", rendererSource, true, v => { rendererSource = v; binding = null; Refresh(); });
            Object<Transform>(scroll, "目标骨骼", bone, true, v => { bone = v; binding = null; Refresh(); });
            Button(scroll, "为当前角色新建绑定", CreateBinding);
            Section(scroll, "03  选区与形状");
            shapeFields = new VisualElement(); scroll.Add(shapeFields);
            if (draft)
            {
                var kind = new EnumField("形状类型", draft.shape.kind) { name = "shape-kind" };
                kind.RegisterValueChangedCallback(e => { DraftOperations.ChangeShape(draft, (ShapeKind)e.newValue); Refresh(); });
                shapeFields.Add(kind);
                var serialized = new SerializedObject(draft);
                foreach (var field in new[] { "weightThreshold", "includeChildren" })
                {
                    var property = new PropertyField(serialized.FindProperty(field), field == "weightThreshold" ? "三顶点平均权重阈值" : "包含子骨骼");
                    property.Bind(serialized);
                    property.RegisterCallback<SerializedPropertyChangeEvent>(_ => Refresh());
                    shapeFields.Add(property);
                }
                var center = new Vector3Field("局部中心") { value = draft.shape.center, name = "center" };
                center.RegisterValueChangedCallback(e => EditShape(s => { s.center = e.newValue; return s; })); shapeFields.Add(center);
                var rotation = new Vector3Field("局部旋转（度）") { value = draft.shape.rotation.eulerAngles, name = "rotation" };
                rotation.RegisterValueChangedCallback(e => EditShape(s => { s.rotation = Quaternion.Euler(e.newValue); return s; })); shapeFields.Add(rotation);
                var radius = new FloatField("半径") { value = draft.shape.radius, isDelayed = true, name = "radius" };
                radius.RegisterValueChangedCallback(e => EditShape(s => { s.radius = e.newValue; return s; })); shapeFields.Add(radius);
                var height = new FloatField("总高度（含端帽）") { value = draft.shape.height, isDelayed = true, name = "height" };
                height.RegisterValueChangedCallback(e => EditShape(s => { s.height = e.newValue; return s; })); shapeFields.Add(height);
                var size = new Vector3Field("Box 长宽高") { value = draft.shape.size, name = "size" };
                size.RegisterValueChangedCallback(e => EditShape(s => { s.size = e.newValue; return s; })); shapeFields.Add(size);
                shapeFields.Add(new Label() { name = "selection-info" });
            }
            Button(scroll, "按骨骼选区并拟合（重置手动调整）", Fit);
            AddSurfaceControls(scroll);
            Button(scroll, "按当前选区重新拟合（重置手动调整）", () => { DraftOperations.Refit(binding, false); CreateGUI(); });
            Button(scroll, "重新拟合（保留兼容调整）", () => { DraftOperations.Refit(binding, false, true); CreateGUI(); }); Button(scroll, "检查当前姿态的顶点覆盖", Coverage);
            Button(scroll, "保存草稿与绑定", () => { if (draft) AssetDatabase.SaveAssetIfDirty(draft); if (binding) AssetDatabase.SaveAssetIfDirty(binding); Show("已保存编辑资产。场景输出请另行保存场景。"); });
            SafeWriteControls.Add(scroll,binding,CreateGUI);
            var footer = new VisualElement(); footer.AddToClassList("write-footer"); ContentRoot.Add(footer);
            Section(footer, "04  写入计划");
            status = new Label(); status.AddToClassList("status"); footer.Add(status);
            Button(footer, "刷新写入计划", Refresh);
            Button(footer, "应用当前形状", () => { CapsuleWriter.Apply(binding); Refresh(); });
            Refresh();
        }
        static void Section(VisualElement parent, string label) { var l = new Label(label); l.AddToClassList("section"); parent.Add(l); }
        void Button(VisualElement parent, string title, Action action) => parent.Add(new Button(() => { try { action(); } catch (Exception e) { Show(e.Message); } }) { text = title });
        static ObjectField Object<T>(VisualElement parent, string label, T value, bool scene, Action<T> changed) where T : UnityEngine.Object
        { var f = new ObjectField(label) { objectType = typeof(T), allowSceneObjects = scene, value = value }; f.RegisterValueChangedCallback(e => changed(e.newValue as T)); parent.Add(f); return f; }
        void Show(string message) { if (status != null) status.text = message; }
        void EditShape(Func<CapsuleShape, CapsuleShape> edit)
        {
            Undo.RecordObject(draft, "修改形状参数"); draft.shape = edit(draft.shape); EditorUtility.SetDirty(draft); Refresh();
        }
        void Refresh()
        {
            TargetWriteControls.Legacy(ContentRoot,binding,root,Refresh);
            if (draft && shapeFields != null)
            {
                var info = shapeFields.Q<Label>("selection-info");
                if (info != null) info.text = $"选区 {draft.triangles.Length} 面 · {(draft.selectionPending ? "镜像选区待绑定" : draft.needsRefit ? "待重新拟合" : "采样 " + draft.sampledAt)}";
                shapeFields.Q<Vector3Field>("center")?.SetValueWithoutNotify(draft.shape.center);
                shapeFields.Q<Vector3Field>("rotation")?.SetValueWithoutNotify(draft.shape.rotation.eulerAngles);
                shapeFields.Q<FloatField>("radius")?.SetValueWithoutNotify(draft.shape.radius);
                shapeFields.Q<FloatField>("height")?.SetValueWithoutNotify(draft.shape.height);
                shapeFields.Q<Vector3Field>("size")?.SetValueWithoutNotify(draft.shape.size);
                shapeFields.Q<EnumField>("shape-kind")?.SetValueWithoutNotify(draft.shape.kind);
                foreach (var name in new[] { "radius", "height", "size", "rotation" })
                {
                    var field = shapeFields.Q(name);
                    bool show = name == "radius" ? draft.shape.kind != ShapeKind.Box : name == "height" ? draft.shape.kind == ShapeKind.Capsule :
                        name == "size" ? draft.shape.kind == ShapeKind.Box : draft.shape.kind != ShapeKind.Sphere;
                    if (field != null) field.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                }
            }
            var p = CapsuleWriter.Plan(binding); var old=ContentRoot.Q<VisualElement>("plan-status-columns");old?.RemoveFromHierarchy();if(status!=null)status.parent.Insert(0,PlanStatusControls.Row(p));Show(p.Details); SceneView.RepaintAll();
        }
        void CreateBinding()
        {
            if (!draft || !root || !bone || !rendererSource || !bone.IsChildOf(root) || !rendererSource.transform.IsChildOf(root))
                throw new InvalidOperationException("请选择草稿及同一角色下的根节点、Renderer 和骨骼。");
            if (!root.gameObject.scene.IsValid() || string.IsNullOrEmpty(root.gameObject.scene.path))
                throw new InvalidOperationException("请先保存角色所在场景。");
            if (UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(root.gameObject) != null)
                throw new InvalidOperationException("本阶段不支持 Prefab 内容编辑，请使用场景实例。");
            var path = EditorUtility.SaveFilePanelInProject("保存场景绑定", "CharacterBinding", "asset", "每个实例使用独立绑定资产");
            if (path.Length == 0) return;
            binding = CreateInstance<CharacterBinding>();
            binding.draft = draft; binding.rootId = CharacterBinding.Id(root); binding.rendererId = CharacterBinding.Id(rendererSource); binding.boneId = CharacterBinding.Id(bone);
            AssetDatabase.CreateAsset(binding, path); CreateGUI();
        }
        void Fit()
        {
            DraftOperations.Refit(binding, true); CreateGUI();
        }
        void Coverage()
        {
            if (!draft || !rendererSource || !bone || draft.sourceMesh != rendererSource.sharedMesh || draft.topology != CapsuleGeometry.Topology(rendererSource.sharedMesh))
                throw new InvalidOperationException("选区未建立或拓扑失效。");
            var points = CapsuleGeometry.SelectedPoints(draft.sourceMesh, CapsuleGeometry.Snapshot(rendererSource, bone), draft.triangles);
            int covered = points.Count(p => CapsuleGeometry.Contains(draft.shape, p));
            Show($"当前姿态选区顶点：{covered}/{points.Length}；容差 0.0001 骨骼局部单位。仅检查顶点，不保证整个表面或所有动画。");
        }
        void SceneGUI(SceneView view)
        {
            if(embeddedRoot!=null&&!EmbeddedActive)return;
            if (surfacePicking) { SurfaceGUI(view); return; }
            if (!draft || !bone || !draft.shape.IsValid) return;
            try { CapsuleGeometry.ValidateTransform(bone); } catch { return; }
            var s = draft.shape;
            using (new Handles.DrawingScope(new Color(.25f, .85f, 1f), bone.localToWorldMatrix))
            {
                EditorGUI.BeginChangeCheck();
                var center = Handles.PositionHandle(s.center, s.rotation);
                if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(draft, "移动形状"); s.center = center; draft.shape = s; EditorUtility.SetDirty(draft); Refresh(); }
            }
            using (new Handles.DrawingScope(new Color(.25f, .85f, 1f), bone.localToWorldMatrix * Matrix4x4.TRS(s.center, s.rotation, Vector3.one)))
            {
                PrimitiveBoundsHandle handle;
                if (s.kind == ShapeKind.Box) { boxHandle.size=s.size; handle=boxHandle; }
                else if (s.kind == ShapeKind.Sphere) { sphereHandle.radius=s.radius; handle=sphereHandle; }
                else { capsuleHandle.radius=s.radius; capsuleHandle.height=s.height; handle=capsuleHandle; }
                handle.center=Vector3.zero;
                EditorGUI.BeginChangeCheck(); handle.DrawHandle();
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(draft, "调整形状尺寸");
                    s.center += s.rotation * handle.center;
                    if (s.kind == ShapeKind.Box) s.size=Vector3.Max(boxHandle.size,Vector3.one*.002f);
                    else if (s.kind == ShapeKind.Sphere) s.radius=Mathf.Max(.001f,sphereHandle.radius);
                    else { s.radius = Mathf.Max(.001f, capsuleHandle.radius); s.height = Mathf.Max(2*s.radius, capsuleHandle.height); }
                    draft.shape = s; EditorUtility.SetDirty(draft); Refresh();
                }
            }
        }
    }
}



