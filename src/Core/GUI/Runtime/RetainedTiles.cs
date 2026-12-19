using System;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using Aura.Core.GUI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    // Keep listeners out of DrawContent's shared compiler-generated closure. Only this widget
    // carries the current graph, and parking it drops that graph.
    private void BindButton(BoundButton button,Widget widget,ControlFeedback? feedback)
    {
        if(widget.Data.ReorderGroup!=null)
        {
            var owner=button.transform.parent.GetComponent<CollectionSurface>();
            var target=owner?owner.gameObject:button.gameObject;
            var handle=target.GetComponent<ReorderHandle>()??target.AddComponent<ReorderHandle>();
            handle.Entry=widget;
            handle.Drop=origin=>
            {
                if(Live(widget)&&Live(origin)&&ReferenceEquals(widget.Binding,origin.Binding))
                    Result(views.Input(widget.Binding,widget.Data.Key,origin.Data.Key));
            };
        }
        button.Generation=()=>widget.Retired?long.MinValue:widget.Binding.Context.Generation;
        button.onClick.AddListener(()=>
        {
            if(!Live(widget)||feedback?.TryActivate()==false)return;
            var result=views.Input(widget.Binding,widget.Data.Key);
            feedback?.Complete(result.IsSuccess);
            Result(result);
        });
    }

    private sealed class ReorderHandle:MonoBehaviour,IBeginDragHandler,IDragHandler,IEndDragHandler,IDropHandler
    {
        internal Widget Entry=null!;
        internal Action<Widget>? Drop;
        private long? dragging;
        private Vector3 original;
        private bool Active=>!Entry.Retired&&Entry.Data.Enabled&&!Entry.Data.Waiting;
        public void OnBeginDrag(PointerEventData e)
        {
            if(!Active||e.button!=PointerEventData.InputButton.Left)return;
            e.eligibleForClick=false;dragging=Entry.Binding.Context.Generation;
            original=transform.localScale;transform.localScale=original*.93f;
        }
        public void OnDrag(PointerEventData e){}
        public void OnDrop(PointerEventData e)
        {
            var origin=e.pointerDrag?e.pointerDrag.GetComponent<ReorderHandle>():null;
            if(origin&&origin!=this&&Active&&origin.Active&&origin.dragging==Entry.Binding.Context.Generation)
                Drop?.Invoke(origin.Entry);
        }
        public void OnEndDrag(PointerEventData e)=>ResetDrag();
        private void OnDisable()=>ResetDrag();
        private void ResetDrag(){if(dragging.HasValue)transform.localScale=original;dragging=null;}
    }

    private void BindInventory(Widget widget,InventoryCell cell)
    {
        InventoryLayout.Bind((RectTransform)widget.Object.transform,cell,common.Theme,(key,value)=>{
            if(Live(widget))Result(views.Input(widget.Binding,key,value));
        },()=>widget.Retired?long.MinValue:widget.Binding.Context.Generation);
    }

    // Only cells with a complete bind/reset contract are poolable. Never share drafts, media or native listeners.
    private static bool IsTile(ViewComponent node)=>node.Placement is {IsTile:true}&&node.Hover==null&&
        node.PickupDeadline==null&&node.Kind is ComponentKind.Button or ComponentKind.Text&&
        node.Resource is "" or "detail.link"&&node.ControlSlot==ViewComponent.Slot.Default;

    private readonly struct TileKey : IEquatable<TileKey>
    {
        private readonly (string,string,int,int,string,string,bool) layout;
        private readonly (ComponentKind,string,bool,GuiActionRole,GuiControlSize) control;
        internal TileKey(ViewComponent node)
        {
            layout=node.Placement!.Shape;
            control=(node.Kind,node.Resource,node.StyledAction,node.ActionRole,node.ControlSize);
        }
        public bool Equals(TileKey other)=>layout.Equals(other.layout)&&control.Equals(other.control);
        public override bool Equals(object? other)=>other is TileKey key&&Equals(key);
        public override int GetHashCode()=>HashCode.Combine(layout,control);
    }

    private sealed class TileStore : IDisposable
    {
        internal readonly Transform Root;
        private static void Discard(Widget widget){if(widget.Object!=null)Destroy(widget.Object);}
        internal readonly DisplayPool<TileKey,Widget> Full=new(SelectionCache.PageSize,Discard);
        internal readonly DisplayPool<TileKey,Widget> Small=new(32,Discard);
        internal TileStore(GameObject window)
        {
            var obj=Node("SpareCells",window.transform);
            obj.SetActive(false);
            Root=obj.transform;
        }
        internal DisplayPool<TileKey,Widget> For(ViewComponent node)=>node.Placement!.Style=="Card"?Full:Small;
        public void Dispose(){Full.Dispose();Small.Dispose();}
    }

    private static void SuspendTile(Widget w)
    {
        var obj=w.Object;
        if(obj==SelectedObject)EventSystem.current?.SetSelectedGameObject(null);
        obj.SetActive(false);
        if(obj.TryGetComponent<ControlFeedback>(out var feedback))feedback.ResetBinding();
    }

    private bool ParkTile(Mounted tree,Widget w)
    {
        var store=tree.Tiles??=new TileStore(tree.Root);
        var pool=store.For(w.Data);
        var key=new TileKey(w.Data);
        w.Retired=true;
        SuspendTile(w);
        var rect=(RectTransform)w.Object.transform;
        InventoryLayout.ClearTile(rect);
        ReleaseIllustration(w,tree);
        rect.SetParent(store.Root,false);
        rect.localScale=Vector3.one;rect.localRotation=Quaternion.identity;
        rect.anchoredPosition=Vector2.zero;
        w.Object.name="Idle";
        // Event handlers on the object read the current widget. Do not pin an old model while idle.
        w.Binding=null!;w.Data=null!;
        return pool.Return(key,w);
    }

    private bool TryRestoreTile(Mounted tree,ViewComponent node,Transform parent,int index)
    {
        if(tree.Tiles==null||!IsTile(node))return false;
        var w=tree.Tiles.For(node).Rent(new TileKey(node));
        if(w==null||w.Object==null)return false;
        tree.Widgets.Add(node.Key,w);
        w.Binding=tree.Instance;w.Data=node;w.Retired=false;
        w.Object.name=node.Key;
        w.Object.transform.SetParent(parent,false);
        w.Object.transform.SetSiblingIndex(index);
        bool ignored=false;
        UpdateTile(tree,w,null,node,ref ignored);
        return true;
    }

    private bool UpdateTile(Mounted tree,Widget w,ViewComponent? old,ViewComponent node,ref bool navigationChanged)
    {
        var obj=w.Object;
        var rect=(RectTransform)obj.transform;
        var cell=node.Placement!;
        bool targetChanged=old?.Placement?.SameTarget(cell)!=true||old.Placement.Rank!=cell.Rank||
            old.Placement.Curse!=cell.Curse||old.Placement.Inspecting!=cell.Inspecting||
            old.Artwork?.Kind!=node.Artwork?.Kind||old.Artwork?.Definition!=node.Artwork?.Definition;
        bool content=targetChanged||!old!.Placement!.Matches(cell);
        bool input=targetChanged||old!.Enabled!=node.Enabled||old.Waiting!=node.Waiting||old.Selected!=node.Selected;
        if(targetChanged&&old!=null)
        {
            SuspendTile(w);
            rect.GetComponent<InventoryPosition>().Show(null);
            ReleaseIllustration(w,tree,old);
        }
        if(content)InventoryLayout.PatchTile(rect,cell);
        if(input)
        {
            if(obj.TryGetComponent<Selectable>(out var control))control.interactable=node.Enabled&&!node.Waiting;
            if(obj.TryGetComponent<ControlFeedback>(out var feedback))feedback.Refresh(node.Selected,node.Waiting);
            if(targetChanged||old!.Enabled!=node.Enabled||old.Waiting!=node.Waiting)navigationChanged=true;
        }
        if(targetChanged)obj.SetActive(true);
        if(node.Artwork!=null&&w.Illustration==null&&w.ArtJob==null)
            BindTileArtwork(tree,w,node.Artwork);
        return content||input;
    }
}
