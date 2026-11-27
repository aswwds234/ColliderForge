using UnityEngine;
namespace ColliderForge {
// Only this small object participates in the native Undo stack. The journal is
// separate, so Unity never rewinds its conflict baseline with the marker.
internal sealed class PersistentUndoMarker : ScriptableObject {
    public string journal;
    public int phase;
}
}
