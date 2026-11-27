using System;
using System.Linq;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using ColliderForge.Runtime;

namespace ColliderForge {
public enum RagdollPreset { FlatGround, SideImpact, Slope }
[Serializable] public sealed class RagdollPreviewResult {
    public RagdollPreset preset;
    public int steps,bodies;
    public bool finite=true,settled,isolated;
    public float maximumSpeed,finalSpeed,finalAngularSpeed,threshold=50;
    public string finalAngularBody,diagnostics;
    public bool Passed=>isolated&&steps==250&&finite&&maximumSpeed<=threshold&&settled;
    public override string ToString()=>preset+": "+(Passed?"通过":"失败")+" · 5s / "+steps+" steps / "+bodies+" bodies · max "+maximumSpeed.ToString("F3")+" m/s · final "+finalSpeed.ToString("F3")+" m/s / "+finalAngularSpeed.ToString("F3")+" rad/s · finite="+finite+" settled="+settled;
}
public static class RagdollPreview {
    public static RagdollPreviewResult Run(CFRagdollRig source,RagdollPreset preset,float threshold=50,bool detailedDiagnostics=false) {
        if(!source||source.bodies.Length==0||!float.IsFinite(threshold)||threshold<=0)throw new InvalidOperationException("需要已应用的有效 Rig 和速度阈值。");
        Validate(source);
        var scene=EditorSceneManager.NewPreviewScene();GameObject clone=null;PhysicsMaterial material=null;
        try {
            var physics=scene.GetPhysicsScene();if(!physics.IsValid()||physics==Physics.defaultPhysicsScene)throw new InvalidOperationException("预览场景没有独立PhysicsScene，拒绝模拟用户场景。");
            clone=UnityEngine.Object.Instantiate(source.gameObject);SceneManager.MoveGameObjectToScene(clone,scene);clone.name="ColliderForge isolated ragdoll";
            foreach(var behaviour in clone.GetComponentsInChildren<Behaviour>(true))if(!(behaviour is CFRagdollRig))behaviour.enabled=false;
            var rig=clone.GetComponent<CFRagdollRig>();if(rig.bodies.Any(b=>!b)||rig.colliders.Any(c=>!c))throw new InvalidOperationException("Rig列表不完整。");
            Validate(rig);if(rig.bodies.Any(b=>b.gameObject.scene!=scene)||rig.colliders.Any(c=>c.gameObject.scene!=scene)||rig.joints.Any(j=>j&&j.gameObject.scene!=scene))throw new InvalidOperationException("复制后的组件未完全隔离。");
            foreach(var c in clone.GetComponentsInChildren<Collider>(true))if(!rig.colliders.Contains(c)&&!c.GetComponent<HurtRegion>())c.enabled=false;
            foreach(var b in clone.GetComponentsInChildren<Rigidbody>(true))if(!rig.bodies.Contains(b)){b.isKinematic=true;b.useGravity=false;}
            var result=new RagdollPreviewResult{preset=preset,bodies=rig.bodies.Length,threshold=threshold,isolated=true};
            clone.transform.position=Vector3.zero;clone.transform.rotation=Quaternion.Euler(0,0,8)*clone.transform.rotation;
            foreach(var c in rig.colliders)c.enabled=true;Physics.SyncTransforms();float min=rig.colliders.Min(c=>c.bounds.min.y);clone.transform.position+=Vector3.up*(.15f-min);
            var floor=new GameObject("Preview floor");SceneManager.MoveGameObjectToScene(floor,scene);floor.layer=ColliderForgeProjectSettings.instance.Resolve(PhysicsLayerKey.World);floor.transform.position=new Vector3(0,-.5f,0);if(preset==RagdollPreset.Slope)floor.transform.rotation=Quaternion.Euler(0,0,10);
            var box=floor.AddComponent<BoxCollider>();box.size=new Vector3(40,1,40);material=new PhysicsMaterial("Preview ground"){staticFriction=.6f,dynamicFriction=.6f,bounciness=0};box.sharedMaterial=material;
            rig.EnterRagdoll(preset==RagdollPreset.SideImpact?Vector3.right*4:Vector3.zero);Physics.SyncTransforms();
            float endSpeed=0,endAngular=0;
            for(int step=0;step<250;step++){
                physics.Simulate(.02f);result.steps++;
                foreach(var body in rig.bodies){var p=body.position;var q=body.rotation;var v=body.linearVelocity;var a=body.angularVelocity;result.finite&=Finite(p)&&Finite(v)&&Finite(a)&&float.IsFinite(q.x)&&float.IsFinite(q.y)&&float.IsFinite(q.z)&&float.IsFinite(q.w);result.maximumSpeed=Mathf.Max(result.maximumSpeed,v.magnitude);if(step>=225){endSpeed=Mathf.Max(endSpeed,v.magnitude);if(a.magnitude>endAngular){endAngular=a.magnitude;result.finalAngularBody=body.name;} }}
            }
            result.finalSpeed=endSpeed;result.finalAngularSpeed=endAngular;result.settled=endSpeed<=.1f&&endAngular<=.2f;
            if(!result.settled||detailedDiagnostics){var lines=new System.Collections.Generic.List<string>();foreach(var body in rig.bodies)lines.Add(body.name+" v="+body.linearVelocity.magnitude+" angular="+body.angularVelocity.magnitude+" position="+body.position);
                var contacts=rig.colliders.Concat(new Collider[]{box}).ToArray();for(int i=0;i<rig.colliders.Length;i++)for(int k=i+1;k<contacts.Length;k++){var a=contacts[i];var b=contacts[k];bool connected=k<rig.bodies.Length&&(rig.joints[i]&&rig.joints[i].connectedBody==rig.bodies[k]||rig.joints[k]&&rig.joints[k].connectedBody==rig.bodies[i]);if(!connected&&Physics.ComputePenetration(a,a.transform.position,a.transform.rotation,b,b.transform.position,b.transform.rotation,out _,out float depth))lines.Add("penetration "+a.transform.parent.name+" / "+(b==box?"floor":b.transform.parent.name)+" = "+depth);}
                result.diagnostics=string.Join("\n",lines);
            }
            return result;
        }finally{EditorSceneManager.ClosePreviewScene(scene);if(material)UnityEngine.Object.DestroyImmediate(material);}
    }
    static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
    static void Validate(CFRagdollRig rig) {
        bool Inside(Component c)=>c&&c.transform.IsChildOf(rig.transform);
        if(rig.bodies.Length!=rig.colliders.Length||rig.bodies.Length!=rig.joints.Length||rig.bodies.Distinct().Count()!=rig.bodies.Length||rig.colliders.Distinct().Count()!=rig.colliders.Length||rig.bodies.Any(b=>!Inside(b))||rig.colliders.Any(c=>!Inside(c))||rig.joints.Any(j=>j&&(!Inside(j)||!rig.bodies.Contains(j.connectedBody)))||rig.animator&&!Inside(rig.animator))throw new InvalidOperationException("Rig含外部引用、空项或重复组件，拒绝复制/模拟。");
        for(int i=0;i<rig.bodies.Length;i++)if(RagdollOutput.ExpectedBody(rig.colliders[i])!=rig.bodies[i]||rig.joints[i]&&rig.joints[i].transform!=rig.bodies[i].transform)throw new InvalidOperationException("Rig实际刚体归属不符。");
    }
}
}

