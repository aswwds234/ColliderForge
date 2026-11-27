using System;
using UnityEngine;

namespace ColliderForge.Runtime {
// No controller dependency: the caller stops locomotion before entering the rig.
[DisallowMultipleComponent]
public sealed class CFRagdollRig : MonoBehaviour {
    public string authoringId;
    public string[] bindingIds=Array.Empty<string>();
    public Rigidbody[] bodies=Array.Empty<Rigidbody>();
    public Collider[] colliders=Array.Empty<Collider>();
    public CharacterJoint[] joints=Array.Empty<CharacterJoint>();
    public Animator animator;
    public bool alwaysEnableColliders;
    [Range(1,255)] public int solverIterations=20,solverVelocityIterations=4;
    // Serialized object references are a second witness independent of editable
    // runtime arrays and recycled GlobalObjectIds. Unity remaps these per instance.
    [SerializeField,HideInInspector] CFRagdollRig authoredRig;
    [SerializeField,HideInInspector] Rigidbody[] authoredBodies=Array.Empty<Rigidbody>();
    [SerializeField,HideInInspector] Collider[] authoredColliders=Array.Empty<Collider>();
    [SerializeField,HideInInspector] CharacterJoint[] authoredJoints=Array.Empty<CharacterJoint>();
    [SerializeField,HideInInspector] bool[] authoredHasJoint=Array.Empty<bool>();
    public bool HasExactAuthoringReferences() {
        if(authoredRig!=this||authoredBodies.Length!=bodies.Length||authoredColliders.Length!=colliders.Length||authoredJoints.Length!=joints.Length||authoredHasJoint.Length!=joints.Length)return false;
        for(int i=0;i<bodies.Length;i++)if(!bodies[i]||!colliders[i]||authoredBodies[i]!=bodies[i]||authoredColliders[i]!=colliders[i]||authoredHasJoint[i]!=(bool)joints[i]||authoredJoints[i]!=joints[i])return false;
        return true;
    }
#if UNITY_EDITOR
    public void RecordAuthoringReferences(){authoredRig=this;authoredBodies=(Rigidbody[])bodies.Clone();authoredColliders=(Collider[])colliders.Clone();authoredJoints=(CharacterJoint[])joints.Clone();authoredHasJoint=new bool[joints.Length];for(int i=0;i<joints.Length;i++)authoredHasJoint[i]=joints[i];}
#endif
    public bool IsRagdoll {get;private set;}
    bool animatorWasEnabled;
    void Awake(){SetAnimationState();}
    void SetAnimationState(){foreach(var b in bodies)if(b)b.isKinematic=true;foreach(var c in colliders)if(c)c.enabled=alwaysEnableColliders;}
    public void EnterRagdoll(Vector3 inheritVelocity) {
        if(!float.IsFinite(inheritVelocity.x)||!float.IsFinite(inheritVelocity.y)||!float.IsFinite(inheritVelocity.z))throw new ArgumentException("Velocity must be finite.");
        if(IsRagdoll)return;
        animatorWasEnabled=animator&&animator.enabled;if(animator)animator.enabled=false;
        foreach(var c in colliders)if(c)c.enabled=true;
        foreach(var b in bodies)if(b){b.solverIterations=solverIterations;b.solverVelocityIterations=solverVelocityIterations;b.isKinematic=false;b.linearVelocity=inheritVelocity;b.angularVelocity=Vector3.zero;b.WakeUp();}
        IsRagdoll=true;
    }
    public void ExitRagdoll() {
        if(!IsRagdoll){SetAnimationState();return;}
        foreach(var b in bodies)if(b&&!b.isKinematic){b.linearVelocity=Vector3.zero;b.angularVelocity=Vector3.zero;}
        SetAnimationState();if(animator)animator.enabled=animatorWasEnabled;IsRagdoll=false;
    }
}
}
