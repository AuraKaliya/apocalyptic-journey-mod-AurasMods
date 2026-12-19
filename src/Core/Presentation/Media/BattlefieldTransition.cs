using System;

namespace Aura.Core.Presentation.Media;

// A pending view has its own lease. Keep the previous frame until the replacement
// has usable geometry, even when preparation finishes synchronously from cache.
internal sealed class BattlefieldTransition<T> where T:class
{
    internal T? Visible {get;private set;}
    internal T? Loading {get;private set;}
    internal bool Owns(T item)=>Visible==item||Loading==item;
    internal void Start(T next,Action<T> release)
    {
        var obsolete=Loading;
        Loading=next;
        if(obsolete!=null)release(obsolete);
    }
    internal bool Present(T ready,Func<bool> draw,Action<T> activate,Action<T> release)
    {
        if(Loading!=ready||!draw()||Loading!=ready)return false;
        activate(ready);
        if(Loading!=ready)return false;
        var old=Visible;
        Visible=ready;
        Loading=null;
        if(old!=null)release(old);
        return true;
    }
    internal void Cancel(Action<T> release)
    {
        var pending=Loading;
        Loading=null;
        if(pending!=null)release(pending);
    }
    internal void Clear(Action<T> release)
    {
        var old=Visible;
        Visible=null;
        Cancel(release);
        if(old!=null)release(old);
    }
}
