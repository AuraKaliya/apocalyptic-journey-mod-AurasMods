using System;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using Aura.Core.GUI;
using Aura.Core.Hosting;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation;

// Trusted Core templates are hash-pinned. Third-party passive summaries keep their stricter PrefabPool.Draw path.
internal sealed class CommonControls : IDisposable
{
    private readonly PrefabPool pool;
    private readonly Action<string> log;
    private bool unavailable;
    private CommonTheme? theme;
    internal CommonTheme? Theme
    {
        get
        {
            if(unavailable)return null;
            if(theme!=null)return theme;
            try{return theme=new CommonTheme(Load(CommonBindings.ControlTheme.Asset).transform);}
            catch(Exception e){Fail(CommonBindings.ControlTheme.Asset,e);return null;}
        }
    }
    private int next;

    internal CommonControls(Func<byte[]> read,Action<string> log)
    {
        this.log=log;
        pool=new PrefabPool((_,_)=>read(),log);
        FrameWork.Enqueue("view.common.warm",Warm,()=>!unavailable,FramePriority.Idle);
    }
    private GameObject Load(string asset)=>pool.Get("Core",CommonBindings.BundleName,asset);
    private bool Warm()
    {
        string path=CommonBindings.Assets[next++];
        try{Load(path);}
        catch(Exception e){Fail(path,e);}
        return unavailable||next==CommonBindings.Assets.Length;
    }
    private void Fail(string asset,Exception error)
    {
        unavailable=true;
        Diag.For(log,"gui.native.unavailable")?.Write(("surface",asset),("reason",error.GetBaseException()));
    }

    internal T? Create<T>(string asset,Transform parent,Func<Transform,T> bind) where T:class
    {
        if(unavailable)return null;
        GameObject? instance=null;
        try
        {
            instance=Object.Instantiate(Load(asset),parent,false);
            if(instance.layer!=parent.gameObject.layer)
                foreach(var part in instance.GetComponentsInChildren<Transform>(true))part.gameObject.layer=parent.gameObject.layer;
            return bind(instance.transform);
        }
        catch(Exception e)
        {
            if(instance!=null)Object.Destroy(instance);
            Fail(asset,e);
            return null;
        }
    }

    internal static bool UsesTemplate(ViewComponent node,bool settings,bool choice)=>settings||choice||node.StyledAction||
        node.Kind==ComponentKind.Search||node.Resource is "settings.heading" or "settings.section" or "settings.segments";

    internal Parts? Create(ViewComponent node,Transform parent)=>node.Kind switch
    {
        ComponentKind.Row=>Create(CommonBindings.Row.Asset,parent,t=>new Parts(new CommonBindings.Row(t))),
        ComponentKind.Column=>Create(CommonBindings.Column.Asset,parent,t=>new Parts(new CommonBindings.Column(t))),
        ComponentKind.Scroll=>Create(CommonBindings.Scroll.Asset,parent,t=>new Parts(new CommonBindings.Scroll(t))),
        ComponentKind.Button when node.ActionRole==GuiActionRole.Switch=>
            Create(CommonBindings.Switch.Asset,parent,t=>new Parts(new CommonBindings.Switch(t))),
        ComponentKind.Button when node.ActionRole==GuiActionRole.Category=>
            Create(CommonBindings.Tab.Asset,parent,t=>new Parts(new CommonBindings.Tab(t))),
        ComponentKind.Button when node.ActionRole==GuiActionRole.Segment=>
            Create(CommonBindings.Segment.Asset,parent,t=>new Parts(new CommonBindings.Segment(t))),
        ComponentKind.Button when node.ActionRole==GuiActionRole.CheckBox=>
            Create(CommonBindings.ToggleButton.Asset,parent,t=>new Parts(new CommonBindings.ToggleButton(t))),
        ComponentKind.Button=>Create(CommonBindings.TextButton.Asset,parent,t=>new Parts(new CommonBindings.TextButton(t))),
        ComponentKind.Text when node.Resource=="settings.heading"=>
            Create(CommonBindings.Heading.Asset,parent,t=>new Parts(new CommonBindings.Heading(t))),
        ComponentKind.Text when node.Resource=="settings.section"=>
            Create(CommonBindings.Section.Asset,parent,t=>new Parts(new CommonBindings.Section(t))),
        ComponentKind.Text=>
            Create(CommonBindings.Label.Asset,parent,t=>new Parts(new CommonBindings.Label(t))),
        ComponentKind.Search=>Create(CommonBindings.SearchBox.Asset,parent,t=>new Parts(new CommonBindings.SearchBox(t))),
        ComponentKind.Input or ComponentKind.ConfirmedInput=>
            Create(CommonBindings.InputField.Asset,parent,t=>new Parts(new CommonBindings.InputField(t))),
        _=>null
    };

