using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    // Widget keys are unique inside a view. A refreshed model gets a new input capability even when visuals survive.
    private sealed class Widget
    {
        internal ViewComponent Data;
        internal ViewHost.Instance Binding;
        internal readonly GameObject Object;
        internal Transform Content;
        internal bool Retired;
        internal Widget(ViewComponent data,ViewHost.Instance binding,GameObject root)
        {Data=data;Binding=binding;Object=root;Content=root.transform;}
    }
    private sealed class BoundButton : Button
    {
        internal Func<long>? Generation;
        private long down;
        public override void OnPointerDown(PointerEventData e){down=Generation?.Invoke()??0;base.OnPointerDown(e);}
        public override void OnPointerClick(PointerEventData e)
        {
            if(down==(Generation?.Invoke()??0))base.OnPointerClick(e);
        }
    }
    private bool Live(Widget w)=>!w.Retired&&w.Object!=null&&w.Object.activeInHierarchy&&views.IsCurrent(w.Binding)&&
        modal==null&&(!overlayOwnsInput||overlayFocus!=null&&w.Object.transform.IsChildOf(overlayFocus.transform));

    private static bool Compatible(Widget existing,ViewComponent next)
    {
        var old=existing.Data;
        if(existing.Object==null||old.Kind!=next.Kind||(old.Hover==null)!=(next.Hover==null))return false;
        return next.Kind switch
        {
            ComponentKind.Button=>old.Resource==next.Resource&&old.PickupDeadline==next.PickupDeadline&&(!old.PickupDeadline.HasValue||old.Text==next.Text),
            ComponentKind.Prefab=>old.Template?.Registration==next.Template?.Registration&&old.Values.SequenceEqual(next.Values)&&old.Text==next.Text,
            ComponentKind.Image or ComponentKind.Audio or ComponentKind.NativePortrait=>old.Resource==next.Resource&&old.Text==next.Text,
            // Retire an edited field before it can submit yesterday's value against a newer snapshot.
            ComponentKind.Input or ComponentKind.ConfirmedInput=>old.Enabled==next.Enabled && (old.Text==next.Text ||
                !existing.Object.GetComponent<TMP_InputField>().isFocused),
            ComponentKind.Bitmap=>ReferenceEquals(old.Bitmap,next.Bitmap),
            ComponentKind.PixelCanvas or ComponentKind.Diagram=>false,
            _=>true
        };
    }

    private bool TryPatch(Mounted tree,ViewHost.Instance next)
    {
        if(TryPatchMarket(tree,next))return true;
        if(tree.Root==null||tree.Instance.Owner!=next.Owner||tree.Definition!=next.View.Definition||
            !tree.Widgets.TryGetValue(next.Root.Key,out var root)||root.Object==null||
            root.Object.transform.parent!=tree.Root.transform||!Compatible(root,next.Root))return false;
        long start=System.Diagnostics.Stopwatch.GetTimestamp();
        int changed=0,created=0,retired=0,reused=0;
        bool navigationChanged=false;
        var previous=tree.Widgets;
        tree.Widgets=new Dictionary<string,Widget>(StringComparer.Ordinal);
        tree.Instance=next;
        var skin=next.View.Definition.Theme;
        void Visit(ViewComponent node,Transform parent,int index)
        {
            if(!previous.TryGetValue(node.Key,out var w)||!Compatible(w,node)||w.Object.transform.parent!=parent)
            {
                var instance=Draw(node,parent,skin,next,_=>{});
                instance.transform.SetSiblingIndex(index);
                navigationChanged=true;
                return;
            }
            previous.Remove(node.Key);tree.Widgets.Add(node.Key,w);reused++;
            var old=w.Data;w.Binding=next;w.Data=node;
            var go=w.Object;
            if(node.Hover!=null&&!ReferenceEquals(old.Hover,node.Hover))
                go.GetComponent<HoverTableAnchor>().Bind(node.Hover);
            if(go.transform.GetSiblingIndex()!=index){go.transform.SetSiblingIndex(index);navigationChanged=true;}
            if(old.Enabled!=node.Enabled)
            {
                if(go.TryGetComponent<Selectable>(out var control))control.interactable=node.Enabled;
                changed++;navigationChanged=true;
            }
            if(old.Text!=node.Text)
            {
                if(node.Kind is ComponentKind.Input or ComponentKind.Search or ComponentKind.ConfirmedInput)
                {
                    var field=go.GetComponent<TMP_InputField>();
                    if(!field.isFocused)field.SetTextWithoutNotify(node.Text);
                }
                else if(node.Kind is ComponentKind.Button or ComponentKind.Text or ComponentKind.Progress)
                    go.GetComponentInChildren<TMP_Text>(true).text=node.Text;
                if(node.Kind==ComponentKind.Button&&next.View.Definition.Mount.Surface==ViewSurface.FloatingDetail)
                    LayoutRebuilder.MarkLayoutForRebuild((RectTransform)go.transform);
                changed++;
            }
            if(old.Fraction!=node.Fraction)
            {
                if(IsCategory(node))StyleCategory(go,node);
                if(node.Kind==ComponentKind.Progress)
                    ((RectTransform)go.transform.Find("Value")).anchorMax=new Vector2(Mathf.Clamp01((float)node.Fraction),1);
                if(node.Kind==ComponentKind.Slider)go.GetComponent<ViewSlider>().SetValueWithoutNotify(Mathf.Clamp01((float)node.Fraction));
                changed++;
            }
            if(node.Kind==ComponentKind.Scroll&&old.Resource!=node.Resource)
                go.GetComponent<SettingsListPosition>()?.Locate(node.Resource);
            for(int i=0;i<node.Children.Count;i++)
            {
                var child=node.Children[i];Visit(child,w.Content,i);
                if(node.Kind==ComponentKind.SplitColumns)PlaceSplitColumn(tree.Widgets[child.Key].Object,i);
                else if(node.Kind==ComponentKind.SettingsColumns)PlaceSettingsColumn(tree.Widgets[child.Key].Object,i);
                else if(node.Resource=="settings.row")SizeSettingsCell(tree.Widgets[child.Key].Object,i);
            }
        }
        Visit(next.Root,tree.Root.transform,0);
        created=tree.Widgets.Count-reused;
        foreach(var lost in previous.Values)
        {
            lost.Retired=true;
            if(lost.Data.Kind==ComponentKind.ConfirmedInput&&lost.Object!=null&&lost.Object.GetComponent<TMP_InputField>() is {} edit&&
                edit.text!=lost.Data.Text&&lost.Data.Key.LastIndexOf('@') is int at&&at>0&&
                next.Components.Keys.Any(key=>key.StartsWith(lost.Data.Key.Substring(0,at+1),StringComparison.Ordinal)))
                ShowNotice("设置或作用域已更新，请重新确认。");
        }
        foreach(var lost in previous.Values)
        {
            if(lost.Object==null)continue;
            lost.Object.SetActive(false);Destroy(lost.Object);retired++;
        }
        if(navigationChanged||retired>0)navigationRoot=null;
        if(retired>0||created>0)
        {
            var refs=new HashSet<string>(tree.Widgets.Values.Where(w=>w.Data.PickupDeadline.HasValue||w.Data.Kind is ComponentKind.Image or ComponentKind.Audio)
                .Select(w=>w.Data.Resource),StringComparer.Ordinal);
            foreach(var w in tree.Widgets.Values)
                if(IsCategory(w.Data)&&w.Data.Resource.StartsWith(CategoryIconPrefix,StringComparison.Ordinal))
                    refs.Add(w.Data.Resource.Substring(CategoryIconPrefix.Length));
            foreach(var key in tree.ResourceFiles.Keys.Where(k=>!refs.Contains(k)).ToArray())tree.ResourceFiles.Remove(key);
        }
        var diag=Diag.Owner(log);
        diag?.Measure("gui.patch",1,(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000d/System.Diagnostics.Stopwatch.Frequency);
        diag?.Measure("gui.reused",reused,0);
        if(created!=0)diag?.Measure("gui.created",created,0);
        if(retired!=0)diag?.Measure("gui.disposed",retired,0);
        Diag.For(log,"gui.tree.updated")?.Write(("provider",next.Owner.Provider),("view",next.View.Id.LocalId),
            ("binding",next.Context.Generation),("changed",changed),("reused",reused),("created",created),("removed",retired));
        return true;
    }
    private bool HasWindow=>modal!=null||overlayOwnsInput||library.IsOpen||NativeBack().HasValue||NativeFieldFocused();
    private int backFrame=-1;
    private void HandleBack()
    {
        if(!HasWindow&&views.Gui.Expanded==null||backFrame==Time.frameCount||!modalArmed||SelectedObject?.GetComponentInParent<TMP_InputField>()?.isFocused==true)return;
        if(UnityEngine.InputSystem.Keyboard.current?.escapeKey.wasPressedThisFrame!=true &&
           UnityEngine.InputSystem.Gamepad.current?.buttonEast.wasPressedThisFrame!=true)return;
        backFrame=Time.frameCount;
        if(modal!=null)
        {
            if(choices.Active is {} choice&&choice.Definition.CanCancel&&modalScope.Equals(choice.State.Request))
                choices.Input(choice,null);
            return;
        }
        if(!overlayOwnsInput&&library.IsOpen){library.Back();return;}
        if(!overlayOwnsInput&&NativeBack() is {} nativeBack)
        {Result(views.Input(nativeBack.Window.Instance,nativeBack.Key));return;}
        if(!overlayOwnsInput&&views.Gui.Expanded!=null){FloatingBack();return;}
        var top=mounted.Values.FirstOrDefault(m=>m.Root==overlayFocus);
        if(top==null||!views.IsCurrent(top.Instance))return;
        var keys=top.Definition.BackKey is string key?new[]{key}:new[]{"Back","Close","close","CloseLibrary","Cancel"};
        foreach(var name in keys)
            if(top.Instance.Components.TryGetValue(name,out var target)&&target.Enabled&&target.Kind==ComponentKind.Button)
            {Result(views.Input(top.Instance,name));return;}
    }
}
