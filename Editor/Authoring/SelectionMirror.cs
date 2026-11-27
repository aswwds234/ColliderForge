using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace ColliderForge {
public static class SelectionMirror {
    // One root-space snapshot per participating source for a whole batch.
    public sealed class Context {
        internal readonly CharacterWorkspace workspace;
        internal readonly MeshSource[] sources;
        internal readonly SurfaceSelection[] surfaces;
        internal readonly Dictionary<string,bool> matched=new Dictionary<string,bool>();
        readonly Dictionary<float,FaceIndex> indexes=new Dictionary<float,FaceIndex>();
        public Context(CharacterWorkspace w){workspace=w;sources=w.sources.Where(s=>!s.referenceOnly).ToArray();surfaces=sources.Select(s=>new SurfaceSelection(WorkspaceOperations.Snapshot(s,w.Root),MeshReadAccess.Data(s.Mesh).triangles)).ToArray();}
        internal FaceIndex Index(float tolerance){if(!indexes.TryGetValue(tolerance,out var index))indexes.Add(tolerance,index=new FaceIndex(surfaces,tolerance));return index;}
    }
    internal sealed class FaceIndex {
        readonly SurfaceSelection[] surfaces;readonly float tolerance;
        readonly Dictionary<Vector3Int,List<(int source,int face)>> cells=new Dictionary<Vector3Int,List<(int,int)>>();
        Vector3Int Cell(Vector3 p)=>new Vector3Int(Mathf.FloorToInt(p.x/tolerance),Mathf.FloorToInt(p.y/tolerance),Mathf.FloorToInt(p.z/tolerance));
        public FaceIndex(SurfaceSelection[] surfaces,float tolerance){this.surfaces=surfaces;this.tolerance=tolerance;
            for(int s=0;s<surfaces.Length;s++)for(int f=0;f<surfaces[s].indices.Length/3;f++){var key=Cell(Center(surfaces[s],f));if(!cells.TryGetValue(key,out var list))cells.Add(key,list=new List<(int,int)>());list.Add((s,f));}}
        static Vector3 Center(SurfaceSelection s,int f)=>(s.vertices[s.indices[f*3]]+s.vertices[s.indices[f*3+1]]+s.vertices[s.indices[f*3+2]])/3;
        public bool Match(SurfaceSelection source,int face,Vector3 normal,float offset,out (int source,int face) result){
            result=(-1,-1);int count=0;var reflected=new Vector3[3];for(int j=0;j<3;j++)reflected[j]=ShapeEditing.Reflect(source.vertices[source.indices[face*3+j]],normal,offset);
            var cell=Cell((reflected[0]+reflected[1]+reflected[2])/3);
            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++)if(cells.TryGetValue(cell+new Vector3Int(x,y,z),out var candidates))foreach(var c in candidates){
                var target=surfaces[c.source];bool ok=false;
                for(int shift=0;shift<3;shift++){bool match=true;for(int j=0;j<3;j++)if((reflected[j]-target.vertices[target.indices[c.face*3+(shift-j+3)%3]]).sqrMagnitude>tolerance*tolerance){match=false;break;}if(match){ok=true;break;}}
                if(ok){result=c;if(++count>1)return false;}
            }
            return count==1;
        }
    }
    public static bool Apply(CharacterBinding from,CharacterBinding to,Vector3 normal,float offset,float tolerance) {
        return AuthoringTransaction.Run(from?from.workspace:null,"镜像选区与形状",()=>ApplyCore(from,to,normal,offset,tolerance,null,true));
    }
    internal static bool ApplyCore(CharacterBinding from,CharacterBinding to,Vector3 normal,float offset,float tolerance,Context context,bool rematch) {
        if(!from||!to||from==to||from.draft==to.draft||from.Root!=to.Root)throw new InvalidOperationException("指定同角色中独立的目标绑定。");
        if(tolerance<=0||float.IsNaN(tolerance)||float.IsInfinity(tolerance)||normal.sqrMagnitude<1e-8f)throw new InvalidOperationException("镜像平面和容差无效。");
        using var scope=from.workspace?from.workspace.UseTarget(from.targetId):null;
        var mirrored=ShapeEditing.Mirror(from.draft.shape,from.Bone,to.Bone,from.Root,normal,offset);
        var fitted=ShapeEditing.Mirror(from.draft.fitted.IsValid?from.draft.fitted:from.draft.shape,from.Bone,to.Bone,from.Root,normal,offset);
        bool matched=true;
        if(from.workspace||to.workspace) {
            if(from.workspace!=to.workspace)throw new InvalidOperationException("工作集镜像必须在同一工作集中。");
            var w=from.workspace;var a=w.regions.Single(r=>r.regionId==from.draft.regionId);var b=w.regions.Single(r=>r.regionId==to.draft.regionId);
            if(a==b)throw new InvalidOperationException("目标必须是另一区域，避免覆盖共享选区。");
            context=context??new Context(w);
            if(rematch){
                var results=context.sources.Select(_=>new List<int>()).ToArray();var used=new HashSet<(int,int)>();int total=0;
                foreach(var selection in a.meshSelections){var faces=selection.triangles;if(faces.Length==0)continue;
                    var src=w.sources.SingleOrDefault(s=>s.sourceId==selection.sourceId);if(src!=null&&src.referenceOnly)continue;
                    if(src==null||src.Mesh!=selection.mesh||CapsuleGeometry.Topology(src.Mesh)!=selection.topology)throw new InvalidOperationException("源选区拓扑失效。");
                    int s=Array.IndexOf(context.sources,src);var snapshot=context.surfaces[s];
                    foreach(int face in faces){total++;if(!context.Index(tolerance).Match(snapshot,face,normal,offset,out var winner)||!used.Add(winner)){matched=false;break;}results[winner.source].Add(winner.face);}
                    if(!matched)break;
                }
                matched&=total>0;
                // Clear stale references too, including referenceOnly meshes, without reading them.
                WorkspaceOperations.Edit(w,"镜像区域选区");b.meshSelections.Clear();b.revision++;
                foreach(var dependent in w.AllBindings.Where(p=>p.draft.regionId==b.regionId).Select(p=>p.draft).Distinct()){Undo.RecordObject(dependent,"镜像选区依赖");dependent.needsRefit=true;EditorUtility.SetDirty(dependent);}
                for(int i=0;i<context.sources.Length;i++)if(matched&&results[i].Count>0)WorkspaceOperations.SetSelection(w,b,context.sources[i],results[i].ToArray());
                context.matched[b.regionId]=matched;
            }else matched=context.matched[b.regionId];
        } else {
            DraftOperations.ValidateBinding(from);DraftOperations.ValidateBinding(to);
            if(from.draft.sourceMesh!=from.Renderer.sharedMesh||from.draft.topology!=CapsuleGeometry.Topology(from.Renderer.sharedMesh))throw new InvalidOperationException("源选区拓扑失效。");
            var a=new SurfaceSelection(CapsuleGeometry.Snapshot(from.Renderer,from.Root),MeshReadAccess.Data(from.Renderer.sharedMesh).triangles);
            var b=new SurfaceSelection(CapsuleGeometry.Snapshot(to.Renderer,to.Root),MeshReadAccess.Data(to.Renderer.sharedMesh).triangles);
            var faces=ShapeEditing.Match(a,from.draft.triangles,b,normal,offset,tolerance);matched=faces!=null&&faces.Length>0;
            Undo.RecordObject(to.draft,"镜像选区");to.draft.triangles=matched?faces:Array.Empty<int>();to.draft.sourceMesh=to.Renderer.sharedMesh;to.draft.topology=CapsuleGeometry.Topology(to.Renderer.sharedMesh);to.draft.targetBoneIndex=Array.IndexOf(to.Renderer.bones,to.Bone);
        }
        Undo.RecordObject(to.draft,"镜像形状");to.draft.shape=mirrored;to.draft.fitted=fitted;
        to.draft.needsRefit=!matched;to.draft.selectionPending=!matched;if(matched)RefreshBaseline(to);EditorUtility.SetDirty(to.draft);return matched;
    }
    public static void RefreshBaseline(CharacterBinding to) {
        if(to.workspace){var w=to.workspace;using var scope=w.UseTarget(to.targetId);var r=w.regions.Single(r=>r.regionId==to.draft.regionId);var points=WorkspaceOperations.Points(w,r);
            Undo.RecordObject(to.draft,"镜像内容基线");to.draft.contentSignature=WorkspaceOperations.Signature(w,r);to.draft.needsRefit=false;
            foreach(var peer in w.AllBindings.Where(p=>p.draft==to.draft)){Undo.RecordObject(peer,"共享镜像拟合基线");peer.regionRevision=r.revision;peer.poseSignature="";peer.posePoints=(Vector3[])points.Clone();EditorUtility.SetDirty(peer);}
        }else{Undo.RecordObject(to.draft,"镜像内容基线");to.draft.contentSignature=CapsuleGeometry.ContentSignature(to.Renderer.sharedMesh);}
    }
}
}