    internal sealed class Parts
    {
        internal readonly LayoutElement Size;
        internal readonly Image? Background,Icon,Focus,Selection,Busy,Frame;
        internal readonly TextMeshProUGUI? Caption;
        internal readonly CommonBindings.Scroll? Scroll;
        internal readonly TMP_InputField? Field;
        internal readonly RectTransform? Viewport;
        internal readonly TextMeshProUGUI? Value,Hint;
        internal readonly CommonBindings.TextButton? Clear;
        internal readonly CommonBindings.Switch? Switch;
        internal readonly CommonBindings.ToggleButton? Toggle;
        internal readonly HorizontalOrVerticalLayoutGroup? Layout;
        internal Parts(CommonBindings.Label item){Size=item.Size;Caption=item.Text;}
        internal Parts(CommonBindings.Row item){Size=item.Size;Layout=item.Layout;Background=item.Background;}
        internal Parts(CommonBindings.Column item){Size=item.Size;Layout=item.Layout;Background=item.Background;}
        internal Parts(CommonBindings.Scroll item){Size=item.Size;Layout=item.Layout;Background=item.Background;Scroll=item;}
        internal Parts(CommonBindings.InputField item)
        {
            Size=item.Size;Background=item.Background;Focus=item.Focus;Field=item.Field;
            Viewport=item.Viewport;Value=item.Value;Hint=item.Hint;Frame=item.Frame;
        }
        internal Parts(CommonBindings.SearchBox item)
        {
            Size=item.Size;Background=item.Background;Focus=item.Focus;Field=item.Field;
            Viewport=item.Viewport;Value=item.Value;Hint=item.Hint;Frame=item.Frame;Icon=item.Icon;Clear=item.Clear;
        }
        internal Parts(CommonBindings.Switch item)
        {
            Size=item.Size;Caption=item.Label;Background=item.Background;Icon=item.Icon;
            Focus=item.Focus;Selection=item.Selection;Busy=item.Busy;Switch=item;
        }
        internal Parts(CommonBindings.Tab item)
        {
            Size=item.Size;Caption=item.Label;Background=item.Background;Icon=item.Icon;
            Focus=item.Focus;Selection=item.Selection;Busy=item.Busy;Frame=item.Frame;
        }
        internal Parts(CommonBindings.Segment item)
        {
            Size=item.Size;Caption=item.Label;Background=item.Background;Icon=item.Icon;
            Focus=item.Focus;Selection=item.Selection;Busy=item.Busy;Frame=item.Frame;
        }
        internal Parts(CommonBindings.Heading item)
        {Size=item.Size;Caption=item.Label;Background=item.Background;Icon=item.Emblem;}
        internal Parts(CommonBindings.Section item)
        {Size=item.Size;Caption=item.Label;Background=item.Background;Icon=item.Emblem;}
        internal Parts(CommonBindings.TextButton item)
        {
            Size=item.Size;Caption=item.Label;Background=item.Background;Icon=item.Icon;
            Focus=item.Focus;Selection=item.Selection;Busy=item.Busy;
        }
        internal Parts(CommonBindings.ToggleButton item)
        {
            Size=item.Size;Caption=item.Label;Background=item.Background;Icon=item.Icon;
            Focus=item.Focus;Selection=item.Selection;Busy=item.Busy;Toggle=item;
        }
    }

    public void Dispose()
    {
        unavailable=true;
        FrameWork.Cancel("view.common.warm");
        theme=null;
        pool.Dispose();
    }
}
