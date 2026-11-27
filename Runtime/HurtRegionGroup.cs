using System;
using UnityEngine;
namespace ColliderForge.Runtime {
[DisallowMultipleComponent]
public sealed class HurtRegionGroup : MonoBehaviour {
    public HurtRegion[] regions=Array.Empty<HurtRegion>();
    public HurtRegion mainRegion;
    [HideInInspector] public string authoringId;
    public static bool TryGet(GameObject owner,out HurtRegionGroup group) {
        group=owner?owner.GetComponent<HurtRegionGroup>():null;return group;
    }
    public void SetRegionsActive(bool active) {
        foreach(var region in regions)if(region&&region.target)region.target.enabled=active;
    }
}
}
