using UnityEngine;
namespace ColliderForge
{
    // Matches PhysX primitive scale rules, including circular capsule end caps.
    public static class NativeShapeGeometry
    {
        public static Vector3 Scale(Transform parent,CapsuleShape local) {
            var m=parent.localToWorldMatrix*Matrix4x4.TRS(local.center,local.rotation,Vector3.one);
            CapsuleGeometry.ValidateMatrix(m,parent.name+" / 代理形状轴");
            return new Vector3(((Vector3)m.GetColumn(0)).magnitude,((Vector3)m.GetColumn(1)).magnitude,((Vector3)m.GetColumn(2)).magnitude);
        }
        public static CapsuleShape World(Transform parent,CapsuleShape local) {
            var scale=Scale(parent,local);var m=parent.localToWorldMatrix*Matrix4x4.TRS(local.center,local.rotation,Vector3.one);var result=local;
            result.center=parent.TransformPoint(local.center);result.rotation=Quaternion.LookRotation(m.GetColumn(2),m.GetColumn(1));
            result.size=Vector3.Scale(local.size,scale);
            result.radius=local.radius*(local.kind==ShapeKind.Sphere?Mathf.Max(scale.x,scale.y,scale.z):Mathf.Max(scale.x,scale.z));
            result.height=Mathf.Max(local.height*scale.y,2*result.radius);return result;
        }
        public static CapsuleShape Local(Transform parent,CapsuleShape original,CapsuleShape world) {
            original.center=parent.InverseTransformPoint(world.center);
            original.rotation=Quaternion.Inverse(parent.rotation)*world.rotation;
            var scale=Scale(parent,original);
            original.size=new Vector3(world.size.x/scale.x,world.size.y/scale.y,world.size.z/scale.z);
            original.radius=world.radius/(original.kind==ShapeKind.Sphere?Mathf.Max(scale.x,scale.y,scale.z):Mathf.Max(scale.x,scale.z));
            original.height=Mathf.Max(world.height/scale.y,2*original.radius);return original;
        }
        public static CapsuleShape AdaptFit(Transform parent,CapsuleShape local) {
            if(local.kind!=ShapeKind.Capsule)return local;
            var scale=Scale(parent,local);
            // Preserve the fitted axial segment after Unity scales the circular end caps.
            local.height=Mathf.Max(2*local.radius,local.height-2*local.radius+2*local.radius*Mathf.Max(scale.x,scale.z)/scale.y);
            return local;
        }
    }
}
