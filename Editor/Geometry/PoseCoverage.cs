using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ColliderForge {
    [Serializable] public sealed class PoseSample {
        public AnimationClip clip;
        public float time;
        public float Frame => clip ? time * clip.frameRate : 0;
        public string Label => clip ? $"{clip.name} · 帧 {Frame:F2} ({time:F3}s)" : "当前参考姿态";
        public static PoseSample[] Uniform(IEnumerable<AnimationClip> clips, int count=8) {
            if(count<1||count>10000)throw new ArgumentOutOfRangeException(nameof(count));
            return clips.SelectMany(c=> { if(!c)throw new ArgumentException("动画丢失。"); return Enumerable.Range(0,count).Select(i=>new PoseSample{clip=c,time=count==1?0:c.length*i/(count-1)}); }).ToArray();
        }
        public static PoseSample[] Manual(AnimationClip clip,IEnumerable<float> frames) {
            if(!clip||clip.frameRate<=0)throw new ArgumentException("动画或帧率无效。");
            return frames.Select(f=>new PoseSample{clip=clip,time=f/clip.frameRate}).ToArray();
        }
    }
    public sealed class PoseCoverageFrame {
        public PoseSample sample;
        public Vector3[] points;
        public Vector3[] bodyPoints=Array.Empty<Vector3>(); // MovementHull: all body vertices in root space.
        public Matrix4x4 boneMatrix;
        public int covered;
        public int Total=>points.Length;
        public float Ratio=>Total==0?0:(float)covered/Total;
    }
    public sealed class PoseCoverageProxy {
        public CharacterBinding binding;
        public CapsuleShape shape;
        public Vector3[] referencePoints;
        public string signature, regionJson, draftJson;
        public readonly List<PoseCoverageFrame> frames=new List<PoseCoverageFrame>();
        public PoseCoverageFrame Worst=>frames.OrderBy(f=>f.Ratio).First();
    }
    public sealed class PoseCoverageReport {
        public CharacterWorkspace workspace;
        public string targetId,setId;
        public float tolerance;
        public double milliseconds;
        internal Func<bool> stateUnchanged;
        internal Func<bool> clipUnchanged;
        public readonly List<PoseCoverageProxy> proxies=new List<PoseCoverageProxy>();
        public int SampleCount=>proxies.Count==0?0:proxies[0].frames.Count;
    }
    public static class PoseCoverage {
        // The callback returns true to cancel. It is also the synchronous API boundary for CLI callers.
        public static PoseCoverageReport Check(CharacterWorkspace w,ShapeSet set,IEnumerable<PoseSample> samples=null,float tolerance=.0001f,Func<float,string,bool> progress=null) {
            if(!w||!w.Root||!w.sets.Contains(set))throw new InvalidOperationException("工作集或输出集无效。");
            if(w.targets.Count>0&&w.CurrentTarget==null)throw new InvalidOperationException("当前目标身份无效，请明确恢复。");
            if(float.IsNaN(tolerance)||float.IsInfinity(tolerance)||tolerance<0)throw new ArgumentOutOfRangeException(nameof(tolerance));
            var poses=(samples??new[]{new PoseSample()}).ToArray();
            if(poses.Length==0)throw new InvalidOperationException("请选择动画和至少一帧。");
            foreach(var pose in poses)if(pose==null||float.IsNaN(pose.time)||float.IsInfinity(pose.time)||pose.time<0||(pose.clip&&pose.time>pose.clip.length+.00001f))throw new ArgumentException("采样帧超出动画范围。");
            if(poses.Any(p=>p.clip)&&AnimationMode.InAnimationMode())throw new InvalidOperationException("已有动画预览会话；请先结束该预览。原会话保持不变。");
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var report=new PoseCoverageReport{workspace=w,targetId=w.CurrentTarget?.targetId,setId=set.setId,tolerance=tolerance};
            using var target=w.UseTarget(report.targetId);
            var root=w.Root;var transforms=root.GetComponentsInChildren<Transform>(true);var positions=transforms.Select(t=>t.localPosition).ToArray();var rotations=transforms.Select(t=>t.localRotation).ToArray();var scales=transforms.Select(t=>t.localScale).ToArray();var rootMatrix=root.localToWorldMatrix;
            var skins=root.GetComponentsInChildren<SkinnedMeshRenderer>(true);var weights=skins.Select(s=>Enumerable.Range(0,s.sharedMesh?s.sharedMesh.blendShapeCount:0).Select(s.GetBlendShapeWeight).ToArray()).ToArray();
            var clips=poses.Where(p=>p.clip).Select(p=>p.clip).Distinct().ToArray();var clipVersions=clips.Select(EditorUtility.GetDirtyCount).ToArray();var clipSignatures=clips.Select(ClipSignature).ToArray();
            report.stateUnchanged=()=> {
                if(!root||root.localToWorldMatrix!=rootMatrix)return false;
                for(int i=0;i<transforms.Length;i++)if(!transforms[i]||transforms[i].localPosition!=positions[i]||transforms[i].localRotation!=rotations[i]||transforms[i].localScale!=scales[i])return false;
                for(int i=0;i<skins.Length;i++){if(!skins[i]||!skins[i].sharedMesh||skins[i].sharedMesh.blendShapeCount!=weights[i].Length)return false;for(int b=0;b<weights[i].Length;b++)if(skins[i].GetBlendShapeWeight(b)!=weights[i][b])return false;}
                for(int i=0;i<clips.Length;i++)if(!clips[i]||EditorUtility.GetDirtyCount(clips[i])!=clipVersions[i])return false;
                return true;
            };
            report.clipUnchanged=()=>clips.Select((c,i)=>c&&ClipSignature(c)==clipSignatures[i]).All(v=>v);
            var bindings=set.proxies.Select(w.ForTarget).ToArray();
            if(bindings.Length==0)throw new InvalidOperationException("当前输出集没有代理。");
            foreach(var b in bindings)if(!b||!b.Bone||!b.draft||!b.draft.shape.IsValid)throw new InvalidOperationException("当前输出集代理无效："+(!b?"目标账本丢失":b.name+(!b.Bone?" 骨骼丢失":!b.draft?" 草稿丢失":" 形状无效")));
            foreach(var b in bindings)if(b.Root!=root||b.Bone!=w.regions.Single(r=>r.regionId==b.draft.regionId).Bone)throw new InvalidOperationException("代理与当前精确目标映射不一致。");
            // Scope-local maps: never reused after editing, Undo, reimport, or another Check.
            var regions=bindings.Select(b=>w.regions.Single(r=>r.regionId==b.draft.regionId)).Distinct().ToArray();
            var sources=bindings.Any(MovementHull.Is)?w.sources.Where(s=>!s.referenceOnly).ToArray():regions.SelectMany(r=>r.meshSelections.Where(s=>s.triangles.Length>0)).Select(s=>w.sources.Single(x=>x.sourceId==s.sourceId)).Where(s=>!s.referenceOnly).Distinct().ToArray();
            var topology=sources.ToDictionary(s=>s.sourceId,s=>CapsuleGeometry.Topology(s.Mesh));
            var signatures=sources.ToDictionary(s=>s.sourceId,s=>CapsuleGeometry.ContentSignature(s.Mesh));
            var indices=new Dictionary<string,List<(MeshSource source,int[] vertices)>>();
            foreach(var r in regions) {
                if(!r.Bone||!r.Bone.IsChildOf(w.Root))throw new InvalidOperationException("区域骨骼不属于目标。");
                var entries=new List<(MeshSource,int[])>();indices.Add(r.regionId,entries);
                foreach(var selection in r.meshSelections.Where(s=>s.triangles.Length>0)) {
                    var source=w.sources.Single(s=>s.sourceId==selection.sourceId);if(source.referenceOnly)continue;
                    if(!source.Renderer||!source.Renderer.transform.IsChildOf(w.Root)||source.Mesh!=selection.mesh||topology[source.sourceId]!=selection.topology)throw new InvalidOperationException("网格绑定或拓扑改变，请重新选择。");
                    var triangles=MeshReadAccess.Data(source.Mesh).triangles;
                    var verts=selection.triangles.SelectMany(f=>new[]{triangles[f*3],triangles[f*3+1],triangles[f*3+2]}).Distinct().OrderBy(i=>i).ToArray();
                    entries.Add((source,verts));
                }
                if(entries.Count==0)throw new InvalidOperationException("区域选区为空。");
            }
            void Cancel(float f,string label){if(progress?.Invoke(f,label)==true)throw new OperationCanceledException("多姿态检查已取消；原角色保持参考姿态。");}
            Cancel(0,"准备隔离角色");
            using var clone=new PoseSamplingClone(w.Root,sources);
            Vector3[] Points(RegionSelection region,Dictionary<string,Vector3[]> world,Transform space) {
                var inv=clone.Map(space).worldToLocalMatrix;
                return indices[region.regionId].SelectMany(entry=>entry.vertices.Select(i=>inv.MultiplyPoint3x4(world[entry.source.sourceId][i]))).ToArray();
            }
            Vector3[] Body(Dictionary<string,Vector3[]> world)=>w.sources.Where(s=>!s.referenceOnly).SelectMany(s=>world[s.sourceId].Select(clone.Root.transform.worldToLocalMatrix.MultiplyPoint3x4)).ToArray();
            var referenceWorld=clone.Snapshot(sources);
            foreach(var b in bindings) {
                var r=w.regions.Single(x=>x.regionId==b.draft.regionId);
                bool hull=MovementHull.Is(b);var reference=Points(r,referenceWorld,hull?b.Root:r.Bone);
                var ids=hull?w.sources.Where(s=>!s.referenceOnly).Select(s=>s.sourceId):r.meshSelections.Where(s=>s.triangles.Length>0&&!w.sources.Single(m=>m.sourceId==s.sourceId).referenceOnly).Select(s=>s.sourceId);
                // Preserve the MovementHull reference contract exactly (all body + torso,
                // with the same conversion path as default fitting and the write gate).
                // Sampling still uses the isolated clone; it must not replace that baseline.
                report.proxies.Add(new PoseCoverageProxy{binding=b,shape=b.draft.shape,referencePoints=hull?MovementHull.ReferencePoints(b):reference,signature=string.Join("|",ids.Select(id=>id+":"+signatures[id])),regionJson=JsonUtility.ToJson(r),draftJson=EditorJsonUtility.ToJson(b.draft)});
            }
            for(int f=0;f<poses.Length;f++) {
                Cancel((float)f/poses.Length,poses[f].Label);
                clone.Sample(poses[f],()=>Cancel((float)f/poses.Length,"AnimationMode · "+poses[f].Label));
                var world=clone.Snapshot(sources);
                for(int p=0;p<report.proxies.Count;p++) {
                    var row=report.proxies[p];var r=w.regions.Single(x=>x.regionId==row.binding.draft.regionId);
                    bool hull=MovementHull.Is(row.binding);var space=hull?row.binding.Root:r.Bone;var bone=clone.Map(space);var points=Points(r,world,space);
                    var frame=new PoseCoverageFrame{sample=poses[f],points=points,boneMatrix=bone.localToWorldMatrix,bodyPoints=hull?Body(world):Array.Empty<Vector3>()};
                    frame.covered=Count(row.shape,frame,tolerance);row.frames.Add(frame);
                    Cancel((f+(p+1f)/report.proxies.Count)/poses.Length,$"{poses[f].Label} · {row.binding.name}");
                }
            }
            clock.Stop();report.milliseconds=clock.Elapsed.TotalMilliseconds;return report;
        }
        public static CapsuleShape World(CapsuleShape local,Matrix4x4 bone) {
            var m=bone*Matrix4x4.TRS(local.center,local.rotation,Vector3.one);CapsuleGeometry.ValidateMatrix(m,"采样代理");
            var scale=new Vector3(((Vector3)m.GetColumn(0)).magnitude,((Vector3)m.GetColumn(1)).magnitude,((Vector3)m.GetColumn(2)).magnitude);
            var result=local;result.center=bone.MultiplyPoint3x4(local.center);result.rotation=Quaternion.LookRotation(m.GetColumn(2),m.GetColumn(1));result.size=Vector3.Scale(local.size,scale);
            result.radius=local.radius*(local.kind==ShapeKind.Sphere?Mathf.Max(scale.x,scale.y,scale.z):Mathf.Max(scale.x,scale.z));result.height=Mathf.Max(local.height*scale.y,2*result.radius);return result;
        }
        public static int Count(CapsuleShape shape,PoseCoverageFrame frame,float tolerance) {
            var native=World(shape,frame.boneMatrix);return frame.points.Count(p=>CapsuleGeometry.Contains(native,frame.boneMatrix.MultiplyPoint3x4(p),tolerance));
        }
        // Serialized AnimationClip JSON includes Unity's lazy native cache, which can change
        // on first evaluation without an author edit. Hash the actual curves and sampling settings.
        static string ClipSignature(AnimationClip clip) {
            using var stream=new System.IO.MemoryStream();using var writer=new System.IO.BinaryWriter(stream);
            writer.Write(clip.length);writer.Write(clip.frameRate);writer.Write(clip.legacy);writer.Write(clip.humanMotion);writer.Write((int)clip.wrapMode);
            writer.Write(JsonUtility.ToJson(AnimationUtility.GetAnimationClipSettings(clip)));
            foreach(var binding in AnimationUtility.GetCurveBindings(clip).OrderBy(b=>b.path+"|"+b.type.FullName+"|"+b.propertyName,StringComparer.Ordinal)) {
                writer.Write(binding.path);writer.Write(binding.type.FullName);writer.Write(binding.propertyName);var curve=AnimationUtility.GetEditorCurve(clip,binding);writer.Write((int)curve.preWrapMode);writer.Write((int)curve.postWrapMode);
                foreach(var key in curve.keys){writer.Write(key.time);writer.Write(key.value);writer.Write(key.inTangent);writer.Write(key.outTangent);writer.Write(key.inWeight);writer.Write(key.outWeight);writer.Write((int)key.weightedMode);}
            }
            foreach(var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip).OrderBy(b=>b.path+"|"+b.propertyName,StringComparer.Ordinal)) {
                writer.Write(binding.path);writer.Write(binding.type.FullName);writer.Write(binding.propertyName);foreach(var key in AnimationUtility.GetObjectReferenceCurve(clip,binding)){writer.Write(key.time);writer.Write(key.value?CharacterBinding.Id(key.value):"");}
            }
            writer.Flush();using var sha=System.Security.Cryptography.SHA256.Create();return Convert.ToBase64String(sha.ComputeHash(stream.ToArray()));
        }
        public static void ValidateReport(PoseCoverageReport report) {
            if(report==null||!report.workspace)throw new InvalidOperationException("检查报告已失效。");
            if(!report.stateUnchanged())throw new InvalidOperationException("动画版本、骨骼或姿态已改变，请重新检查。");
            if(!report.clipUnchanged())throw new InvalidOperationException("动画曲线或采样设置已改变，请重新检查。");
            var w=report.workspace;using var scope=w.UseTarget(report.targetId);
            foreach(var row in report.proxies) {
                var b=row.binding;if(!b||!w.AllBindings.Contains(b)||!b.Bone||EditorJsonUtility.ToJson(b.draft)!=row.draftJson)throw new InvalidOperationException("代理已改变，请重新检查。");
                var r=w.regions.Single(x=>x.regionId==b.draft.regionId);bool hull=MovementHull.Is(b);var points=hull?MovementHull.ReferencePoints(b):WorkspaceOperations.Points(w,r);
                var signature=hull?MovementHull.ReferenceSignature(b):WorkspaceOperations.Signature(w,r);
                if(JsonUtility.ToJson(r)!=row.regionJson||signature!=row.signature||points.Length!=row.referencePoints.Length||points.Zip(row.referencePoints,(a,c)=>(a-c).sqrMagnitude>1e-9f).Any(x=>x))throw new InvalidOperationException("选区、网格或参考姿态已改变，请重新检查。");
            }
        }
        public static void FitEnvelope(PoseCoverageReport report,IEnumerable<CharacterBinding> selected) {
            ValidateReport(report);var w=report.workspace;using var scope=w.UseTarget(report.targetId);
            var chosen=selected.Distinct().ToArray();if(chosen.Length==0)throw new InvalidOperationException("请选择包络代理。");
            var updates=chosen.Select(b=> {
                var row=report.proxies.Single(p=>p.binding==b);if(w.sets.Single(s=>s.setId==b.draft.setId).profile.purpose==OutputPurpose.AttackHitBox)throw new InvalidOperationException("攻击框为手摆数据，请手动编辑形状。");
                bool hull=MovementHull.Is(b);var points=row.frames.SelectMany(f=>f.points.Concat(f.bodyPoints)).Concat(row.referencePoints).ToArray();
                var shape=hull?MovementHull.FitEnvelope(points):NativeShapeGeometry.AdaptFit(b.Bone,CapsuleGeometry.Fit(points,FitAxes.Resolve(b,points),b.draft.shape.kind));
                // Full enclosure, not a pooled quantile: no individual frame may regress.
                foreach(var frame in row.frames)if(Count(shape,frame,report.tolerance)<frame.covered)throw new InvalidOperationException("包络不能维持各帧覆盖；未修改任何草稿。");
                return (row,shape);
            }).ToArray();
            AuthoringTransaction.Run(w,"多姿态包络拟合",()=> {
                foreach(var update in updates) {
                    var row=update.row;var b=row.binding;var d=b.draft;var r=w.regions.Single(x=>x.regionId==d.regionId);Undo.RecordObject(d,"多姿态包络形状");
                    d.shape=d.fitted=update.shape;d.needsRefit=false;d.selectionPending=false;d.contentSignature=row.signature;d.sampledAt=DateTime.Now.ToString("s")+" 多姿态包络";d.fittedAxisSource=d.axisSource;
                    if(MovementHull.Is(b))MovementHull.RecordReferenceBaseline(b,row.referencePoints);
                    else foreach(var peer in w.AllBindings.Where(p=>p.draft==d)){Undo.RecordObject(peer,"包络参考姿态基线");peer.poseSignature="";peer.posePoints=(Vector3[])row.referencePoints.Clone();peer.regionRevision=r.revision;EditorUtility.SetDirty(peer);}
                    EditorUtility.SetDirty(d);
                }
                return true;
            });
        }
    }
}
