using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ColliderForge {
    public sealed class PosePreviewView : SceneView {
        PoseSamplingClone clone;
        PoseCoverageReport report;
        int frameIndex;
        UnityEngine.Object[] selection;
        public bool HasPose=>clone!=null;
        public Transform PreviewBone(Transform original)=>clone.Map(original);
        public static PosePreviewView Open(PoseCoverageReport report,int frame) {
            PoseCoverage.ValidateReport(report);
            var view=CreateInstance<PosePreviewView>();
            try {
                view.selection=Selection.objects;view.report=report;view.frameIndex=frame;
                var w=report.workspace;using var scope=w.UseTarget(report.targetId);
                view.clone=new PoseSamplingClone(w.Root,w.sources.Where(s=>!s.referenceOnly));view.clone.Sample(report.proxies[0].frames[frame].sample);
                view.Show();view.customScene=view.clone.Scene;view.sceneLighting=false;view.showGrid=false;view.sceneViewState.showSkybox=false;view.sceneViewState.showFog=false;view.titleContent=new GUIContent("ColliderForge 姿态预览");
                view.rotation=Quaternion.Euler(10,160,0);
                var renderers=view.clone.Root.GetComponentsInChildren<Renderer>();var bounds=new Bounds(view.clone.Root.transform.position,Vector3.one);foreach(var r in renderers)bounds.Encapsulate(r.bounds);
                // A root-space MovementHull stays upright when a roll moves the mesh
                // away from it. Frame both the sampled mesh and the reported shapes.
                foreach(var row in report.proxies){
                    var shape=PoseCoverage.World(row.shape,row.frames[frame].boneMatrix);
                    var size=shape.kind==ShapeKind.Box?shape.size:shape.kind==ShapeKind.Sphere?Vector3.one*shape.radius*2:new Vector3(shape.radius*2,shape.height,shape.radius*2);
                    var matrix=Matrix4x4.TRS(shape.center,shape.rotation,Vector3.one);
                    foreach(float x in new[]{-1f,1f})foreach(float y in new[]{-1f,1f})foreach(float z in new[]{-1f,1f})bounds.Encapsulate(matrix.MultiplyPoint3x4(Vector3.Scale(size*.5f,new Vector3(x,y,z))));
                }
                view.Frame(bounds,true);
                SceneView.duringSceneGui+=view.DrawPose;AssemblyReloadEvents.beforeAssemblyReload+=view.Release;return view;
            }catch{view.Release();view.Close();throw;}
        }
        void DrawPose(SceneView view) {
            if(view!=this||clone==null)return;
            Handles.BeginGUI();var panel=new Rect(12,45,490,78);EditorGUI.DrawRect(panel,new Color(.1f,.12f,.15f,.96f));var text=new GUIStyle(EditorStyles.label){normal={textColor=Color.white},fontSize=12};GUILayout.BeginArea(new Rect(panel.x+8,panel.y+5,panel.width-16,panel.height-10));GUILayout.Label(report.proxies[0].frames[frameIndex].sample.Label,text);GUILayout.Label("隔离姿态 · 原角色未改动 · 橙红：未覆盖点",text);if(GUILayout.Button("关闭预览，返回参考姿态"))Close();GUILayout.EndArea();Handles.EndGUI();
            if(Event.current.type!=EventType.Repaint)return;
            foreach(var row in report.proxies) {
                var frame=row.frames[frameIndex];DrawShape(PoseCoverage.World(row.shape,frame.boneMatrix));
                DrawOutside(row.shape,frame,report.tolerance);
            }
        }
        public static void DrawOutside(CapsuleShape shape,PoseCoverageFrame frame,float tolerance) {
            var native=PoseCoverage.World(shape,frame.boneMatrix);Handles.color=new Color(1,.25f,.1f);
            foreach(var p in frame.points){var world=frame.boneMatrix.MultiplyPoint3x4(p);if(!CapsuleGeometry.Contains(native,world,tolerance))Handles.DotHandleCap(0,world,Quaternion.identity,HandleUtility.GetHandleSize(world)*.018f,EventType.Repaint);}
        }
        static void DrawShape(CapsuleShape s) {
            using(new Handles.DrawingScope(new Color(.2f,.9f,1),Matrix4x4.TRS(s.center,s.rotation,Vector3.one))) {
                if(s.kind==ShapeKind.Box){Handles.DrawWireCube(Vector3.zero,s.size);return;}
                if(s.kind==ShapeKind.Sphere){Handles.DrawWireDisc(Vector3.zero,Vector3.right,s.radius);Handles.DrawWireDisc(Vector3.zero,Vector3.up,s.radius);Handles.DrawWireDisc(Vector3.zero,Vector3.forward,s.radius);return;}
                float half=Mathf.Max(0,s.height*.5f-s.radius);foreach(float side in new[]{-1f,1f}){var center=Vector3.up*half*side;Handles.DrawWireDisc(center,Vector3.up,s.radius);Handles.DrawWireArc(center,Vector3.forward,Vector3.right,180*side,s.radius);Handles.DrawWireArc(center,Vector3.right,Vector3.forward,-180*side,s.radius);}
                foreach(var direction in new[]{Vector3.right,Vector3.left,Vector3.forward,Vector3.back})Handles.DrawLine(Vector3.up*half+direction*s.radius,Vector3.down*half+direction*s.radius);
            }
        }
        void Release(){
            SceneView.duringSceneGui-=DrawPose;AssemblyReloadEvents.beforeAssemblyReload-=Release;
            // Restore a picked preview object, but do not undo the user's subsequent selection
            // of another real target (which may itself be the reason this view is closing).
            bool pickedClone=clone!=null&&Selection.gameObjects.Any(g=>g&&g.scene==clone.Scene);
            clone?.Dispose();clone=null;if(pickedClone&&selection!=null)Selection.objects=selection;selection=null;
        }
        public override void OnDisable(){Release();base.OnDisable();}
    }
}
