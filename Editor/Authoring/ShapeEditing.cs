using System;
using UnityEngine;
namespace ColliderForge {
public static class ShapeEditing {
    public static CapsuleShape Refitted(CapsuleShape baseline,CapsuleShape manual,CapsuleShape next,bool preserve) {
        if(!preserve)return next;
        if(!baseline.IsValid||!manual.IsValid||baseline.kind!=next.kind||manual.kind!=next.kind||
            (next.kind!=ShapeKind.Sphere&&Quaternion.Angle(baseline.rotation,next.rotation)>1))
            throw new InvalidOperationException("类型或拟合轴向不兼容；请使用重置调整重新拟合。");
        next.center+=manual.center-baseline.center;
        next.rotation=manual.rotation*Quaternion.Inverse(baseline.rotation)*next.rotation;
        if(next.kind==ShapeKind.Box)next.size+=manual.size-baseline.size;
        else {next.radius+=manual.radius-baseline.radius;if(next.kind==ShapeKind.Capsule)next.height+=manual.height-baseline.height;}
        if(!next.IsValid)throw new InvalidOperationException("保留调整后尺寸无效；请使用重置调整。");return next;
    }
    public static Vector3 Reflect(Vector3 p,Vector3 normal,float offset) => p-2*(Vector3.Dot(p,normal.normalized)-offset)*normal.normalized;
    public static CapsuleShape Mirror(CapsuleShape s,Transform from,Transform to,Transform root,Vector3 normal,float offset) {
        if(!s.IsValid||normal.sqrMagnitude<1e-8f)throw new InvalidOperationException("镜像形状或平面无效。");
        CapsuleGeometry.ValidateTransform(from);CapsuleGeometry.ValidateTransform(to);CapsuleGeometry.ValidateTransform(root);
        var n=normal.normalized;var reflection=Matrix4x4.identity;
        for(int i=0;i<3;i++)for(int j=0;j<3;j++)reflection[i,j]-=2*n[i]*n[j];
        var map=root.localToWorldMatrix*reflection*root.worldToLocalMatrix;
        // A root-space reflection under anisotropic scale need not be a Euclidean
        // reflection. Reject that case rather than silently deforming a primitive.
        var x=map.MultiplyVector(Vector3.right);var y=map.MultiplyVector(Vector3.up);var z=map.MultiplyVector(Vector3.forward);
        if(Mathf.Abs(x.sqrMagnitude-1)+Mathf.Abs(y.sqrMagnitude-1)+Mathf.Abs(z.sqrMagnitude-1)+Mathf.Abs(Vector3.Dot(x,y))+Mathf.Abs(Vector3.Dot(x,z))+Mathf.Abs(Vector3.Dot(y,z))>.0001f)
            throw new InvalidOperationException("此镜面在非均匀角色根变换下产生斜切，无法精确镜像原生形状；请选择根缩放主轴镜面。");
        var world=NativeShapeGeometry.World(from,s);
        world.center=root.TransformPoint(Reflect(root.InverseTransformPoint(world.center),n,offset));
        world.rotation=Quaternion.LookRotation(map.MultiplyVector(world.rotation*Vector3.forward),map.MultiplyVector(world.rotation*Vector3.up));
        var local=NativeShapeGeometry.Local(to,s,world);var roundTrip=NativeShapeGeometry.World(to,local);
        if(local.kind==ShapeKind.Capsule&&Mathf.Abs(roundTrip.height-world.height)>.0001f)
            throw new InvalidOperationException("目标非均匀缩放无法精确表示镜像胶囊高度，请调整目标缩放或形状。");
        if(!local.IsValid)throw new InvalidOperationException("镜像结果尺寸无效。");return local;
    }
    // Full vertex-set match, unique and one-to-one. Ambiguous coincident surfaces fail closed.
    public static int[] Match(SurfaceSelection source,int[] faces,SurfaceSelection target,Vector3 normal,float offset,float tolerance) {
        var result=new System.Collections.Generic.List<int>();var used=new System.Collections.Generic.HashSet<int>();
        foreach(int f in faces){int found=-1;
            for(int t=0;t<target.indices.Length/3;t++){
                bool ok=false;
                for(int shift=0;shift<3;shift++){bool match=true;for(int j=0;j<3;j++)
                    if(Vector3.Distance(Reflect(source.vertices[source.indices[f*3+j]],normal,offset),target.vertices[target.indices[t*3+(shift-j+3)%3]])>tolerance)match=false;
                    if(match)ok=true;
                }
                if(ok){if(found>=0)return null;found=t;}
            }
            if(found<0||!used.Add(found))return null;result.Add(found);
        }return result.ToArray();
    }
}
}
