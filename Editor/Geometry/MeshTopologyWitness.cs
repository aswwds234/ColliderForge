using System;using System.Linq;using UnityEngine;using UnityEngine.Rendering;
namespace ColliderForge {
// Per-window immutable topology witness. Reuse the SHA only after comparing
// every field the canonical serializer hashes, including submesh boundaries.
internal sealed class MeshTopologyWitness {
 Mesh source;int vertices;MeshTopology[] modes;int[][] indices;string hash;
 public string Read(Mesh mesh){mesh=MeshReadAccess.Data(mesh);var count=mesh.subMeshCount;var nextModes=new MeshTopology[count];var nextIndices=new int[count][];for(int i=0;i<count;i++){nextModes[i]=mesh.GetTopology(i);nextIndices[i]=mesh.GetIndices(i);}
 bool same=source==mesh&&vertices==mesh.vertexCount&&modes!=null&&modes.SequenceEqual(nextModes)&&indices.Length==count;for(int i=0;same&&i<count;i++)same=indices[i].SequenceEqual(nextIndices[i]);
 if(same)return hash;var fresh=CapsuleGeometry.Topology(mesh);source=mesh;vertices=mesh.vertexCount;modes=nextModes;indices=nextIndices;hash=fresh;return hash;
 }
}
}
