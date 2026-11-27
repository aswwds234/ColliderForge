using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine.UIElements;
using UnityEditor.UIElements;
using UnityEngine;
namespace ColliderForge {
public static class EditorText {
 public static string Name(Enum value){if(value==null)return "";var field=value.GetType().GetField(value.ToString());return field?.GetCustomAttribute<InspectorNameAttribute>()?.displayName??Word(value.ToString());}
 static readonly Dictionary<string,string> Words=new Dictionary<string,string>{
 {"Create","新建"},{"Update","更新"},{"Keep","保持"},{"Replace","替换"},{"Delete","删除"},{"Skip","跳过"},{"Draft","草稿"},{"Synced","已同步"},{"Modified","已修改"},{"ExternallyModified","外部已修改"},{"Conflict","冲突"},{"Missing","缺失"},{"Valid","有效"},{"Invalid","无效"},{"BindingInvalid","绑定失效"},{"TopologyInvalid","拓扑失效"},{"UnsupportedTransform","变换不受支持"},{"EmptySelection","选区为空"},{"NeedsRefit","待重新拟合"},{"LayerMissing","缺少物理层"},{"MatrixInvalid","碰撞矩阵无效"},{"GroupInvalid","分组无效"},{"Generic","通用碰撞"},{"HurtBox","受击区域"},{"Ragdoll","布娃娃"},{"MovementHull","移动胶囊"},{"AttackHitBox","攻击形状"}};
 static readonly Dictionary<string,string> Terms=new Dictionary<string,string>{
 {"CharacterTemplate","角色模板"},{"CharacterJoint","角色关节"},{"SkinnedMeshRenderer","蒙皮网格渲染器"},{"MovementHull","移动胶囊"},{"AttackHitBox","攻击形状"},{"HurtBox","受击区域"},{"HurtRegion","受击区域组件"},{"Humanoid","人形"},{"Generic","通用"},{"Ragdoll","布娃娃"},{"Renderer","网格渲染器"},{"Rigidbody","刚体"},{"Collider","碰撞体"},{"Authoring","工作集"},{"Inspector","检查器"},{"Prefab Stage","预制体编辑模式"},{"Prefab","预制体"},{"Variant","变体"},{"Base","基础预制体"},{"Scene","场景视图"},{"Layer","物理层"},{"Trigger","触发器"},{"Play","运行模式"},{"N/A","不适用"}};
 static readonly Dictionary<string,string> AllTerms=System.Linq.Enumerable.ToDictionary(System.Linq.Enumerable.Select(System.Linq.Enumerable.GroupBy(System.Linq.Enumerable.Concat(Terms,Words),p=>p.Key),g=>System.Linq.Enumerable.First(g)),p=>p.Key,p=>p.Value);
 static readonly Regex Terminology=new Regex(@"(?<![A-Za-z0-9_])(?:"+string.Join("|",System.Linq.Enumerable.Select(AllTerms.Keys,Regex.Escape))+@")(?![A-Za-z0-9_])");
 public static string Text(string text)=>string.IsNullOrEmpty(text)?text:Terminology.Replace(text,m=>AllTerms[m.Value]);
 public static void Localize(VisualElement root){
   root.Query<HelpBox>().ForEach(box=>box.text=Text(box.text));
   root.Query<Button>().ForEach(button=>button.text=Text(button.text));
   root.Query<Label>().ForEach(label=>{if(label.GetFirstAncestorOfType<ObjectField>()!=null&&!label.ClassListContains("unity-base-field__label"))return;if(label.GetFirstAncestorOfType<TextField>()!=null&&!label.ClassListContains("unity-base-field__label"))return;var translated=Text(label.text);if(translated!=label.text){if(string.IsNullOrEmpty(label.tooltip))label.tooltip=label.text;label.text=translated;}});
 }
 public static string Word(string value)=>value!=null&&Words.TryGetValue(value,out var text)?text:value;
}
}
