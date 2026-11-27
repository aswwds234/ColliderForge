using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ColliderForge {
public static class TemplateDefaults {
    public const string AssetPath="Packages/com.colliderforge/Editor/Templates/HumanoidDefault.asset";
    public static CharacterTemplate Humanoid() {
        var t=ScriptableObject.CreateInstance<CharacterTemplate>();t.name="Humanoid Default";t.templateId="colliderforge.humanoid.v1";t.rig=TemplateRig.Humanoid;t.mainRegionKey="chest";
        var hurt=new TemplateSet{key="hurt",name="HurtBox",profile=new OutputProfile{purpose=OutputPurpose.HurtBox}};
        // Physics writer belongs to stage 05; its complete configuration is available now.
        var rag=new TemplateSet{key="ragdoll",name="Ragdoll",generate=false,quantile=.85f,profile=new OutputProfile{purpose=OutputPurpose.Ragdoll}};
        t.sets.Add(hurt);t.sets.Add(rag);
        void Bone(string key,HumanBodyBones h,bool optional=false){t.bones.Add(new TemplateBone{key=key,humanBone=h,optional=optional,pattern="(?i)^"+h+"$"});}
        void Region(string key,HumanBodyBones h,ShapeKind shape,string tag,bool enabled=true){Bone(key,h,!enabled);t.regions.Add(new TemplateRegion{key=key,name=key,boneKey=key,enabled=enabled,hurt=new HurtMetadata{partTag=tag,isBullseye=key=="chest"}});hurt.shapes.Add(new TemplateShape{regionKey=key,kind=shape});}
        Region("head",HumanBodyBones.Head,ShapeKind.Sphere,"head");Bone("neck",HumanBodyBones.Neck,true);t.regions.Last().selectionBones.Add("neck");
        Region("chest",HumanBodyBones.Chest,ShapeKind.Box,"chest");t.bones.Last().alternatives.Add(HumanBodyBones.UpperChest);Bone("upperChest",HumanBodyBones.UpperChest,true);t.regions.Last().selectionBones.Add("upperChest");
        Region("abdomen",HumanBodyBones.Spine,ShapeKind.Capsule,"abdomen");Region("pelvis",HumanBodyBones.Hips,ShapeKind.Box,"pelvis");
        // Hips is often a motion root with only small pelvis transition weights.
        // This is a visible per-region rule; ordinary regions keep their .5 default.
        t.regions.Last().weightThreshold=.01f;
        foreach(bool left in new[]{true,false}) {
            string side=left?"left":"right";
            Region(side+"UpperArm",left?HumanBodyBones.LeftUpperArm:HumanBodyBones.RightUpperArm,ShapeKind.Capsule,"arm");
            Region(side+"LowerArm",left?HumanBodyBones.LeftLowerArm:HumanBodyBones.RightLowerArm,ShapeKind.Capsule,"arm");
            Region(side+"Hand",left?HumanBodyBones.LeftHand:HumanBodyBones.RightHand,ShapeKind.Box,"hand",false);
            Region(side+"UpperLeg",left?HumanBodyBones.LeftUpperLeg:HumanBodyBones.RightUpperLeg,ShapeKind.Capsule,"leg");
            Region(side+"LowerLeg",left?HumanBodyBones.LeftLowerLeg:HumanBodyBones.RightLowerLeg,ShapeKind.Capsule,"leg");
            Region(side+"Foot",left?HumanBodyBones.LeftFoot:HumanBodyBones.RightFoot,ShapeKind.Box,"foot",false);
        }
        void R(string key,string parent,float mass,float low,float high,float s1,float s2,ShapeKind shape=ShapeKind.Capsule){t.ragdoll.Add(new TemplateRagdollBone{boneKey=key,parentKey=parent,regionKey=key,massFraction=mass,twistLow=low,twistHigh=high,swing1=s1,swing2=s2,shape=shape});rag.shapes.Add(new TemplateShape{regionKey=key,kind=shape});}
        R("pelvis",null,.15f,0,0,0,0,ShapeKind.Box);R("chest","pelvis",.30f,-20,20,10,10,ShapeKind.Box);t.ragdoll.Last().mergedBoneKeys.AddRange(new[]{"abdomen","upperChest"});
        R("head","chest",.08f,-40,25,25,25,ShapeKind.Sphere);t.ragdoll.Last().mergedBoneKeys.Add("neck");
        foreach(string side in new[]{"left","right"}){R(side+"UpperArm","chest",.035f,-70,10,50,50);R(side+"LowerArm",side+"UpperArm",.025f,-90,0,0,10);R(side+"UpperLeg","pelvis",.10f,-20,70,30,30);R(side+"LowerLeg",side+"UpperLeg",.075f,-80,0,0,10);}
        return t;
    }
}
}
