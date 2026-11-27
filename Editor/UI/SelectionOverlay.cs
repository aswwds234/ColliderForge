using System;using System.Linq;using UnityEditor;using UnityEngine;using UnityEngine.Rendering;
namespace ColliderForge {
// Render the complete selection in one draw, without changing the picking snapshot.
internal sealed class SelectionOverlay:IDisposable {
 Mesh mesh;Material material;SurfaceSelection source;int[] faces=Array.Empty<int>();
 public void Draw(SurfaceSelection surface,int[] selection,Color color,CompareFunction depth){
  if(selection.Length==0)return;
  if(!mesh){mesh=new Mesh{hideFlags=HideFlags.HideAndDontSave,indexFormat=IndexFormat.UInt32};}
  if(source!=surface||!faces.SequenceEqual(selection)){mesh.Clear();mesh.vertices=surface.vertices;var indices=new int[selection.Length*3];for(int i=0;i<selection.Length;i++){int f=selection[i];if(f<0||f>=surface.indices.Length/3)throw new InvalidOperationException("选区拓扑失效");Array.Copy(surface.indices,f*3,indices,i*3,3);}mesh.triangles=indices;faces=(int[])selection.Clone();source=surface;}
  if(!material){var shader=AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.colliderforge/Editor/UI/SelectionOverlay.shader");if(!shader)throw new InvalidOperationException("选区预览着色器丢失");material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};}
  material.SetColor("_Color",color);material.SetInt("_ZTest",(int)depth);material.SetPass(0);Graphics.DrawMeshNow(mesh,Matrix4x4.identity);
 }
 public void Dispose(){if(mesh)UnityEngine.Object.DestroyImmediate(mesh);if(material)UnityEngine.Object.DestroyImmediate(material);source=null;faces=Array.Empty<int>();}
}
}
