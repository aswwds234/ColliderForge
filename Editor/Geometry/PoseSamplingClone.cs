using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace ColliderForge {
    // Only inert geometry and the Animator are copied. User scripts, colliders and rigidbodies
    // never execute in the preview; original objects are never sampled or temporarily edited.
    public sealed class PoseSamplingClone : IDisposable {
        public Scene Scene {get;private set;}
        public GameObject Root {get;private set;}
        readonly Dictionary<Transform,Transform> transforms=new Dictionary<Transform,Transform>();
        readonly Dictionary<string,Renderer> renderers=new Dictionary<string,Renderer>();
        readonly List<Object> owned=new List<Object>();
        Action reset;
        GameObject animationRoot;
        bool ownAnimationMode,disposed;
        public Transform Map(Transform original)=>transforms.TryGetValue(original,out var value)?value:throw new InvalidOperationException("采样骨骼不属于精确目标层级。");
        public PoseSamplingClone(Transform original,IEnumerable<MeshSource> sources) {
            try {
                CapsuleGeometry.ValidateTransform(original);Scene=EditorSceneManager.NewPreviewScene();
                Transform Copy(Transform source,Transform parent) {
                    var go=new GameObject(source.name){hideFlags=HideFlags.HideAndDontSave};SceneManager.MoveGameObjectToScene(go,Scene);
                    var t=go.transform;t.SetParent(parent,false);t.localPosition=source.localPosition;t.localRotation=source.localRotation;t.localScale=source.localScale;transforms.Add(source,t);
                    foreach(Transform child in source)Copy(child,t);return t;
                }
                Root=Copy(original,null).gameObject;Root.transform.SetPositionAndRotation(original.position,original.rotation);Root.transform.localScale=original.lossyScale;
                foreach(var source in sources) {
                    var renderer=source.Renderer;if(!renderer)throw new InvalidOperationException("来源已丢失。");
                    var go=Map(renderer.transform).gameObject;Renderer copy;
                    if(renderer is SkinnedMeshRenderer skin) {
                        var clone=go.AddComponent<SkinnedMeshRenderer>();clone.sharedMesh=skin.sharedMesh;clone.bones=skin.bones.Select(b=>b?Map(b):null).ToArray();clone.rootBone=skin.rootBone?Map(skin.rootBone):null;
                        clone.updateWhenOffscreen=true;clone.quality=skin.quality;clone.localBounds=skin.localBounds;
                        for(int i=0;i<skin.sharedMesh.blendShapeCount;i++)clone.SetBlendShapeWeight(i,skin.GetBlendShapeWeight(i));copy=clone;
                    } else {
                        go.AddComponent<MeshFilter>().sharedMesh=source.Mesh;copy=go.AddComponent<MeshRenderer>();
                    }
                    copy.sharedMaterials=renderer.sharedMaterials;copy.enabled=true;renderers.Add(source.sourceId,copy);
                }
                var animators=original.GetComponentsInChildren<Animator>(true);
                if(animators.Length>1)throw new InvalidOperationException("目标有多个 Animator；请为独立动画角色建立明确目标。");
                animationRoot=Root;
                if(animators.Length==1) {
                    var source=animators[0];var animator=Map(source.transform).gameObject.AddComponent<Animator>();animationRoot=animator.gameObject;
                    animator.avatar=source.avatar;animator.applyRootMotion=false;animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
                    // Unity's SampleAnimationClip requires a controller when an Animator exists.
                    if(source.runtimeAnimatorController)animator.runtimeAnimatorController=source.runtimeAnimatorController;
                    else {var controller=new AnimatorController{hideFlags=HideFlags.HideAndDontSave};controller.AddLayer("Pose sampling");owned.Add(controller);foreach(var layer in controller.layers)owned.Add(layer.stateMachine);animator.runtimeAnimatorController=controller;}
                }
                reset=Capture();
            } catch {Dispose();throw;}
        }
        Action Capture() {
            var ts=transforms.Values.ToArray();var positions=ts.Select(t=>t.localPosition).ToArray();var rotations=ts.Select(t=>t.localRotation).ToArray();var scales=ts.Select(t=>t.localScale).ToArray();
            var skins=renderers.Values.OfType<SkinnedMeshRenderer>().ToArray();var weights=skins.Select(s=>Enumerable.Range(0,s.sharedMesh.blendShapeCount).Select(s.GetBlendShapeWeight).ToArray()).ToArray();
            return ()=>{for(int i=0;i<ts.Length;i++)if(ts[i]){ts[i].localPosition=positions[i];ts[i].localRotation=rotations[i];ts[i].localScale=scales[i];}for(int i=0;i<skins.Length;i++)if(skins[i])for(int b=0;b<weights[i].Length;b++)skins[i].SetBlendShapeWeight(b,weights[i][b]);};
        }
        public void Sample(PoseSample sample,Action sampledCallback=null) {
            if(disposed)throw new ObjectDisposedException(nameof(PoseSamplingClone));
            if(AnimationMode.InAnimationMode())throw new InvalidOperationException("已有动画预览会话；原会话保持不变。");
            reset();if(!sample.clip)return;
            if(sample.clip.humanMotion&&(!animationRoot.GetComponent<Animator>()||!animationRoot.GetComponent<Animator>().isHuman))throw new InvalidOperationException("Humanoid 动画需要有效 Humanoid Avatar。");
            var selection=Selection.objects;Action sampled=null;
            try {
                AnimationMode.StartAnimationMode();ownAnimationMode=true;
                AnimationMode.BeginSampling();
                try{AnimationMode.SampleAnimationClip(animationRoot,sample.clip,sample.time);sampledCallback?.Invoke();}
                finally{AnimationMode.EndSampling();}
                sampled=Capture();
            } finally {
                if(ownAnimationMode){AnimationMode.StopAnimationMode();ownAnimationMode=false;}
                if(!Selection.objects.SequenceEqual(selection))Selection.objects=selection;
            }
            sampled?.Invoke();
        }
        public Dictionary<string,Vector3[]> Snapshot(IEnumerable<MeshSource> sources) {
            var result=new Dictionary<string,Vector3[]>();
            foreach(var source in sources) {
                var renderer=renderers[source.sourceId];CapsuleGeometry.ValidateTransform(renderer.transform);Vector3[] vertices;
                if(renderer is SkinnedMeshRenderer skin) {var mesh=new Mesh();try{skin.BakeMesh(mesh,true);vertices=mesh.vertices;}finally{Object.DestroyImmediate(mesh);}}
                else vertices=MeshReadAccess.Data(source.Mesh).vertices;
                var matrix=renderer.localToWorldMatrix;for(int i=0;i<vertices.Length;i++)vertices[i]=matrix.MultiplyPoint3x4(vertices[i]);result.Add(source.sourceId,vertices);
            }
            return result;
        }
        public void Dispose() {
            if(disposed)return;disposed=true;
            try{if(ownAnimationMode){AnimationMode.StopAnimationMode();ownAnimationMode=false;}}
            finally{if(Scene.IsValid())EditorSceneManager.ClosePreviewScene(Scene);foreach(var item in owned)if(item)Object.DestroyImmediate(item);Root=null;}
        }
    }
}
