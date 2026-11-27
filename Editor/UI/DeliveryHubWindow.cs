using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
namespace ColliderForge {
 public sealed class DeliveryHubWindow : EditorWindow {
  const string Package="Packages/com.colliderforge/";
  public static void Open()=>WorkspaceWindow.OpenPage("home");
  public void CreateGUI(){
   rootVisualElement.Clear();rootVisualElement.Add(new Button(WorkspaceWindow.Open){text="打开 ColliderForge 中文工具界面"});
  }
  static string FilePath(string relative)=>Path.GetFullPath(Path.Combine(UnityEditor.PackageManager.PackageInfo.FindForAssetPath(Package+"package.json").resolvedPath,relative));
  internal static void OpenText(string file)=>EditorUtility.OpenWithDefaultApp(FilePath(file));
  public static void LoadPhysicsPreset(){ApplyPhysicsPreset();ProjectPhysicsWindow.Open();}
  internal static void ApplyPhysicsPreset(){var settings=ColliderForgeProjectSettings.instance;Undo.RecordObject(settings,"载入 RoR2 式逻辑物理预设");EditorJsonUtility.FromJsonOverwrite(File.ReadAllText(FilePath("Editor/Presets/RoR2PhysicsPreset.json")),settings);EditorUtility.SetDirty(settings);settings.Persist();}
 }
}
