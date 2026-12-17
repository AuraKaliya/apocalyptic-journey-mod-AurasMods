using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private sealed class Window
    {
        internal readonly (ViewId,ScopeRef) Key;
        internal string? Selection;
        internal Window((ViewId,ScopeRef) key)=>Key=key;
    }
    private readonly List<Window> windows=new();

    // Model order and sibling indices may change during a redraw. Only an actual open pushes a window.
    private void ReconcileWindows()
    {
        bool Captures(Mounted m)=>m.Root!=null&&(UsesDetailWindow(m.Instance)||
            m.Definition.Mount.Surface==ViewSurface.Overlay&&m.Definition.CapturesInput);
        var was=windows.LastOrDefault();
        var selected=SelectedObject;
        if(was!=null&&selected!=null&&mounted.TryGetValue(was.Key,out var prior)&&prior.Root!=null&&
           selected.transform.IsChildOf(prior.Root.transform))was.Selection=selected.name;
        windows.RemoveAll(w=>!mounted.TryGetValue(w.Key,out var item)||!Captures(item));
        foreach(var pair in mounted)
            if(Captures(pair.Value)&&!windows.Any(w=>w.Key.Equals(pair.Key)))windows.Add(new Window(pair.Key));
        var top=windows.LastOrDefault();
        overlayOwnsInput=top!=null;
        if(top!=null)
        {
            if(was==null&&modal==null)previousWindowFocus=selected;
            if(inputShield==null)
            {
                inputShield=Node("Aura.Core.WindowBackdrop",Overlay());Stretch(inputShield);
                inputShield.AddComponent<Image>().color=new Color(0,0,0,.28f);
            }
            var window=mounted[top.Key];
            // Nested inspections and confirmations must keep the opaque parent backdrop.
            inputShield.GetComponent<Image>().color=windows.Any(w=>UsesDetailWindow(mounted[w.Key].Instance))
                ?new Color32(7,6,26,255):new Color(0,0,0,.28f);
            overlayFocus=window.Root;
            inputShield.transform.SetAsLastSibling();
            overlayFocus.transform.SetAsLastSibling();
            if(was!=top&&modal==null)
            {
                if(top.Selection!=null&&window.Widgets.TryGetValue(top.Selection,out var widget)&&widget.Object!=null&&
                    widget.Object.activeInHierarchy&&widget.Object.GetComponent<Selectable>()?.IsInteractable()==true)
                    EventSystem.current?.SetSelectedGameObject(widget.Object);
                Diag.For(log,"gui.window.changed")?.Write(("view",window.Instance.View.Id.LocalId),("count",windows.Count));
            }
        }
        else if(inputShield!=null)
        {
            inputShield.SetActive(false);Destroy(inputShield);inputShield=null;overlayFocus=null;
            if(modal==null&&previousWindowFocus!=null&&previousWindowFocus.activeInHierarchy)
                EventSystem.current?.SetSelectedGameObject(previousWindowFocus);
            previousWindowFocus=null;
        }
    }
}
