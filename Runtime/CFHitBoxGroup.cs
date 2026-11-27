using System;
using UnityEngine;
namespace ColliderForge.Runtime {
public enum CFHitBoxKind { Capsule, Box, Sphere }
[Serializable] public sealed class CFHitBox {
    public string shapeId, attackGroupId;
    public Transform attachment;
    public CFHitBoxKind kind;
    public Vector3 localPosition, size=Vector3.one;
    public Quaternion localRotation=Quaternion.identity;
    public float radius=.25f, height=1;
    // Query geometry follows the same scaled primitive convention as the editor.
    // Sheared/negative hierarchies are rejected rather than silently queried incorrectly.
    public bool TryWorld(out Vector3 center,out Quaternion rotation,out Vector3 dimensions,out float worldRadius,out float worldHeight) {
        center=default;rotation=Quaternion.identity;dimensions=default;worldRadius=worldHeight=0;
        if(!attachment)return false; for(var t=attachment;t;t=t.parent)if(t.localScale.x<=0||t.localScale.y<=0||t.localScale.z<=0)return false;
        var m=attachment.localToWorldMatrix*Matrix4x4.TRS(localPosition,localRotation,Vector3.one);
        var x=(Vector3)m.GetColumn(0);var y=(Vector3)m.GetColumn(1);var z=(Vector3)m.GetColumn(2);
        var scale=new Vector3(x.magnitude,y.magnitude,z.magnitude);
        if(!Finite(scale)||scale.x<=0||scale.y<=0||scale.z<=0||Vector3.Dot(Vector3.Cross(x,y),z)<=0||
            Mathf.Abs(Vector3.Dot(x.normalized,y.normalized))+Mathf.Abs(Vector3.Dot(x.normalized,z.normalized))+Mathf.Abs(Vector3.Dot(y.normalized,z.normalized))>.0001f)return false;
        center=m.MultiplyPoint3x4(Vector3.zero);rotation=Quaternion.LookRotation(z,y);dimensions=Vector3.Scale(size,scale);
        worldRadius=radius*(kind==CFHitBoxKind.Sphere?Mathf.Max(scale.x,scale.y,scale.z):Mathf.Max(scale.x,scale.z));worldHeight=Mathf.Max(height*scale.y,2*worldRadius);
        return Finite(center)&&Finite(dimensions)&&Finite(worldRadius)&&Finite(worldHeight)&&Mathf.Abs(Quaternion.Dot(localRotation,localRotation)-1)<.001f&&
            (kind==CFHitBoxKind.Box?size.x>0&&size.y>0&&size.z>0:kind==CFHitBoxKind.Sphere?radius>0:kind==CFHitBoxKind.Capsule&&radius>0&&height>=2*radius);
    }
    static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
    static bool Finite(Vector3 v)=>Finite(v.x)&&Finite(v.y)&&Finite(v.z);
}
// Pure runtime data: no Awake/OnEnable, physics components or attack timing.
[DisallowMultipleComponent] public sealed class CFHitBoxGroup : MonoBehaviour {
    [HideInInspector] public string authoringKey;
    public CFHitBox[] shapes=Array.Empty<CFHitBox>();
}
}
