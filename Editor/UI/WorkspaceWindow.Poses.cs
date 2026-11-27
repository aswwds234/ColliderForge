using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace ColliderForge {
    public sealed partial class WorkspaceWindow {
        readonly List<AnimationClip> poseClips=new List<AnimationClip>();
        readonly HashSet<string> envelopeSelection=new HashSet<string>();
        int poseFrames=8;bool manualPoseFrames;string manualFrames="0, 10, 20";float poseTolerance=.0001f;
        PoseCoverageReport poseReport;
        PosePreviewView posePreview;
        public PoseCoverageReport CoverageReport=>poseReport;
        public PosePreviewView CoveragePreview=>posePreview;
        public void ClosePosePreview(){if(posePreview)posePreview.Close();posePreview=null;}
        void InvalidatePoseReport(){ClosePosePreview();poseReport=null;SceneView.RepaintAll();}
        void CheckPoseContext(){if(poseReport!=null&&(poseReport.workspace!=workspace||!workspace||poseReport.targetId!=workspace.CurrentTarget?.targetId||poseReport.setId!=Set?.setId||!poseReport.stateUnchanged()||poseReport.proxies.Any(p=>!p.binding||EditorJsonUtility.ToJson(p.binding.draft)!=p.draftJson||JsonUtility.ToJson(workspace.regions.SingleOrDefault(r=>r.regionId==p.binding.draft.regionId))!=p.regionJson))){InvalidatePoseReport();if(status!=null)status.text="检查报告已过期；请重新检查当前输出集。";}}
        public void CheckPoses(bool animated) {
            ClosePosePreview();PoseSample[] samples=null;
            if(animated) {
                if(poseClips.Count==0)throw new InvalidOperationException("请添加至少一个 AnimationClip。");
                if(manualPoseFrames){var frames=manualFrames.Split(new[]{',',';',' ','，'},StringSplitOptions.RemoveEmptyEntries).Select(s=>float.Parse(s,CultureInfo.InvariantCulture)).ToArray();samples=poseClips.SelectMany(c=>PoseSample.Manual(c,frames)).ToArray();}
                else samples=PoseSample.Uniform(poseClips,poseFrames);
            }
            try{poseReport=PoseCoverage.Check(workspace,Set,samples,poseTolerance,(f,label)=>EditorUtility.DisplayCancelableProgressBar("ColliderForge 多姿态检查",label,f));}
            finally{EditorUtility.ClearProgressBar();}
            CreateGUI();SceneView.RepaintAll();
        }
        void AddPoseControls(VisualElement parent) {
            if(Set.profile.purpose==OutputPurpose.AttackHitBox){parent.Add(new Label("攻击数据覆盖 N/A；仅手摆，不执行自动包络。"));return;} CheckPoseContext();var panel=new Foldout{text="04  覆盖与多姿态包络",value=true,name="pose-panel"};parent.Add(panel);
            panel.Add(new HelpBox("检查当前输出集全部代理。世界空间容差；每个网格每帧只快照一次。预览在独立 Scene 窗口中显示，不改原角色。",HelpBoxMessageType.Info));
            var tolerance=new FloatField("覆盖容差（世界单位）"){value=poseTolerance,name="pose-tolerance"};tolerance.RegisterValueChangedCallback(e=>{poseTolerance=e.newValue;InvalidatePoseReport();});panel.Add(tolerance);
            panel.Add(new Button(()=>Run(()=>CheckPoses(false))){text="检查当前输出集 · 单姿态",name="pose-check-single"});
            var add=new ObjectField("添加动画"){objectType=typeof(AnimationClip),allowSceneObjects=false,name="pose-add-clip"};add.RegisterValueChangedCallback(e=>{if(e.newValue is AnimationClip c&&!poseClips.Contains(c)){poseClips.Add(c);InvalidatePoseReport();CreateGUI();}});panel.Add(add);
            foreach(var clip in poseClips.ToArray()){var c=clip;panel.Add(new Button(()=>{poseClips.Remove(c);InvalidatePoseReport();CreateGUI();}){text="移除 · "+(c?c.name:"丢失动画")});}
            var manual=new Toggle("手动指定帧（按 Clip 帧率）"){value=manualPoseFrames,name="pose-manual"};manual.RegisterValueChangedCallback(e=>{manualPoseFrames=e.newValue;CreateGUI();});panel.Add(manual);
            if(manualPoseFrames){var frames=new TextField("帧编号，逗号分隔"){value=manualFrames,name="pose-manual-frames"};frames.RegisterValueChangedCallback(e=>manualFrames=e.newValue);panel.Add(frames);}
            else{var count=new IntegerField("每动画均匀采样数"){value=poseFrames,name="pose-frame-count"};count.RegisterValueChangedCallback(e=>poseFrames=e.newValue);panel.Add(count);}
            panel.Add(new Button(()=>Run(()=>CheckPoses(true))){text="检查多个动画（可取消）",name="pose-check-multiple"});
            if(poseReport==null)return;
            panel.Add(new Label($"{poseReport.proxies.Count} 代理 × {poseReport.SampleCount} 帧 · {poseReport.milliseconds:F1} ms · 世界容差 {poseReport.tolerance:G}"));
            panel.Add(new Label("每代理最差帧 · 点击展开逐帧报告/隔离预览"));
            var report=new ScrollView{name="pose-report"};report.style.maxHeight=300;panel.Add(report);
            foreach(var row in poseReport.proxies) {
                var entry=row;var worst=entry.Worst;var group=new Foldout{text=$"{entry.binding.name} · 最差 {worst.Ratio:P1} ({worst.covered}/{worst.Total}) · {worst.sample.Label}",value=false};group.AddToClassList("pose-report-row");report.Add(group);
                var selected=new Toggle("包络拟合此代理"){value=envelopeSelection.Contains(entry.binding.bindingId)};selected.RegisterValueChangedCallback(e=>{if(e.newValue)envelopeSelection.Add(entry.binding.bindingId);else envelopeSelection.Remove(entry.binding.bindingId);});group.Add(selected);
                for(int i=0;i<entry.frames.Count;i++){int index=i;var frame=entry.frames[i];group.Add(new Button(()=>Run(()=>{ClosePosePreview();posePreview=PosePreviewView.Open(poseReport,index);})){text=$"{frame.sample.Label}: {frame.covered}/{frame.Total} · {frame.Ratio:P1} · 未覆盖 {frame.Total-frame.covered}",name="pose-frame-"+entry.binding.bindingId+"-"+i});}
            }
            panel.Add(new Button(()=>{envelopeSelection.Clear();foreach(var row in poseReport.proxies)envelopeSelection.Add(row.binding.bindingId);CreateGUI();}){text="选中报告全部代理",name="pose-select-all"});
            panel.Add(new HelpBox("包络使用全部采样点全包含拟合，重置手调；逐帧检查不得降低覆盖率。主胶囊在角色根空间包络身体与躯干，仅改变半径、高度、Y偏移，可能大于默认躯干分位数。只更新勾选草稿，可一次撤销；正式写入仍需应用。",HelpBoxMessageType.Info));
            panel.Add(new Button(()=>Run(()=>{ClosePosePreview();PoseCoverage.FitEnvelope(poseReport,poseReport.proxies.Where(p=>envelopeSelection.Contains(p.binding.bindingId)).Select(p=>p.binding));poseReport=null;CreateGUI();})){text="多姿态包络拟合选中代理",name="pose-fit-envelope"});
            panel.Add(new Button(ClosePosePreview){text="关闭姿态预览",name="pose-preview-close"});
        }
        void DrawPoseCoverage() {
            if(poseReport==null||Event.current.type!=EventType.Repaint)return;
            if(poseReport.proxies.Any(r=>r.frames.Any(f=>f.sample.clip)))return;
            foreach(var row in poseReport.proxies)PosePreviewView.DrawOutside(row.shape,row.frames[0],poseReport.tolerance);
        }
    }
}
