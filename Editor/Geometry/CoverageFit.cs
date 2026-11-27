using System;
using System.Linq;
using UnityEngine;
namespace ColliderForge {
    public enum CoveragePolicy { [UnityEngine.InspectorName("完整包围")] FullEnclosure, [UnityEngine.InspectorName("优先贴合")] TightQuantile }
    public static class CoverageFit {
        // Quantile trims radial outliers about the coordinate-wise median. The report always
        // checks the complete original selection, including deliberately excluded vertices.
        public static CapsuleShape Fit(Vector3[] points,Vector3 axis,CapsuleDraft draft) {
            if(draft.coveragePolicy==CoveragePolicy.FullEnclosure)return CapsuleGeometry.Fit(points,axis,draft.shape.kind);
            if(points.Length==0)throw new InvalidOperationException("选区为空。");
            float Median(int c)=>points.Select(p=>p[c]).OrderBy(x=>x).ElementAt(points.Length/2);
            var center=new Vector3(Median(0),Median(1),Median(2));
            int count=Mathf.Clamp(Mathf.CeilToInt(points.Length*Mathf.Clamp(draft.fitQuantile,.5f,1)),1,points.Length);
            return CapsuleGeometry.Fit(points.OrderBy(p=>(p-center).sqrMagnitude).Take(count).ToArray(),axis,draft.shape.kind);
        }
        public static string Report(CapsuleDraft d,Vector3[] points,float tolerance=.0001f) =>
            $"{d.coveragePolicy} · 选区唯一顶点 {points.Count(p=>CapsuleGeometry.Contains(d.shape,p,tolerance))}/{points.Length} · 未覆盖 {points.Count(p=>!CapsuleGeometry.Contains(d.shape,p,tolerance))} · 骨骼局部容差 {tolerance:G} · 快照 {d.sampledAt}（当前检查姿态；非动作包络）";
    }
}
