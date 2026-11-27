using System;
using UnityEngine;

namespace ColliderForge
{
    public enum ShapeKind { [UnityEngine.InspectorName("胶囊")] Capsule, [UnityEngine.InspectorName("盒体")] Box, [UnityEngine.InspectorName("球体")] Sphere }

    // The serialized type name is retained to keep v0.1/v0.2 assets readable.
    [Serializable]
    public struct CapsuleShape
    {
        public Vector3 center;
        public Quaternion rotation;
        public float radius;
        public float height;
        public ShapeKind kind;
        public Vector3 size;
        public bool IsValid => Finite(center.x) && Finite(center.y) && Finite(center.z) &&
            Finite(rotation.x) && Finite(rotation.y) && Finite(rotation.z) && Finite(rotation.w) &&
            Mathf.Abs(Quaternion.Dot(rotation, rotation) - 1) < .001f && ValidDimensions;
        bool ValidDimensions => kind == ShapeKind.Capsule ? Finite(radius) && Finite(height) && radius > 0 && height >= 2 * radius :
            kind == ShapeKind.Sphere ? Finite(radius) && radius > 0 :
            kind == ShapeKind.Box && Finite(size.x) && Finite(size.y) && Finite(size.z) && size.x > 0 && size.y > 0 && size.z > 0;
        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }

    // No scene references: reusable authoring intent only.
    public sealed class CapsuleDraft : ScriptableObject
    {
        public int schemaVersion = 2;
        public string regionId = Guid.NewGuid().ToString("N");
        public string setId = Guid.NewGuid().ToString("N");
        public string proxyId = Guid.NewGuid().ToString("N");
        public Mesh sourceMesh;
        public string topology;
        public string contentSignature;
        public int targetBoneIndex = -1;
        public bool needsRefit; public bool selectionPending;
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("triangles")] int[] legacyTriangles = Array.Empty<int>();
        public FaceRun[] faceRuns = Array.Empty<FaceRun>();
        public int[] triangles { get => legacyTriangles!=null&&legacyTriangles.Length>0?legacyTriangles:CompactSelection.Decode(faceRuns); set { faceRuns=CompactSelection.Encode(value);legacyTriangles=Array.Empty<int>(); } }
        public CapsuleShape fitted;
        public CapsuleShape shape;
        public string sampledAt; public string attackGroupId="default";
        public float weightThreshold = .5f;
        public bool includeChildren;
        public CoveragePolicy coveragePolicy;
        public float fitQuantile = .90f;
        public FitAxisSource axisSource;
        public string referenceChildId;
        public Vector3 manualAxis=Vector3.up, axisPointA, axisPointB=Vector3.up;
        public FitAxisSource fittedAxisSource;
    }
}

