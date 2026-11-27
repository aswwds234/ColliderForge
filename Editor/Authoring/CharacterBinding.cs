using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ColliderForge
{
    // Editor-only ledger; durable GlobalObjectIds require a saved scene.
    public sealed class CharacterBinding : ScriptableObject
    {
        [ThreadStatic] static Dictionary<string,UnityEngine.Object> readIdentityCache;
        sealed class IdentityReadScope : IDisposable {
            readonly Dictionary<string,UnityEngine.Object> previous;
            public IdentityReadScope(){previous=readIdentityCache;if(previous==null)readIdentityCache=new Dictionary<string,UnityEngine.Object>();}
            public void Dispose(){readIdentityCache=previous;}
        }
        // Synchronous read-only evaluation only. Never spans Apply, Undo, imports,
        // user events, or frames; those must observe live identity again.
        internal static IDisposable ReadIdentityScope()=>new IdentityReadScope();
        public int schemaVersion = 1;
        public string bindingId = Guid.NewGuid().ToString("N");
        public CapsuleDraft draft;
        public CharacterWorkspace workspace;
        public string targetId;
        public bool requiresRetarget;
        public string inheritedBindingId;
        [NonSerialized] public bool instanceWriteConfirmed;
        [NonSerialized] public bool variantWriteConfirmed;
        public int regionRevision;
        public string poseSignature;
        [SerializeField,HideInInspector,UnityEngine.Serialization.FormerlySerializedAs("posePoints")] Vector3[] legacyPosePoints=Array.Empty<Vector3>();
        [SerializeField,HideInInspector] byte[] compressedPose=Array.Empty<byte>();
        public Vector3[] posePoints { get => legacyPosePoints!=null&&legacyPosePoints.Length>0?legacyPosePoints:CompactSelection.Unpack(compressedPose); set {compressedPose=CompactSelection.Pack(value);legacyPosePoints=Array.Empty<Vector3>();} }
        public string rootId, rendererId, boneId;
        public string outputId;
        public string outputNodeToken;
        public string[] ownedOutputComponents=Array.Empty<string>();
        [NonSerialized] internal Component[] ragdollIdentityCache;
        [NonSerialized] internal Transform ragdollCacheRoot;
        [NonSerialized] Collider cachedOutput;
        [NonSerialized] string cachedOutputId;
        internal void CacheOutput(Collider value){cachedOutput=value;cachedOutputId=outputId;}
        public OutputProfile profile = new OutputProfile();
        public HurtMetadata hurt = new HurtMetadata();
        public string appliedAdapter;
        public string lastApplied;
        public string keptIntent;
        public string[] keptFields = Array.Empty<string>();
        public string[] orphanIds = Array.Empty<string>();
        public List<ReplacementReference> replacementReferences = new List<ReplacementReference>();
        public string detachedGroupId, detachedGroupAdapter, detachedBindingId, detachedGroupToken;
        public string[] detachedComponents = Array.Empty<string>();
        [NonSerialized] internal string detachedCacheId;
        [NonSerialized] internal Component[] detachedCache;
        [NonSerialized] internal Dictionary<string,Collider> orphanCache;
        public Transform Root => Resolve<Transform>(rootId);
        public Transform Bone => Resolve<Transform>(boneId);
        public SkinnedMeshRenderer Renderer => Resolve<SkinnedMeshRenderer>(rendererId);
        public CapsuleCollider Output => Resolve<CapsuleCollider>(outputId);
        public Collider OutputCollider {
            get {
                if(string.IsNullOrEmpty(outputId))return null;
                var direct=Resolve<Collider>(outputId);if(direct&&!EditorUtility.IsPersistent(direct))return direct;
                if(cachedOutput&&cachedOutputId==outputId&&cachedOutput.transform.parent==Bone)return cachedOutput;
                if(string.IsNullOrEmpty(outputNodeToken)||!Bone||!Bone.gameObject.scene.path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))return null;
                Collider found=null;
                foreach(Transform child in Bone) {
                    if(child.name!="CF_"+outputNodeToken&&child.name!="CF_Hurt_"+outputNodeToken&&child.name!="CF_Rag_"+outputNodeToken)continue;
                    var colliders=child.GetComponents<Collider>();if(colliders.Length!=1||found)return null;found=colliders[0];
                }
                return found;
            }
        }
        public static string Id(UnityEngine.Object obj) => GlobalObjectId.GetGlobalObjectIdSlow(obj).ToString();
        internal static bool SameOutput(CharacterBinding a,CharacterBinding b) {
            if(string.IsNullOrEmpty(a.outputId)||a.outputId!=b.outputId)return false;
            if(a.outputId!="GlobalObjectId_V1-0-00000000000000000000000000000000-0-0")return true;
            // LoadPrefabContents assigns the all-zero ID until its first save.
            // Token/root/parent resolution identifies the live output in that interval.
            Component left=AttackOutput.HasLedger(a)?(Component)AttackOutput.Output(a):a.OutputCollider;
            Component right=AttackOutput.HasLedger(b)?(Component)AttackOutput.Output(b):b.OutputCollider;
            return left&&left==right;
        }
        public static T Resolve<T>(string id) where T : UnityEngine.Object {
            if(readIdentityCache==null)return ResolveUncached<T>(id);
            var key=typeof(T).FullName+"|"+id;if(readIdentityCache.TryGetValue(key,out var cached))return cached as T;
            var result=ResolveUncached<T>(id);readIdentityCache[key]=result;return result;
        }
        static T ResolveUncached<T>(string id) where T : UnityEngine.Object {
            if(id=="GlobalObjectId_V1-0-00000000000000000000000000000000-0-0")return null;
            if(string.IsNullOrEmpty(id)||!GlobalObjectId.TryParse(id,out var gid))return null;
            var value=GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid) as T;
            if(value&&!EditorUtility.IsPersistent(value))return value;
            T found=null;
            foreach(var candidate in Resources.FindObjectsOfTypeAll<T>()) {
                if(EditorUtility.IsPersistent(candidate))continue;
                var candidateId=GlobalObjectId.GetGlobalObjectIdSlow(candidate);
                if(candidateId.assetGUID!=gid.assetGUID||candidateId.targetObjectId!=gid.targetObjectId||candidateId.targetPrefabId!=gid.targetPrefabId)continue;
                if(found)return null; // Ambiguous loaded contexts require explicit user recovery.
                found=candidate;
            }
            return found?found:value;
        }
    }
}


