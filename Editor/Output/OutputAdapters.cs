using System;
using System.Collections.Generic;
using UnityEngine;
namespace ColliderForge {
// Controller/data adapters can use the same public contract without inheriting
// HurtMetadata or referring to a type in Assembly-CSharp.
public static class OutputAdapters {
    static readonly Dictionary<string,IOutputAdapter> items=new Dictionary<string,IOutputAdapter>{{"generic-region-v1",new GenericRegionAdapter()},{KccOutputAdapter.AdapterId,new KccOutputAdapter()},{RagdollOutputAdapter.AdapterId,new RagdollOutputAdapter()}};
    public static void Register(IOutputAdapter adapter) {
        if(adapter==null||string.IsNullOrEmpty(adapter.Id)||adapter.OwnedComponents==null||adapter.ReadableProperties==null)throw new ArgumentException("适配器必须声明身份、归属组件和可回读字段。");
        items[adapter.Id]=adapter;
    }
    public static IOutputAdapter Get(string id)=>items.TryGetValue(id,out var adapter)?adapter:throw new InvalidOperationException("未注册输出适配器："+id);
    public static string BuildPlan(string id,CharacterBinding binding) {
        var adapter=Get(id);var error=adapter.Validate(binding);if(!string.IsNullOrEmpty(error))throw new InvalidOperationException(error);
        return adapter.BuildPlan(binding);
    }
    // Called within the caller's Undo transaction. Ownership/validation is never bypassed.
    public static void Apply(string id,CharacterBinding binding,Collider target) {BuildPlan(id,binding);Get(id).Apply(binding,target);}
    public static object ReadBack(string id,CharacterBinding binding,Collider target)=>Get(id).ReadBack(binding,target);
}
}
