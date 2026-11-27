using System;
using UnityEngine;
namespace ColliderForge {
// ReadBack returns adapter-specific data without a direct controller dependency.
public interface IOutputAdapter {
    string Id {get;}
    string Version {get;}
    Type[] OwnedComponents {get;}
    string[] OwnedProperties {get;}
    string[] ReadableProperties {get;}
    string Validate(CharacterBinding binding);
    string BuildPlan(CharacterBinding binding);
    void Apply(CharacterBinding binding,Collider target);
    object ReadBack(CharacterBinding binding,Collider target);
    bool Owns(CharacterBinding binding,Component component);
}
}
