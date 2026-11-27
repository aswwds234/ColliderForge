using System;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
namespace ColliderForge {
public sealed class SelectionControls {
    public float radius=.25f, angle=60, offset, tolerance=.01f;
    public bool visibleOnly=true;
    public bool weldSeams=true;
    public float weldTolerance=.0001f;
    public Vector3 normal=Vector3.right;
    CharacterBinding destination;
    System.Collections.Generic.List<SurfaceSelection> cachedOccluders;
    readonly System.Collections.Generic.Dictionary<string,SurfaceSelection> occluderSnapshots=new System.Collections.Generic.Dictionary<string,SurfaceSelection>();
    public void ResetSnapshot()=>cachedOccluders=null;
    public void BrushUI(VisualElement parent) {
        var r=new FloatField("笔刷世界半径"){value=radius};r.RegisterValueChangedCallback(e=>radius=Mathf.Max(.0001f,e.newValue));parent.Add(r);
        var a=new Slider("法线最大夹角",0,180){value=angle,showInputField=true};a.RegisterValueChangedCallback(e=>angle=e.newValue);parent.Add(a);
        var v=new Toggle("仅可见面（当前场景网格遮挡）"){value=visibleOnly};v.RegisterValueChangedCallback(e=>visibleOnly=e.newValue);parent.Add(v);
        var weld=new Toggle("焊接 UV 接缝"){value=weldSeams,name="weld-seams"};weld.RegisterValueChangedCallback(e=>weldSeams=e.newValue);parent.Add(weld);
        var wt=new FloatField("焊接容差（米）"){value=weldTolerance,name="weld-tolerance"};wt.RegisterValueChangedCallback(e=>weldTolerance=Mathf.Max(0,e.newValue));parent.Add(wt);
    }
    public void MirrorUI(VisualElement parent,Func<CharacterBinding> source,Action<string> message) {
        parent.Add(new HelpBox("镜像到独立区域/绑定；平面在角色根空间。目标选区重新匹配；失败时仅保留镜像形状并标为待绑定。",HelpBoxMessageType.Info));
        var d=new ObjectField("镜像目标绑定"){objectType=typeof(CharacterBinding),value=destination};d.RegisterValueChangedCallback(e=>destination=e.newValue as CharacterBinding);parent.Add(d);
        var n=new Vector3Field("平面法线（根空间）"){value=normal};n.RegisterValueChangedCallback(e=>normal=e.newValue);parent.Add(n);
        var o=new FloatField("平面偏移（根空间）"){value=offset};o.RegisterValueChangedCallback(e=>offset=e.newValue);parent.Add(o);
        var t=new FloatField("匹配容差（根空间）"){value=tolerance};t.RegisterValueChangedCallback(e=>tolerance=e.newValue);parent.Add(t);
        parent.Add(new Button(()=>{try{message(SelectionMirror.Apply(source(),destination,normal,offset,tolerance)?"已镜像并匹配目标面；目标已就绪，请检查覆盖后写入。":"已镜像形状；目标选区待绑定，请刷选或按骨骼选择后拟合。");SceneView.RepaintAll();}catch(Exception e){message(e.Message);}}){text="镜像到指定目标"});
    }
    public int[] Paint(SurfaceSelection surface,int face,Ray ray,float distance,SceneView view,int[] current,bool subtract) {
        Func<int,bool> visible=null;
        if(visibleOnly) {
            var occluders=cachedOccluders;
            if(occluders==null){occluders=new System.Collections.Generic.List<SurfaceSelection>{surface};
            foreach(var renderer in UnityEngine.Object.FindObjectsByType<Renderer>()) {
                if(!renderer.enabled||!renderer.gameObject.activeInHierarchy||SceneVisibilityManager.instance.IsHidden(renderer.gameObject))continue;
                Mesh mesh;Vector3[] points;
                if(renderer is SkinnedMeshRenderer skin){mesh=skin.sharedMesh;if(!mesh||!mesh.isReadable)continue;points=CapsuleGeometry.Snapshot(skin,skin.transform).Select(skin.transform.TransformPoint).ToArray();}
                else {mesh=renderer.GetComponent<MeshFilter>()?.sharedMesh;if(!mesh||!mesh.isReadable)continue;points=mesh.vertices.Select(renderer.transform.TransformPoint).ToArray();}
                var indices=mesh.triangles;string id=renderer.GetEntityId().ToString();occluderSnapshots.TryGetValue(id,out var previous);var snapshot=surface.vertices.SequenceEqual(points)&&surface.indices.SequenceEqual(indices)?surface:SurfaceSelection.Reuse(previous,points,indices);occluderSnapshots[id]=snapshot;if(!occluders.Contains(snapshot))occluders.Add(snapshot);
            }
            var live=new System.Collections.Generic.HashSet<SurfaceSelection>(occluders);foreach(var id in occluderSnapshots.Keys.Where(id=>!live.Contains(occluderSnapshots[id])).ToArray())occluderSnapshots.Remove(id);cachedOccluders=occluders;}
            visible=f=> {var p=SurfaceBrush.Center(surface,f);var r=HandleUtility.GUIPointToWorldRay(HandleUtility.WorldToGUIPoint(p));return SurfaceBrush.Visible(surface,f,r,occluders);};
        }
        return SurfaceBrush.Edit(current,SurfaceBrush.Faces(surface,face,ray.GetPoint(distance),radius,angle,visible,weldSeams?weldTolerance:0),subtract);
    }
}
}





