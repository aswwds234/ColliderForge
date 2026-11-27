using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using ColliderForge.Runtime;
namespace ColliderForge {
public static class HurtOutputControls {
 public static void Add(VisualElement parent,CharacterBinding b,Action refresh){
  var f=new Foldout{text="输出用途 / 受击区域",value=false};parent.Add(f);
  var p=HurtOutput.Profile(b);var m=HurtOutput.Metadata(b);UnityEngine.Object asset=b.workspace?(UnityEngine.Object)b.workspace:b;
  void Change(Action a){Undo.RecordObject(asset,"编辑输出配置");a();EditorUtility.SetDirty(asset);}
  void Text(string label,string value,Action<string> set,string name=null){var t=new TextField(label){value=value,name=name};t.RegisterValueChangedCallback(e=>Change(()=>set(e.newValue)));f.Add(t);}
  void Toggle(string label,bool value,Action<bool> set,string name=null){var t=new Toggle(label){value=value,name=name};t.RegisterValueChangedCallback(e=>Change(()=>set(e.newValue)));f.Add(t);}
  var purpose=new EnumField("用途",p.purpose);purpose.RegisterValueChangedCallback(e=>{Change(()=>p.purpose=(OutputPurpose)e.newValue);refresh();});f.Add(purpose);
  if(p.purpose==OutputPurpose.MovementHull||p.purpose==OutputPurpose.AttackHitBox||p.purpose==OutputPurpose.Ragdoll){f.Add(new Label(p.purpose==OutputPurpose.MovementHull?"MovementHull：仅管理 KCC 半径 / 高度 / Y 偏移；不改变根 Layer，不新增组件":p.purpose==OutputPurpose.AttackHitBox?"AttackHitBox 仅手摆形状数据，按 attackGroupId 分组；不生成 Collider / Layer":"Ragdoll：骨骼刚体 / CharacterJoint / 固定布娃娃层；整个 Rig 原子写入"));if(p.purpose==OutputPurpose.Ragdoll)ProjectPhysicsWindow.AddGuide(f);return;}
  if(p.purpose==OutputPurpose.Generic){
   Toggle("明确管理原生物理字段",p.configureNative,v=>{p.configureNative=v;refresh();});
   if(p.configureNative){
    var key=new EnumField("物理层用途",p.layerKey);key.RegisterValueChangedCallback(e=>Change(()=>{p.layerKey=(PhysicsLayerKey)e.newValue;p.layerKeyConfirmed=true;}));f.Add(key);
    if(!p.layerKeyConfirmed)f.Add(new Button(()=>{Change(()=>p.layerKeyConfirmed=true);refresh();}){text="确认使用所选逻辑键"});
    Toggle("Trigger",p.trigger,v=>p.trigger=v);Toggle("Enabled",p.enabled,v=>p.enabled=v);
    var material=new ObjectField("Physics Material"){objectType=typeof(PhysicsMaterial),value=p.material};material.RegisterValueChangedCallback(e=>Change(()=>p.material=e.newValue as PhysicsMaterial));f.Add(material);
   }
   return;
  }
  f.Add(new Label("EntityPrecise · 固定非 Trigger · 独立运动学 Rigidbody（无重力）"));ProjectPhysicsWindow.AddGuide(f);
  Text("适配器 ID（空=内置）",p.adapterId,v=>p.adapterId=v);
  if(p.strategy==HurtStrategy.TriggerEvents)f.Add(new HelpBox("旧 Trigger 接入策略不可应用，请执行迁移受击分组。",HelpBoxMessageType.Warning));
  var tags=new List<string>{""};tags.AddRange(ColliderForgeProjectSettings.instance.partTags);if(!tags.Contains(m.partTag))tags.Add(m.partTag);
  var part=new PopupField<string>("部位表",tags,m.partTag){name="hurt-part"};part.RegisterValueChangedCallback(e=>{Change(()=>m.partTag=e.newValue);refresh();});f.Add(part);
  Text("自定义 partTag",m.partTag,v=>m.partTag=v,"hurt-custom-part");Text("分组（逗号分隔）",m.groupTags,v=>m.groupTags=v);
  Toggle("可瞄准 isBullseye",m.isBullseye,v=>m.isBullseye=v,"hurt-bullseye");Toggle("狙击目标",m.isSniperTarget,v=>m.isSniperTarget=v,"hurt-sniper");Toggle("优先目标",m.isPriorityTarget,v=>m.isPriorityTarget=v,"hurt-priority");Toggle("友军投射物忽略标记",m.isIgnoredByFriendlyProjectiles,v=>m.isIgnoredByFriendlyProjectiles=v,"hurt-friendly");
  var damage=new EnumField("伤害修饰",m.damageModifier){name="hurt-damage"};damage.RegisterValueChangedCallback(e=>Change(()=>m.damageModifier=(HurtRegion.DamageModifier)e.newValue));f.Add(damage);
  var ids=new List<string>{""};ids.AddRange(HurtOutput.Peers(b).Select(x=>x.draft.regionId).Distinct());if(!ids.Contains(p.mainRegionId))ids.Add(p.mainRegionId);
  string Label(string id)=>string.IsNullOrEmpty(id)?"自动（chest 优先）":(b.workspace?b.workspace.regions.FirstOrDefault(r=>r.regionId==id)?.name:"区域")+" · "+id.Substring(0,Math.Min(6,id.Length));
  var main=new PopupField<string>("主区域",ids,p.mainRegionId,Label,Label){name="hurt-main"};main.RegisterValueChangedCallback(e=>{Change(()=>p.mainRegionId=e.newValue);refresh();});f.Add(main);
  var owner=new ObjectField("Owner"){objectType=typeof(GameObject),value=b.workspace?b.workspace.ResolveReference<GameObject>(m.ownerId):CharacterBinding.Resolve<GameObject>(m.ownerId)};owner.RegisterValueChangedCallback(e=>Change(()=>m.ownerId=e.newValue?(b.workspace?b.workspace.ReferenceId(e.newValue):CharacterBinding.Id(e.newValue)):""));f.Add(owner);
  var aim=new ObjectField("Aim Anchor"){objectType=typeof(Transform),value=b.workspace?b.workspace.ResolveReference<Transform>(m.aimAnchorId):CharacterBinding.Resolve<Transform>(m.aimAnchorId),name="hurt-aim"};aim.RegisterValueChangedCallback(e=>Change(()=>m.aimAnchorId=e.newValue?(b.workspace?b.workspace.ReferenceId(e.newValue):CharacterBinding.Id(e.newValue)):""));f.Add(aim);
  Text("Custom Data",m.customData,v=>m.customData=v);
  f.Add(new Button(()=>{HurtOutput.RemoveOutput(b);refresh();}){text="删除受控受击输出（可撤销）"});f.Add(new Button(refresh){text="刷新输出计划"});
 }
}
}

