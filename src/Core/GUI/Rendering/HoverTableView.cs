using System.Collections.Generic;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace Aura.Core.Presentation;

/// <summary>Non-interactive overlay. The existing anchor owns enter/exit and all input.</summary>
internal sealed class HoverTableView
{
    private readonly RectTransform root;
    private readonly List<TMP_Text> cells=new();
    private HoverTable? bound;
    internal HoverTableView(RectTransform parent)
    {
        var go=new GameObject("ReadOnlyHint",typeof(RectTransform),typeof(Image),typeof(CanvasGroup));
        root=(RectTransform)go.transform;root.SetParent(parent,false);root.anchorMin=root.anchorMax=root.pivot=new Vector2(0,1);
        var background=go.GetComponent<Image>();background.color=new Color(.045f,.037f,.10f,.98f);background.raycastTarget=false;
        var group=go.GetComponent<CanvasGroup>();group.blocksRaycasts=false;group.interactable=false;
        Hide();
    }
    internal void Release(){if(root!=null)UnityEngine.Object.Destroy(root.gameObject);}
    internal void Hide(){if(root!=null)root.gameObject.SetActive(false);}
    internal void Show(RectTransform anchor,HoverTable table)
    {
        if(root==null)return;
        var parent=(RectTransform)root.parent;var bounds=parent.rect;
        float width=Mathf.Min(730,bounds.width-20),height=68+54*(table.Rows.Count+1);
        float scale=Mathf.Min(1,(bounds.height-12)/height);
        if(bound!=table||root.sizeDelta.x!=width)
        {
            bound=table;root.sizeDelta=new Vector2(width,height);int used=0;
            void Cell(string label,float x,float y,float w,Color color)
            {
                if(used==cells.Count)cells.Add(UnityViewHost.Caption(root,"Cell","",ViewRect.Fill,23,false));
                var cell=cells[used++];
                if(!cell.gameObject.activeSelf)cell.gameObject.SetActive(true);
                if(cell.text!=label)cell.text=label;
                if(cell.color!=color)cell.color=color;
                var rect=cell.rectTransform;rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
                rect.anchoredPosition=new Vector2(16+x,-y);rect.sizeDelta=new Vector2(w-12,51);
            }
            Cell(table.Title,0,6,width-20,new Color(1,.85f,.5f));
            for(int row=-1;row<table.Rows.Count;row++)
            {
                var data=row<0?table.Columns:table.Rows[row];float x=0;
                for(int col=0;col<data.Count;col++)
                {
                    float w=(width-20)*(data.Count==3?(col==2?.52f:.24f):1f/data.Count);
                    Cell(data[col],x,58+54*(row+1),w,row<0?new Color(.72f,.72f,.94f):Color.white);x+=w;
                }
            }
            for(int i=used;i<cells.Count;i++)cells[i].gameObject.SetActive(false);
        }
        var source=anchor.GetComponentInParent<Canvas>()?.rootCanvas;
        var dest=parent.GetComponentInParent<Canvas>()?.rootCanvas;
        static Camera? CameraFor(Canvas? canvas)=>canvas==null||canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera;
        Vector2 Convert(Vector2 corner)
        {
            var world=anchor.TransformPoint(corner);
            if(source==dest)return parent.InverseTransformPoint(world);
            var pixel=RectTransformUtility.WorldToScreenPoint(CameraFor(source),world);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent,pixel,CameraFor(dest),out var point);
            return point;
        }
        var a=Convert(anchor.rect.min);
        var b=Convert(anchor.rect.max);
        float left=b.x-bounds.xMin+16;
        if(left+width*scale>bounds.width)left=a.x-bounds.xMin-width*scale-16;
        root.anchoredPosition=new Vector2(Mathf.Clamp(left,5,bounds.width-width*scale-5),
            -Mathf.Clamp(bounds.yMax-b.y-height*scale*.38f,6,bounds.height-height*scale-6));
        root.localScale=Vector3.one*scale;root.SetAsLastSibling();root.gameObject.SetActive(true);
    }
}

// Ordinary provider controls can use the same renderer as native HUDs without opening a choice.
internal sealed class HoverTableAnchor:MonoBehaviour,IPointerEnterHandler,IPointerExitHandler
{
    internal System.Func<RectTransform> Parent=null!;
    private HoverTable data=null!;
    private HoverTableView? view;
    private bool over;
    private Vector3 position;
    private Vector2 size;
    internal void Bind(HoverTable next){data=next;if(over)Show();}
    public void OnPointerEnter(PointerEventData e){if(over)return;over=true;Canvas.willRenderCanvases+=Follow;Show();}
    public void OnPointerExit(PointerEventData e)=>Hide();
    private void Show()
    {
        var rect=(RectTransform)transform;
        position=rect.position;size=rect.rect.size;
        (view??=new HoverTableView(Parent())).Show(rect,data);
    }
    private void OnRectTransformDimensionsChange(){if(over&&isActiveAndEnabled)Show();}
    private void Follow()
    {
        if(over&&(transform.position!=position||((RectTransform)transform).rect.size!=size))Show();
    }
    private void Hide(){if(over)Canvas.willRenderCanvases-=Follow;over=false;view?.Hide();}
    private void OnDisable()=>Hide();
    private void OnDestroy()=>view?.Release();
}
