using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;
namespace ColliderForge.Runtime {
// Combat policy belongs to the consumer; only the required physics shape is ensured.
[DisallowMultipleComponent]
public sealed class HurtRegion : MonoBehaviour {
    public Collider target;
    public string bindingId, regionId, partTag, customData;
    public string[] groupTags = Array.Empty<string>();
    public GameObject owner;
    public Transform aimAnchor;
    [FormerlySerializedAs("mainTarget")] public bool isBullseye;
    public bool isSniperTarget, isPriorityTarget, isIgnoredByFriendlyProjectiles;
    public enum DamageModifier { [UnityEngine.InspectorName("普通")] Normal=0, [UnityEngine.InspectorName("旧版狙击目标")] [Obsolete] SniperTarget=1, [UnityEngine.InspectorName("弱点")] Weak=2, [UnityEngine.InspectorName("屏障")] Barrier=3 }
    public DamageModifier damageModifier;
    public HurtRegionGroup group;
    public int indexInGroup = -1;
    [HideInInspector] public Rigidbody ownedRigidbody;
    void Awake() {
        if (!target || target.gameObject != gameObject) target=GetComponent<Collider>();
        if(target) target.isTrigger=false;
        var body=GetComponent<Rigidbody>();
        if(!body) body=gameObject.AddComponent<Rigidbody>();
        body.isKinematic=true;body.useGravity=false;
    }
    public static bool TryGet(Collider hit, out HurtRegion region) {
        region=hit?hit.GetComponent<HurtRegion>():null;
        return region && region.target==hit && region.owner;
    }
}
// Example caller policy: clear once per attack/query, never stored by the output component.
public sealed class ExampleHitCollector {
    readonly HashSet<GameObject> seen=new HashSet<GameObject>();
    public void BeginQuery()=>seen.Clear();
    public bool Accept(Collider hit,out HurtRegion region)=>HurtRegion.TryGet(hit,out region)&&seen.Add(region.owner);
}
}
