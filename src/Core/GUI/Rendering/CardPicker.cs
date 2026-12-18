using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using Aura.Core.GUI;
using Aura.Core.Combat.Cards;
using Aura.Core.Content.Catalog;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Witch.Core;
using Witch.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private int cardRevision;
    private DisplayPool<int,CardTile>? pickerSpare;
    internal static TMP_Text Caption(Transform parent,string key,string label,ViewRect bounds,int size,bool center=true)
    {
        var go=Node(key,parent);Rect(go,bounds);Text(go,label,new ViewTheme(fontSize:size),center);
        var text=go.GetComponent<TMP_Text>();text.enableAutoSizing=true;text.fontSizeMin=14;text.fontSizeMax=size;
        return text;
    }
    private static string PileLabel(CardZone zone)=>zone switch
    {
        CardZone.DrawPile=>"抽牌堆",CardZone.Hand=>"手牌",CardZone.Discard=>"弃牌堆",
        CardZone.Preemptive=>"先制",CardZone.Resolving=>"结算中",CardZone.QueuedHand=>"即将入手",_=>"本场卡组"
    };

    private void DrawCardPicker(ChoiceRouter.Entry entry,ChoiceRouter.CardOffer offer)
    {
        var layer=modal!;
        bool Current()=>layer!=null&&modal==layer&&choices.Active==entry&&offer.Revision==cardRevision;
        var panel=Node("CardPicker",layer.transform);Rect(panel,new ViewRect(.035f,.035f,.965f,.965f,0,0,0,-54));
        panel.AddComponent<Image>().color=new Color(.71f,.55f,.29f);
        var surface=Node("Surface",panel.transform);Rect(surface,new ViewRect(0,0,1,1,3,3,-3,-3));
        surface.AddComponent<Image>().color=new Color(.063f,.052f,.125f,.99f);
        var root=surface.transform;
        Caption(root,"Title",offer.Spec.Title,new ViewRect(.02f,.925f,.51f,1),31,false).color=new Color(1,.84f,.5f);
        Caption(root,"Sources","可选 "+offer.Shown.Length+" 张    "+string.Join("    ",offer.Shown.GroupBy(c=>c.Zone).Select(g=>PileLabel(g.Key)+" "+g.Count())),
            new ViewRect(.52f,.925f,.98f,1),22).alignment=TextAlignmentOptions.Right;
        var count=Caption(root,"Selection","",new ViewRect(.02f,0,.54f,.085f),24,false);
        var picked=offer.Picked;
        var grid=Node("Cards",root);Rect(grid,new ViewRect(.015f,.086f,.985f,.925f));
        var viewport=(RectTransform)grid.transform;
        var bg=grid.AddComponent<Image>();bg.color=Color.clear;
        grid.AddComponent<RectMask2D>();
        var scroll=grid.AddComponent<ScrollRect>();scroll.viewport=viewport;scroll.horizontal=false;
        scroll.movementType=ScrollRect.MovementType.Clamped;scroll.scrollSensitivity=85;
        var content=(RectTransform)Node("Rows",viewport).transform;
        content.anchorMin=new Vector2(0,1);content.anchorMax=Vector2.one;content.pivot=new Vector2(.5f,1);
        scroll.content=content;content.anchoredPosition=new Vector2(0,offer.Scroll);
        var cells=new Dictionary<int,CardTile>();
        // One picker, one native face shape, at most twelve columns and six visible/overscan rows.
        var spare=pickerSpare=new DisplayPool<int,CardTile>(12*6,tile=>{if(tile!=null)Destroy(tile.gameObject);});
        void Park(CardTile tile)
        {
            if(SelectedObject==tile.gameObject)EventSystem.current?.SetSelectedGameObject(null);
            tile.gameObject.SetActive(false);
            tile.Bind(-1);
            spare.Return(0,tile);
        }
        int cols=1,rows=0;float width=0,height=0;
        var zoom=Node("Preview",root);zoom.AddComponent<CanvasGroup>().blocksRaycasts=false;zoom.SetActive(false);
        zoom.AddComponent<Image>().color=new Color(.055f,.046f,.12f,.98f);
        var art=Node("Enlarged",zoom.transform);Rect(art,new ViewRect(.02f,.05f,.52f,.95f));
        var zoomFace=CardFace(art.transform);
        var keywords=Caption(zoom.transform,"Keywords","",new ViewRect(.53f,.06f,.98f,.94f),23,false);
        keywords.richText=true;
        Button? confirm=null,cancel=null;
        void Submit(bool cancelled)
        {
            if(!Current()||!modalArmed)return;
            var result=choices.SubmitCards(entry,picked,cancelled);
            if(!result.IsSuccess)ShowNotice(result.Error.Message);
        }
        Button ActionButton(string label,float left,Action run)
        {
            var go=Node(label,root);Rect(go,new ViewRect(left,.014f,left+.19f,.072f));
            var fill=go.AddComponent<Image>();fill.color=new Color(.31f,.24f,.36f);
            var button=go.AddComponent<Button>();button.targetGraphic=fill;button.onClick.AddListener(()=>run());
            Caption(go.transform,"Label",label,ViewRect.Fill,24);
            return button;
        }
        if(offer.Spec.CancelLabel is string label)cancel=ActionButton(label,.785f,()=>Submit(true));
        if(!offer.Spec.CompleteAtLimit||offer.Max>1)confirm=ActionButton("完成选择",cancel!=null?.58f:.785f,()=>Submit(false));
        void Refresh()
        {
            int wanted=offer.Min;
            count.text=(wanted==offer.Max?"选择 "+wanted+" 张":"选择 "+wanted+" 至 "+offer.Max+" 张")+"     已选 "+picked.Count;
            if(confirm!=null)confirm.interactable=picked.Count>=wanted;
            foreach(var item in cells)
            {
                var card=offer.Shown[item.Key];int order=picked.IndexOf(card.InstanceId);
                item.Value.Mark(order,PileLabel(card.Zone));
            }
        }
        void Toggle(int index)
        {
            if(!Current()||!modalArmed)return;
            string id=offer.Shown[index].InstanceId;
            if(!picked.Remove(id)&&picked.Count<offer.Max)picked.Add(id);
            Refresh();
            if(offer.Spec.CompleteAtLimit&&picked.Count==offer.Max)Submit(false);
        }
        void Hover(int index,bool show)
        {
            if(zoom==null)return;
            zoom.SetActive(false);
            if(!show||!Current()||zoomFace==null||!cells.TryGetValue(index,out var tile)||tile.Face==null||!tile.Face.activeSelf)return;
            bool left=index%cols<cols/2;
            Rect(zoom,new ViewRect(left?.51f:.01f,.13f,left?.99f:.49f,.88f));
            zoom.SetActive(true);
            if(!Paint(zoomFace,tile.Tip,offer.Shown[index])){zoom.SetActive(false);return;}
            zoom.transform.SetAsLastSibling();
            Fit(zoomFace,((RectTransform)art.transform).rect.size);
            var tip=tile.Tip;var text=new List<string>{tip.title,tip.text};
            var dictionary=Singleton<TempDataManager>.Instance?.keyWordsDic;
            if(dictionary!=null)
            {
                dictionary.TryGetValue(Globals.Language??"Default",out var language);dictionary.TryGetValue("Default",out var fallback);
                foreach(string word in tip.keyWords.Distinct())
                {
                    string? detail=language?.GetValueOrDefault(word)??fallback?.GetValueOrDefault(word);
                    if(!string.IsNullOrEmpty(detail))text.Add(word+"　"+detail.Description());
                }
            }
            keywords.text=string.Join("\n\n",text);
        }
        void Navigate(int from,MoveDirection direction)
        {
            if(!Current())return;
            int next=from+(direction==MoveDirection.Up?-cols:direction==MoveDirection.Down?cols:direction==MoveDirection.Left?-1:1);
            if(next<0)return;
            if(next>=offer.Shown.Length)
            {
                var end=confirm!=null&&confirm.interactable?confirm:cancel;
                if(end!=null)end.Select();
                return;
            }
            float y=content.anchoredPosition.y,top=next/cols*height;
            scroll.StopMovement();content.anchoredPosition=new Vector2(0,Mathf.Clamp(y,top+height-viewport.rect.height,top));
            ShowRows();if(cells.TryGetValue(next,out var tile))tile.Select();
        }
        CardTile Create()
        {
            var go=Node("Card",content);var image=go.AddComponent<Image>();
            var tile=go.AddComponent<CardTile>();tile.targetGraphic=image;tile.Tip=go.AddComponent<KeywordDisplay>();
            tile.Face=CardFace(go.transform);
            tile.Label=Caption(go.transform,"Source","",new ViewRect(0,0,1,0,2,0,-2,30),21);
            tile.Fallback=Caption(go.transform,"Unavailable","",new ViewRect(.04f,.2f,.96f,.9f),22);
            tile.Pick=Toggle;tile.Move=Navigate;tile.Hover=Hover;tile.Focused=i=>offer.Focus=i;
            return tile;
        }
        void ShowRows()
        {
            if(!Current()||height<=0)return;
            var range=CollectionRange.Rows(offer.Shown.Length,cols,height,content.anchoredPosition.y,viewport.rect.height);
            int first=range.First,end=range.End;
            foreach(int i in cells.Keys.Where(i=>i<first||i>=end).ToArray())
            {
                Park(cells[i]);cells.Remove(i);
            }
            for(int i=first;i<end;i++)
            {
                if(cells.ContainsKey(i))continue;
                var tile=spare.Rent(0)??Create();cells.Add(i,tile);
                tile.Bind(i);tile.gameObject.SetActive(true);
                float x=i%cols*width,y=-(i/cols)*height;
                Rect(tile.gameObject,new ViewRect(0,1,0,1,x+5,y-height+4,x+width-5,y-4));
                var card=offer.Shown[i];
                if(tile.Face!=null)tile.Face.SetActive(true);
                bool painted=tile.Face!=null&&Paint(tile.Face,tile.Tip,card);
                tile.Fallback.text=painted?"":"卡面暂不可用"+"\n"+card.CurrentCost+" 费";
                tile.Tip.enabled=false;
                if(tile.Face!=null)
                {
                    tile.Face.SetActive(painted);
                    Fit(tile.Face,new Vector2(width-18,height-44),15);
                }
            }
            Refresh();
        }
        void Layout()
        {
            if(!Current()||viewport.rect.width<1||viewport.rect.height<1)return;
            zoom.SetActive(false);
            bool reselect=cells.TryGetValue(offer.Focus,out var focused)&&SelectedObject==focused.gameObject;
            foreach(var tile in cells.Values)Park(tile);
            cells.Clear();
            cols=Mathf.Clamp(Mathf.RoundToInt(viewport.rect.width/214f),3,12);
            width=viewport.rect.width/cols;
            height=Mathf.Max(215,viewport.rect.height/3f);
            rows=(offer.Shown.Length+cols-1)/cols;
            content.sizeDelta=new Vector2(0,rows*height);
            content.anchoredPosition=new Vector2(0,Mathf.Clamp(content.anchoredPosition.y,0,Mathf.Max(0,rows*height-viewport.rect.height)));
            ShowRows();
            if(reselect&&cells.TryGetValue(offer.Focus,out var same))same.Select();
        }
        scroll.onValueChanged.AddListener(_=>{if(!Current())return;offer.Scroll=content.anchoredPosition.y;if(zoom!=null)zoom.SetActive(false);ShowRows();});
        grid.AddComponent<PickerLayout>().Changed=Layout;
        Layout();
        if(cells.Count!=0)(cells.TryGetValue(offer.Focus,out var first)?first:cells.Values.First()).Select();
    }

    private static GameObject? CardFace(Transform parent)
    {
        var prefab=ResourceLoader.Load("UI/DisplayCard") as GameObject;if(prefab==null)return null;
        var face=Instantiate(prefab,parent,false);face.SetActive(true);
        foreach(var graphic in face.GetComponentsInChildren<Graphic>(true))graphic.raycastTarget=false;
        foreach(var action in face.GetComponentsInChildren<Selectable>(true))action.enabled=false;
        return face;
    }
    private bool Paint(GameObject face,KeywordDisplay tip,CombatCardView card)
    {
        var data=(choices.Cards?.Source as NativeCombatCards)?.OriginalPhysicalCard(card.InstanceId);
        if(data==null||!data.data.TryGetValue("Id",out string id)||id!=card.NativeId)return false;
        try
        {
            NativeCardViews.Preview(face.transform,tip,data,card.CurrentCost,card.Tags);
            return true;
        }
        catch(Exception error){Diag.For(log,"gui.card.preview")?.Write(("subject",id),("reason",error.GetBaseException()));return false;}
    }
    private static void Fit(GameObject face,Vector2 size,float y=0)
    {
        var rect=face.transform as RectTransform;
        if(rect==null)return;
        rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f);rect.anchoredPosition=new Vector2(0,y);
        var front=rect.Find("Front") as RectTransform;
        if(front!=null)front.localScale=Vector3.one;
        // The 100 × 100 Front node only positions layers. The root is the native 200 × 344 card envelope.
        var original=rect.rect.size;
        original=Vector2.Max(original,new Vector2(216,356));
        float scale=Mathf.Min(size.x/Mathf.Max(1,original.x),size.y/Mathf.Max(1,original.y));
        rect.localScale=new Vector3(scale,scale,1);
    }
}

