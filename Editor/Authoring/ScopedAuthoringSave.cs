using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace ColliderForge
{
    // Unity's native SaveScene may also flush dirty assets. Restrict that implicit
    // flush for the synchronous, explicitly scoped SaveAll operation only.
    public sealed class ScopedAuthoringSave : AssetModificationProcessor
    {
        static HashSet<string> allowed;
        static Func<string> currentTarget;
        public static IDisposable Enter(IEnumerable<string> paths,Func<string> target=null)=>new Scope(paths,target);
        sealed class Scope : IDisposable
        {
            readonly HashSet<string> previous;
            readonly Func<string> previousTarget;
            public Scope(IEnumerable<string> paths,Func<string> target){previous=allowed;previousTarget=currentTarget;allowed=new HashSet<string>(paths,StringComparer.OrdinalIgnoreCase);currentTarget=target;}
            public void Dispose(){allowed=previous;currentTarget=previousTarget;}
        }
        static string[] OnWillSaveAssets(string[] paths)=>allowed==null?paths:paths.Where(p=>allowed.Contains(p)||string.Equals(p,currentTarget?.Invoke(),StringComparison.OrdinalIgnoreCase)).ToArray();
    }
}
