using System;
using System.Collections.Generic;
using UnityEngine;

namespace ColliderForge
{
    public enum TemplateRig { [UnityEngine.InspectorName("人形骨架")] Humanoid, [UnityEngine.InspectorName("通用骨架")] Generic }
    [Serializable] public sealed class TemplateBone {
        public string key, pattern;
        public HumanBodyBones humanBone=HumanBodyBones.LastBone;
        public List<HumanBodyBones> alternatives=new List<HumanBodyBones>();
        public bool optional;
    }
    [Serializable] public sealed class TemplateRegion {
        public string key, name, boneKey;
        public bool enabled=true, includeChildren;
        public float weightThreshold=.5f;
        public List<string> selectionBones=new List<string>(), excludedBones=new List<string>();
        public HurtMetadata hurt=new HurtMetadata();
    }
    [Serializable] public sealed class TemplateShape {
        public string regionKey, referenceChildKey;
        public ShapeKind kind=ShapeKind.Capsule;
        public FitAxisSource axis=FitAxisSource.BoneDirection;
        public Vector3 manualAxis=Vector3.up, pointA, pointB=Vector3.up;
        public bool overrideCoverage;
        public CoveragePolicy coverage=CoveragePolicy.TightQuantile;
        public float quantile=.90f;
    }
    [Serializable] public sealed class TemplateSet {
        public string key, name;
        public bool generate=true;
        public CoveragePolicy coverage=CoveragePolicy.TightQuantile;
        public float quantile=.90f;
        public Color color=Color.cyan;
        public OutputProfile profile=new OutputProfile();
        public List<TemplateShape> shapes=new List<TemplateShape>();
    }
    // Rule data, not physics components. Stage 05 consumes these exact CharacterJoint limits.
    [Serializable] public sealed class TemplateRagdollBone {
        public string boneKey, parentKey, regionKey;
        public List<string> mergedBoneKeys=new List<string>();
        public ShapeKind shape=ShapeKind.Capsule;
        public float massFraction, twistLow=-20, twistHigh=20, swing1=30, swing2=30;
        public bool needsConfirmation;
    }
    [Serializable] public sealed class ResolvedRagdollBone {
        public bool enabled=true, confirmed, crossBranchConfirmed, flipAxis;
        public float massOverride;
        public TemplateRagdollBone rule;
        public string boneId, parentBoneId;
        public List<string> mergedBoneIds=new List<string>();
    }
    [Serializable] public sealed class ResolvedTemplateBone { public TemplateBone rule;public string boneId; }
    [CreateAssetMenu(menuName="ColliderForge/Character Template")]
    public sealed class CharacterTemplate : ScriptableObject {
        public TemplateRig rig=TemplateRig.Generic;
        public string templateId=Guid.NewGuid().ToString("N");
        // Ambiguous names fail closed; the UI exposes this rule and source reference toggles.
        public string bodyPattern="(?i)(body|torso|head|^skin$)", referencePattern="(?i)(cloth|garment|shirt|pants|hair|hat|armor|armour|cape|weapon|accessor|shoe)";
        public int dominantVertexThreshold=30, mergeChainSegments=1;
        public float minimumCoverage=.90f, totalMass=70, minimumMass=.5f;
        public int solverIterations=20,solverVelocityIterations=4;
        public string mainRegionKey;
        public List<TemplateBone> bones=new List<TemplateBone>();
        public List<TemplateRegion> regions=new List<TemplateRegion>();
        public List<TemplateSet> sets=new List<TemplateSet>();
        public List<TemplateRagdollBone> ragdoll=new List<TemplateRagdollBone>();
    }
}
