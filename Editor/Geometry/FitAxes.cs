using System;
using System.Linq;
using UnityEngine;
namespace ColliderForge
{
    public enum FitAxisSource { [UnityEngine.InspectorName("骨骼方向")] BoneDirection, [UnityEngine.InspectorName("自动主轴")] PCA, [UnityEngine.InspectorName("两点定轴")] TwoPoints, [UnityEngine.InspectorName("手动方向")] Manual }
    public static class FitAxes
    {
        public static Vector3 Resolve(CharacterBinding b,Vector3[] points) {
            var d=b.draft;var bone=b.Bone;Vector3 axis;
            switch(d.axisSource) {
                case FitAxisSource.PCA:axis=Principal(points);break;
                case FitAxisSource.TwoPoints:axis=d.axisPointB-d.axisPointA;break;
                case FitAxisSource.Manual:axis=d.manualAxis;break;
                default:
                    var child=b.workspace?b.workspace.ResolveReference<Transform>(d.referenceChildId):CharacterBinding.Resolve<Transform>(d.referenceChildId);
                    if(!string.IsNullOrEmpty(d.referenceChildId)&&(!child||child.parent!=bone))throw new InvalidOperationException("参考子骨骼失效；请明确重新绑定子骨骼。");
                    if(!child)foreach(Transform candidate in bone)if(candidate.localPosition.sqrMagnitude>1e-12f&&!candidate.GetComponent<Renderer>()&&!candidate.GetComponent<Collider>()){child=candidate;break;}
                    axis=child?bone.InverseTransformPoint(child.position):Vector3.up;break;
            }
            if(axis.sqrMagnitude<1e-12f||!float.IsFinite(axis.x)||!float.IsFinite(axis.y)||!float.IsFinite(axis.z))throw new InvalidOperationException("拟合轴为空或两点重合。");
            return axis.normalized;
        }
        public static Vector3 Principal(Vector3[] points) {
            if(points.Length==0)throw new InvalidOperationException("选区为空。");
            var mean=points.Aggregate(Vector3.zero,(s,p)=>s+p)/points.Length;
            var m=new Matrix4x4();foreach(var point in points){var v=point-mean;for(int i=0;i<3;i++)for(int j=0;j<3;j++)m[i,j]+=v[i]*v[j];}
            // Try all bases; select largest Rayleigh quotient with stable axis tie ordering.
            Vector3 best=Vector3.up;float score=-1;
            foreach(var seed in new[]{Vector3.up,Vector3.right,Vector3.forward}) {
                var a=seed;for(int n=0;n<48;n++){var next=m.MultiplyVector(a);if(next.sqrMagnitude<1e-20f)break;a=next.normalized;}
                float value=Vector3.Dot(a,m.MultiplyVector(a));if(value>score+Mathf.Max(1e-8f,Mathf.Abs(score)*1e-6f)){best=a;score=value;}
            }
            int major=0;for(int i=1;i<3;i++)if(Mathf.Abs(best[i])>Mathf.Abs(best[major]))major=i;
            return best[major]<0?-best:best;
        }
    }
}
