using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.GUI;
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
        internal DraftInput? Draft;
        internal Action? EndDraft;
        internal Action<bool>? Toggle;
        internal Action<string>? SearchState;
        internal ViewMedia? Media;
        internal Media.FieldPreview? Landscape;
        internal DiagramCanvasView? Diagram;
        internal PixelCanvasView? Pixels;
        internal GUI.GuiResourceSet<string,Sprite>? SelectionArt;
        internal Media.ResourceLease<Sprite>? Illustration;
        internal CardLayers? Layers;
        internal string? ArtJob;
        internal long ArtRevision;
        internal Widget(ViewComponent data,ViewHost.Instance binding,GameObject root)
        {Data=data;Binding=binding;Object=root;Content=root.transform;}
    }
    private sealed class EditPress : MonoBehaviour
    {
        private IDisposable? pending;
        internal void StartPress(IDisposable gesture)
        {
            pending?.Dispose();pending=gesture;enabled=true;
        }
        private void LateUpdate()
        {
            if(UnityEngine.InputSystem.Mouse.current?.leftButton.isPressed!=true||!Application.isFocused)enabled=false;
        }
        private void OnDisable(){pending?.Dispose();pending=null;}
    }
    private sealed class BoundButton : Button
    {
        internal Func<long>? Generation;
        private long? down;
        protected override void OnDisable(){down=null;base.OnDisable();}
        public override void OnPointerDown(PointerEventData e){down=Generation?.Invoke()??0;base.OnPointerDown(e);}
        public override void OnPointerClick(PointerEventData e)
        {
            bool accepted=down==(Generation?.Invoke()??0);
            down=null;
            if(accepted)base.OnPointerClick(e);
        }
    }
    private bool Live(Widget w)=>!w.Retired&&w.Object!=null&&w.Object.activeInHierarchy&&views.IsCurrent(w.Binding)&&
        modal==null&&(!overlayOwnsInput||overlayFocus!=null&&w.Object.transform.IsChildOf(overlayFocus.transform));

    private static bool Compatible(Widget existing,ViewComponent next)
    {
        var old=existing.Data;
        static bool HasSheet(ViewComponent body)=>body.Children.Count>0&&body.Children[0].Resource=="detail.sheet";
        if(old.DetailLayout.HasValue&&next.DetailLayout.HasValue&&
           (old.Children[1].Kind!=next.Children[1].Kind||HasSheet(old.Children[1])!=HasSheet(next.Children[1])))return false;
        if(existing.Object==null||old.Kind!=next.Kind||old.DetailLayout!=next.DetailLayout||old.GridColumns!=next.GridColumns||old.GridMinimum!=next.GridMinimum||(old.Hover==null)!=(next.Hover==null))return false;
        if(IsTile(old)||IsTile(next))return IsTile(old)&&IsTile(next)&&new TileKey(old).Equals(new TileKey(next));
        if(old.Placement!=null?!old.Placement.Matches(next.Placement)&&!old.Placement.CanUpdateValue(next.Placement):next.Placement!=null)return false;
        return next.Kind switch
        {
            ComponentKind.Row or ComponentKind.Column or ComponentKind.Text or ComponentKind.Search=>old.Resource==next.Resource,
            ComponentKind.Button=>old.ReorderGroup==next.ReorderGroup&&old.ControlSlot==next.ControlSlot&&old.Artwork?.Kind==next.Artwork?.Kind&&old.Artwork?.Definition==next.Artwork?.Definition&&old.Artwork?.UseTableIcon==next.Artwork?.UseTableIcon&&
                Equals(old.Artwork?.CreatorResource,next.Artwork?.CreatorResource)&&old.StyledAction==next.StyledAction&&old.ActionRole==next.ActionRole&&old.ControlSize==next.ControlSize&&old.Resource==next.Resource&&old.PickupDeadline==next.PickupDeadline&&(!old.PickupDeadline.HasValue||old.Text==next.Text),
            ComponentKind.Prefab=>old.Template?.Registration==next.Template?.Registration&&old.Values.SequenceEqual(next.Values)&&old.Text==next.Text,
            ComponentKind.Image when next.Pose is {Slot:PresentationSlot.BattlefieldBackdrop} field=>existing.Landscape?.CanKeep(field)==true,
            ComponentKind.Image=>old.Pose==next.Pose&&old.Resource==next.Resource&&old.Text==next.Text,
            ComponentKind.NativePortrait=>old.Text==next.Text && old.Appearance is {} a && next.Appearance is {} b &&
                a.Subject==b.Subject && a.Use==b.Use && a.Form==b.Form && a.Animation==b.Animation && a.Framing==b.Framing,
            ComponentKind.Audio=>old.Resource==next.Resource&&old.Text==next.Text&&old.PreviewSession==next.PreviewSession&&
                (old.PreviewEnded==null)==(next.PreviewEnded==null),
            // Retire an edited field before it can submit yesterday's value against a newer snapshot.
            ComponentKind.Input or ComponentKind.ConfirmedInput=>old.Resource==next.Resource&&old.Enabled==next.Enabled &&
                (!(existing.Draft?.Changed(next.Text)??(old.Text!=next.Text))||!existing.Object.GetComponent<TMP_InputField>().isFocused),
            ComponentKind.SplitColumns=>old.Resource==next.Resource&&old.Fraction==next.Fraction,
            ComponentKind.CardPreview=>Equals(old.Card,next.Card),
            ComponentKind.Bitmap=>ReferenceEquals(old.Bitmap,next.Bitmap),
            ComponentKind.PixelCanvas=>existing.Pixels!=null&&existing.Pixels.CanRebind(next.Pixels!,next.Enabled),
            ComponentKind.Diagram=>existing.Diagram!=null,
            _=>true
        };
    }

    private bool TryPatch(Mounted tree,ViewHost.Instance next)
    {
        if(tree.Conversation!=null&&next.Root.Conversation!=null&&tree.Instance.Owner==next.Owner&&tree.Definition==next.View.Definition)
        {
            tree.Instance=next;
            BindConversation(tree);
            return true;
        }
        if(tree.Instance.Root.Panel!=null||next.Root.Panel!=null)
        {
            if(tree.Panel==null||next.Root.Panel==null||tree.Instance.Owner!=next.Owner||
                tree.Definition!=next.View.Definition||!tree.Panel.Matches(next.Root.Panel))return false;
            tree.Instance=next;
            tree.Panel.Bind();
            navigationRoot=null;
            return true;
        }
        if(tree.Scene!=null&&next.Root.Scene is {} sheet&&tree.Instance.Owner==next.Owner&&tree.Definition==next.View.Definition)
        {
            tree.Instance=next;
            tree.Scene.Bind(sheet);
            return true;
        }
        if(TryPatchMarket(tree,next))return true;
        if(tree.Root==null||tree.Instance.Owner!=next.Owner||tree.Definition!=next.View.Definition||
            !tree.Widgets.TryGetValue(next.Root.Key,out var root)||root.Object==null||
            root.Object.transform.parent!=tree.Root.transform||!Compatible(root,next.Root))return false;
        long start=System.Diagnostics.Stopwatch.GetTimestamp();
        int changed=0,created=0,retired=0,reused=0,rented=0,parked=0;
        bool navigationChanged=false;
        var oldField=tree.Instance.OpenField;
        var previous=tree.Widgets;
        tree.Images?.History.Prepare(next.Components.Values
            .Where(n=>n.Placement?.Style=="Card"&&n.Artwork!=null).Select(n=>n.Artwork!.Definition));
        tree.Widgets=new Dictionary<string,Widget>(StringComparer.Ordinal);
        tree.Instance=next;
        var skin=next.View.Definition.Theme;
        void Visit(ViewComponent node,Transform parent,int index)
        {
            if(!previous.TryGetValue(node.Key,out var w)||!Compatible(w,node)||w.Object.transform.parent!=parent)
            {
                if(TryRestoreTile(tree,node,parent,index))
                {
                    rented++;
                    navigationChanged=true;
                    return;
                }
                var instance=Draw(node,parent,skin,next,_=>false);
                instance.transform.SetSiblingIndex(index);
                navigationChanged=true;
                return;
            }
            previous.Remove(node.Key);tree.Widgets.Add(node.Key,w);reused++;
            var old=w.Data;w.Binding=next;w.Data=node;
            if(w.Media!=null)w.Media.TryBegin();
            w.Landscape?.RefreshStrength();
            if(node.Kind==ComponentKind.Diagram)
            {
                w.Diagram!.Rebind(node.Diagram!,node.Enabled);
                changed++;
            }
            if(node.Kind==ComponentKind.PixelCanvas)
            {
                w.Pixels!.Rebind(node.Pixels!);
                changed++;
            }
            var go=w.Object;
            if(node.Resource=="tool.card")go.GetComponent<ToolCardSurface>()?.SetOpen(node.Children.Count>1);
            if(node.DetailLayout.HasValue&&go.TryGetComponent<DetailLayout>(out var detail))
                DetailSurface.ReturnHint(detail,node.DetailBackText??new Api.GUI.GuiText("返回","返回","Back","戻る").Resolve(views.Language));
            if(node.Hover!=null&&!ReferenceEquals(old.Hover,node.Hover))
                go.GetComponent<HoverTableAnchor>().Bind(node.Hover);
            if(go.transform.GetSiblingIndex()!=index){go.transform.SetSiblingIndex(index);navigationChanged=true;}
            if(IsTile(node))
            {
                if(UpdateTile(tree,w,old,node,ref navigationChanged))changed++;
                return;
            }
            if(node.Placement is {} value&&old.Placement!.CanUpdateValue(value))
            {
                if(node.Kind==ComponentKind.Text)
                {
                    if(!old.Placement.Matches(value))
                    {
                        InventoryLayout.PatchMetric((RectTransform)go.transform,value);
                        changed++;
                    }
                    return;
                }
                go.GetComponent<InventoryPosition>().Data=value;
            }
            if(old.Enabled!=node.Enabled||old.Waiting!=node.Waiting||old.Selected!=node.Selected)
            {
                if(go.TryGetComponent<Selectable>(out var control))control.interactable=node.Enabled&&!node.Waiting;
                if(go.TryGetComponent<ControlFeedback>(out var feedback))feedback.Refresh(node.Selected,node.Waiting);
                if(node.Kind==ComponentKind.Button&&StudioLayout.IsCommand(go.transform.parent))
                    StudioLayout.Availability(go,node.Enabled&&!node.Waiting);
                if(old.Selected!=node.Selected)w.Toggle?.Invoke(node.Selected);
                if(old.Waiting!=node.Waiting&&!go.TryGetComponent<CommonSkin>(out _)&&node.ActionRole is Api.GUI.GuiActionRole.Standard or
                    Api.GUI.GuiActionRole.Primary or Api.GUI.GuiActionRole.Danger or Api.GUI.GuiActionRole.Choice)
                {
                    var caption=go.GetComponentInChildren<TMP_Text>(true);
                    if(caption!=null)caption.margin=new Vector4(caption.margin.x,3,node.Waiting?40:caption.margin.x,3);
                }
                changed++;navigationChanged=true;
            }
            if(node.Resource.StartsWith("detail.selection/",StringComparison.Ordinal)&&go.TryGetComponent<SelectionCard>(out var cover))
                cover.Refresh(node.Text,node.Selected,node.Enabled);
            if(node.Kind==ComponentKind.Search)
            {
                var searchField=go.GetComponent<TMP_InputField>();
                if(old.AccessibleName!=node.AccessibleName&&searchField.placeholder is TMP_Text placeholder)
                    placeholder.text=node.AccessibleName;
                if(!node.Enabled)go.GetComponent<PendingSearch>()?.Cancel();
                if(old.Enabled!=node.Enabled||old.Text!=node.Text)
                    w.SearchState?.Invoke(searchField.isFocused?searchField.text:node.Text);
            }
            if(old.Text!=node.Text||w.Draft?.Changed(node.Text)==true)
            {
                if(node.Kind is ComponentKind.Input or ComponentKind.Search or ComponentKind.ConfirmedInput)
                {
                    var field=go.GetComponent<TMP_InputField>();
                    if(!field.isFocused)
                    {
                        field.SetTextWithoutNotify(node.Text);
                        w.Draft?.Accept(node.Text);
                        w.EndDraft?.Invoke();
                    }
                }
                else if(node.Kind is ComponentKind.Button or ComponentKind.Text or ComponentKind.Progress)
                {
                    go.GetComponentInChildren<TMP_Text>(true).text=node.Text;
                    go.GetComponent<CommonSkin>()?.UpdateTitle();
                }
                if(node.Kind is ComponentKind.Button or ComponentKind.Text)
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
            int first=node.Children.Count==0?0:StudioLayout.FirstContentIndex(w.Content);
            for(int i=0;i<node.Children.Count;i++)
            {
                var child=node.Children[i];Visit(child,w.Content,i+first);
                if(node.Kind==ComponentKind.SplitColumns&&node.Resource!="gui.detail-split")PlaceSplitColumn(tree.Widgets[child.Key].Object,i);
                else if(node.Kind==ComponentKind.SettingsColumns)PlaceSettingsColumn(tree.Widgets[child.Key].Object,i);
                else ApplyCell(node,tree.Widgets[child.Key].Object,child,i);
            }
        }
        // Settings actions include a revision in their key. Preserve focus on the same field,
        // but never transfer its pointer press or the right to submit the old revision.
        var selected=SelectedObject;
        bool CanRestore()=>modal==null&&(!overlayOwnsInput||overlayFocus==tree.Root);
        var focused=CanRestore()&&
            selected!=null&&selected.transform.IsChildOf(tree.Root.transform)&&
            previous.TryGetValue(selected.name,out var active)&&active.Object==selected&&active.Data.Kind==ComponentKind.Button
            ?active:null;
        GameObject? restore=null;
        try
        {
            Visit(next.Root,tree.Root.transform,0);
            if(next.Root.Resource==GuiControls.WorkspaceLayout&&next.Root.DetailLayout==null&&common.Theme is {} studioArt)
                StudioLayout.Skin((RectTransform)tree.Widgets[next.Root.Key].Object.transform,studioArt.Sprite);
            if(focused?.Data.Placement is {} priorCell&&tree.Widgets.TryGetValue(priorCell.Key,out var same)&&
                same!=focused&&same.Data.Placement is {} rebound&&priorCell.ArtKind==rebound.ArtKind&&
                priorCell.Art==rebound.Art&&priorCell.Identity==rebound.Identity&&
                same.Object.TryGetComponent<Selectable>(out var nextControl)&&nextControl.IsInteractable())
                restore=same.Object;
            if(oldField!=null&&next.OpenField==null&&CanRestore()&&selected!=null&&
                oldField.Children[1].Children.Any(option=>previous.TryGetValue(option.Key,out var w)&&w.Object==selected))
            {
                string key=oldField.Children[0].Key;
                foreach(var field in next.Components.Values)
                {
                    if(field.Resource!="detail.select"||field.Children.Count==0)continue;
                    string trigger=field.Children[0].Key;
                    if((trigger==key||SettingsLayout.SameFieldAction(key,trigger))&&tree.Widgets.TryGetValue(trigger,out var result)&&
                        result.Object.TryGetComponent<Selectable>(out var control)&&control.IsInteractable())
                    {restore=result.Object;break;}
                }
            }
            foreach(var lost in previous.Values)
            {
                if(lost.Object==null||lost.Data.Kind!=ComponentKind.Button||lost.Object.transform.parent is not {} row||
                    row.GetComponentInParent<AdaptiveSettingsRow>()==null||
                    (lost!=focused&&lost.Data.ActionRole!=Api.GUI.GuiActionRole.Switch))continue;
                foreach(Transform cell in row)
                {
                    if(cell.gameObject==lost.Object||!SettingsLayout.SameFieldAction(lost.Data.Key,cell.name)||
                        !tree.Widgets.TryGetValue(cell.name,out var current)||current.Object!=cell.gameObject||
                        current.Data.ActionRole!=lost.Data.ActionRole||!cell.TryGetComponent<Selectable>(out var choice))continue;
                    if(lost.Data.ActionRole==Api.GUI.GuiActionRole.Switch&&
                        lost.Object.TryGetComponent<ControlFeedback>(out var prior)&&cell.TryGetComponent<ControlFeedback>(out var replacement))
                        replacement.ContinueFrom(prior);
                    if(lost==focused&&choice.IsInteractable())restore=cell.gameObject;
                    break;
                }
            }
            if(CanRestore()&&previous.Values.Any(w=>w.Data?.Placement?.Style=="Large"))
                restore=tree.Widgets.Values.FirstOrDefault(w=>w.Data.Placement is {Style:"Card",Selected:true})?.Object??restore;
            created=tree.Widgets.Count-reused-rented;
            foreach(var lost in previous.Values)
            {
                if(lost.Data.Kind==ComponentKind.ConfirmedInput&&lost.Object!=null&&lost.Object.GetComponent<TMP_InputField>() is {} edit&&
                    edit.text!=lost.Data.Text&&lost.Draft?.Changed(edit.text)!=false&&lost.Data.Key.LastIndexOf('@') is int at&&at>0&&
                    next.Components.Keys.Any(key=>key.StartsWith(lost.Data.Key.Substring(0,at+1),StringComparison.Ordinal)))
                    ShowNotice(new Api.GUI.GuiText("设置或作用域已更新，请重新确认。","設定或範圍已更新，請重新確認。",
                        "Settings changed. Please confirm again.","設定が変わりました。もう一度確認してください。").Resolve(next.Context.Language));
            }
        }
        finally
        {
            // Only already visited widgets moved to the new dictionary. An interrupted patch
            // must release the untouched part before the host closes the new tree.
            foreach(var lost in previous.Values)
            {
                if(!IsTile(lost.Data)||lost.Object==null)RetireWidget(lost);
                else {if(ParkTile(tree,lost))parked++;else retired++;}
            }
        }
        foreach(var lost in previous.Values)
        {
            if(lost.Data==null||lost.Object==null)continue;
            lost.Object.SetActive(false);Destroy(lost.Object);retired++;
        }
        if(restore!=null&&restore.activeInHierarchy&&CanRestore())
            EventSystem.current?.SetSelectedGameObject(restore);
        if(navigationChanged||retired>0||parked>0)navigationRoot=null;
        PlanAdjacent(tree);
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
        diag?.Measure("gui.reused",reused+rented,0);
        if(rented>0)diag?.Measure("gui.rented",rented,0);
        if(parked>0)diag?.Measure("gui.parked",parked,0);
        if(created!=0)diag?.Measure("gui.created",created,0);
        if(retired!=0)diag?.Measure("gui.disposed",retired,0);
        Diag.For(log,"gui.tree.updated")?.Write(("provider",next.Owner.Provider),("view",next.View.Id.LocalId),
            ("binding",next.Context.Generation),("changed",changed),("reused",reused),("created",created),("removed",retired));
        return true;
    }
    private bool HasWindow=>modal!=null||overlayOwnsInput||library.IsOpen||journey.CapturesInput||NativeBack().HasValue||NativeFieldFocused();
    private int backFrame=-1;
    private bool BackPressed=>modalArmed&&backFrame!=Time.frameCount&&
        (UnityEngine.InputSystem.Keyboard.current?.escapeKey.wasPressedThisFrame==true||
         UnityEngine.InputSystem.Gamepad.current?.buttonEast.wasPressedThisFrame==true);
    private void HandleBack()
    {
        if(modal==null&&choiceMenu!=null&&choiceMenu.isActiveAndEnabled&&BackPressed)
        {
            backFrame=Time.frameCount;choiceMenu.Dismiss();return;
        }
        if(!HasWindow&&views.Gui.Expanded==null&&!Media.CareerWardrobe.IsOpen||backFrame==Time.frameCount||!modalArmed||SelectedObject?.GetComponentInParent<TMP_InputField>()?.isFocused==true)return;
        if(modal==null&&ActiveMarket is {} market&&market.Ready)
        {
            var pad=UnityEngine.InputSystem.Gamepad.current;
            if(pad?.wasUpdatedThisFrame==true)market.SetController(true);
            else if(UnityEngine.InputSystem.Mouse.current?.wasUpdatedThisFrame==true)market.SetController(false);
            if(SelectedObject?.GetComponent<MarketButton>() is {Ready:true,Alternate:{} alternate}&&
               (UnityEngine.InputSystem.Keyboard.current?.spaceKey.wasPressedThisFrame==true||pad?.buttonWest.wasPressedThisFrame==true))
            {backFrame=Time.frameCount;alternate();return;}
        }
        if(modal==null&&SelectedObject?.GetComponent<InventoryInspect>() is {} inspect&&
           (UnityEngine.InputSystem.Keyboard.current?.spaceKey.wasPressedThisFrame==true||
            UnityEngine.InputSystem.Gamepad.current?.buttonWest.wasPressedThisFrame==true))
        {backFrame=Time.frameCount;inspect.Inspect();return;}
        if(UnityEngine.InputSystem.Keyboard.current?.escapeKey.wasPressedThisFrame!=true &&
           UnityEngine.InputSystem.Gamepad.current?.buttonEast.wasPressedThisFrame!=true)return;
        backFrame=Time.frameCount;
        if(modal!=null)
        {
            if(choices.Active is {} choice&&choice.Definition.CanCancel&&modalScope.Equals(choice.State.Request))
                choices.Input(choice,null);
            return;
        }
        if(!overlayOwnsInput&&journey.CapturesInput){journey.Back();return;}
        if(!overlayOwnsInput&&Media.CareerWardrobe.TryCancel())return;
        if(!overlayOwnsInput&&library.IsOpen){library.Back();return;}
        if(!overlayOwnsInput&&NativeBack() is {} nativeBack)
        {
            var view=nativeBack.Window.Instance;
            if(view.Components[nativeBack.Key].Kind==ComponentKind.Search)
            {
                if(nativeBack.Window.Widgets.TryGetValue(nativeBack.Key,out var field))
                {
                    field.Object.GetComponent<PendingSearch>()?.Cancel();
                    field.Object.GetComponent<TMP_InputField>().SetTextWithoutNotify("");
                    field.SearchState?.Invoke("");
                }
                Result(views.Input(view,nativeBack.Key,""));
            }
            else Result(views.Input(view,nativeBack.Key));
            return;
        }
        if(ActiveMarket is {} store)
        {
            if(store.CanBrowse&&FloatingActive){FloatingBack();return;}
            if(store.Back())return;
        }
        if(!overlayOwnsInput&&FloatingActive&&!PinnedSummary){FloatingBack();return;}
        var top=mounted.Values.FirstOrDefault(m=>m.Root==overlayFocus);
        if(top==null||!views.IsCurrent(top.Instance))return;
        foreach(var widget in top.Widgets.Values)
            if(widget.Diagram!=null&&widget.Diagram.CancelActiveGesture()||
                widget.Pixels!=null&&widget.Pixels.CancelActiveGesture())return;
        if(top.Definition.Mount.Surface==ViewSurface.FloatingDetail&&top.Instance.Root.DetailBackKey==null)
        {FloatingBack();return;}
        var target=ViewHost.BackControl(top.Instance.Root,top.Definition.BackKey,top.Instance.Components);
        if(target==null||!target.Enabled||target.Waiting)return;
        if(target.Kind==ComponentKind.Search)
        {
            if(top.Widgets.TryGetValue(target.Key,out var search))search.Object.GetComponent<PendingSearch>()?.Cancel();
            Result(views.Input(top.Instance,target.Key,""));
        }
        else Result(views.Input(top.Instance,target.Key));
    }
}

// A draft may accept multiple edits without regenerating the button under a pressed pointer.
internal sealed class DraftInput
{
    private string accepted;
    internal DraftInput(string initial)=>accepted=initial;
    internal bool Changed(string value)=>value!=accepted;
    internal void Accept(string value)=>accepted=value;
}