internal sealed class PickerLayout:MonoBehaviour
{
    internal Action? Changed;
    private void OnRectTransformDimensionsChange()=>Changed?.Invoke();
}
internal sealed class CardTile:Button
{
    internal GameObject? Face;
    internal TMP_Text Label=null!,Fallback=null!;
    internal KeywordDisplay Tip=null!;
    internal Action<int> Pick=null!,Focused=null!;
    private bool Bound=>index>=0&&IsActive()&&IsInteractable();
    public override void OnSelect(BaseEventData e){if(!Bound)return;base.OnSelect(e);Focused?.Invoke(index);}
    internal Action<int,MoveDirection> Move=null!;
    internal Action<int,bool> Hover=null!;
    private int index=-1,pressed=-1;
    internal void Bind(int next){index=next;pressed=-1;}
    internal void Mark(int order,string zone)
    {
        image.color=order<0?new Color(.11f,.09f,.19f):new Color(.57f,.4f,.13f);
        Label.text=order<0?zone:(order+1)+"  ·  "+zone;
    }
    public override void OnPointerDown(PointerEventData e){pressed=index;base.OnPointerDown(e);}
    public override void OnPointerClick(PointerEventData e){if(Bound&&pressed==index&&e.button==PointerEventData.InputButton.Left)Pick(index);pressed=-1;}
    public override void OnSubmit(BaseEventData e){if(Bound&&EventSystem.current?.currentSelectedGameObject==gameObject)Pick(index);}
    public override void OnMove(AxisEventData e){if(!Bound)return;Move(index,e.moveDir);e.Use();}
    public override void OnPointerEnter(PointerEventData e){base.OnPointerEnter(e);Hover(index,true);}
    public override void OnPointerExit(PointerEventData e){base.OnPointerExit(e);Hover(index,false);}
}
