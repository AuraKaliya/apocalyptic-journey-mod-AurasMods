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
    private CardPickerSurface? picker;
    private Func<Button?>? pickerFocus;
    private string pickerLanguage="";
    private string PickerText(string zh,string hant,string en,string ja)=>new GuiText(zh,hant,en,ja).Resolve(pickerLanguage);
    private string PileLabel(CardZone zone)=>zone switch
    {
        CardZone.DrawPile=>PickerText("抽牌堆","抽牌堆","Draw pile","山札"),
        CardZone.Hand=>PickerText("手牌","手牌","Hand","手札"),
        CardZone.Discard=>PickerText("弃牌堆","棄牌堆","Discard pile","捨て札"),
        CardZone.Preemptive=>PickerText("先制","先制","Preemptive","先制"),
        CardZone.Resolving=>PickerText("结算中","結算中","Resolving","解決中"),
        CardZone.QueuedHand=>PickerText("即将入手","即將入手","Incoming","入手待ち"),
        _=>PickerText("本场卡组","本場卡組","Battle deck","戦闘デッキ")
    };

    private static void ReadPickerInput(CardPickerSurface view)
    {
        float page=view.Reading.viewport.rect.height*.85f;
        var keyboard=UnityEngine.InputSystem.Keyboard.current;
        if(keyboard?.pageDownKey.wasPressedThisFrame==true)view.ScrollText(page);
        else if(keyboard?.pageUpKey.wasPressedThisFrame==true)view.ScrollText(-page);
        else if(UnityEngine.InputSystem.Gamepad.current is {} pad)
        {
            float stick=pad.rightStick.ReadValue().y;
            if(Mathf.Abs(stick)>.2f)view.ScrollText(-stick*Time.unscaledDeltaTime*530);
        }
    }

    private void DrawCardPicker(ChoiceRouter.Entry entry,ChoiceRouter.CardOffer offer)
    {
        var layer=modal!;
        bool Current()=>layer!=null&&modal==layer&&choices.Active==entry&&offer.Revision==cardRevision&&!entry.Submitting;
        var spec=offer.Spec;
        var shown=offer.Shown;
        pickerLanguage=views.Language;
        var piles=shown.GroupBy(c=>c.Zone).ToDictionary(g=>g.Key,g=>(Label:PileLabel(g.Key),Count:g.Count()));
        string sources=string.Join("      ",piles.Values.Select(g=>g.Label+"  "+g.Count));
        var font=layer.GetComponentInParent<Canvas>()?.GetComponentInChildren<TMP_Text>(true)?.font;
        var view=picker=CardPickerSurface.Create((RectTransform)layer.transform,common.Theme,font,
            spec.LocalizedTitle?.Resolve(pickerLanguage)??spec.Title,sources);
        var cells=new Dictionary<int,CardTile>();
        var spare=pickerSpare=new DisplayPool<int,CardTile>(60,tile=>{if(tile!=null)Destroy(tile.gameObject);});
        var picked=offer.Picked;
        var zoom=CreateFace(view.Preview);
        int inspected=-1;
        string unavailable=PickerText("卡面暂不可用","卡面暫不可用","Preview unavailable","プレビューなし");
        string instruction=spec.Instruction?.Resolve(pickerLanguage)??PickerText("点选一张牌","點選一張牌","Choose a card","札を1枚選ぶ");
        string range=offer.Min==offer.Max?offer.Min.ToString():offer.Min+"–"+offer.Max;
        Button? confirm=null,cancel=null;

        void Submit(bool cancelled)
        {
            if(!Current()||!modalArmed)return;
            var result=choices.SubmitCards(entry,picked,cancelled);
            if(!result.IsSuccess)ShowNotice(result.Error.Message);
        }
        Button ActionButton(string key,string text,bool primary,int offset)
        {
            var button=view.ActionButton(key,text,primary,offset);
            var feedback=ControlFeedback.Mount(button,log:log);feedback.Refresh();
            button.onClick.AddListener(()=>{if(Current()&&modalArmed&&feedback.TryActivate())Submit(!primary);});
            return button;
        }
        if(spec.CancelLabel!=null)
            cancel=ActionButton("Cancel",spec.LocalizedCancel?.Resolve(pickerLanguage)??spec.CancelLabel,false,0);
        if(!spec.CompleteAtLimit||offer.Max>1)
            confirm=ActionButton("Confirm",PickerText("完成选择","完成選擇","Confirm","決定"),true,cancel==null?0:320);
        view.Footer((cancel==null?0:1)+(confirm==null?0:1));

        void Mark(int index)
        {
            if(!cells.TryGetValue(index,out var tile))return;
            var card=shown[index];
            bool suggest=offer.Suggested?.Invoke(card)==true&&picked.Count==0;
            tile.Slot.Mark(index==inspected,picked.IndexOf(card.InstanceId),suggest?
                PickerText("◆ 顾问建议","◆ 顧問建議","◆ Suggested","◆ おすすめ"):piles.Count>1?piles[card.Zone].Label:"");
            tile.Slot.Pile.color=suggest?SceneFrame.Tint(0xffda88):SceneFrame.Tint(0xc1bed9);
        }
        Button? Focused()=>cells.TryGetValue(offer.Focus,out var selected)?selected:null;
        // Scrolling the description can temporarily clear EventSystem selection.
        // Return to the card being read without resetting the detail scroll.
        pickerFocus=()=>cells.TryGetValue(inspected,out var reading)&&view.VisibleFocus(inspected)==inspected?reading:Focused();
        void Refresh()
        {
            if(confirm!=null)
            {
                view.Summary.text=PickerText($"选择 {range} 张     已选 {picked.Count}",$"選擇 {range} 張     已選 {picked.Count}",
                    $"Choose {range}     Selected {picked.Count}",$"{range}枚選択     選択済み {picked.Count}枚");
                if(spec.Instruction!=null)view.Summary.text+="    "+instruction;
                confirm.interactable=picked.Count>=offer.Min;
                confirm.GetComponent<ControlFeedback>().Refresh();
                confirm.navigation=new Navigation{mode=Navigation.Mode.Explicit,selectOnUp=Focused(),selectOnRight=cancel};
            }
            else view.Summary.text=instruction;
            if(cancel!=null)cancel.navigation=new Navigation{mode=Navigation.Mode.Explicit,selectOnUp=Focused(),
                selectOnLeft=confirm!=null&&confirm.interactable?confirm:null};
            foreach(int i in cells.Keys)Mark(i);
        }
        void Toggle(int index)
        {
            if(!Current()||!modalArmed||!cells.TryGetValue(index,out var tile)||!tile.Feedback.TryActivate())return;
            string id=shown[index].InstanceId;
            if(offer.Toggle(id))Submit(false);
            else Refresh();
        }
        void Inspect(int index)
        {
            if(!Current()||index==inspected||index<0||index>=shown.Length)return;
            int old=inspected;inspected=index;
            Mark(old);Mark(index);
            var card=shown[index];
            var result=DrawPhysical(zoom,card);
            string pile=piles[card.Zone].Label;
            var info=new List<string>();
            if(!string.IsNullOrWhiteSpace(result.Effect))info.Add(result.Effect.Trim());
            if(result.Painted&&zoom!=null&&Singleton<TempDataManager>.Instance?.keyWordsDic is {} dictionary)
            {
                dictionary.TryGetValue(Globals.Language??"Default",out var language);
                dictionary.TryGetValue("Default",out var fallback);
                foreach(string word in zoom.keyWords.Distinct())
                {
                    string? detail=language?.GetValueOrDefault(word)??fallback?.GetValueOrDefault(word);
                    if(!string.IsNullOrWhiteSpace(detail))info.Add("<color=#FFE29C>"+word+"</color>　"+detail!.Description());
                }
            }
            view.Describe(result.Name,string.IsNullOrEmpty(result.Rarity)?pile:result.Rarity+"  ·  "+pile,
                string.Join("\n\n",info),result.Painted?"":unavailable+"\n"+result.Name);
        }
        void SubmitFocused(int index)
        {
            if(!Current()||!modalArmed)return;
            // The pointer can inspect another card without moving keyboard focus.
            // Never commit a card hidden by the viewport or absent from the detail pane.
            if(inspected!=index||view.VisibleFocus(index)!=index)
            {
                view.Reveal(index);ShowRows();Inspect(index);
                return;
            }
            Toggle(index);
        }
        void Navigate(int from,AxisEventData axis)
        {
            if(!Current())return;
            int next=from+(axis.moveDir==MoveDirection.Up?-view.Columns:axis.moveDir==MoveDirection.Down?view.Columns:
                axis.moveDir==MoveDirection.Left?-1:1);
            if(next<0)return;
            if(next>=shown.Length)
            {
                if(axis.moveDir==MoveDirection.Down&&from/view.Columns<(shown.Length-1)/view.Columns)next=shown.Length-1;
                else
                {
                    var end=confirm!=null&&confirm.interactable?confirm:cancel;
                    if(end!=null)EventSystem.current?.SetSelectedGameObject(end.gameObject,axis);
                    return;
                }
            }
            offer.Focus=next;view.Reveal(next);ShowRows();
            if(cells.TryGetValue(next,out var tile))EventSystem.current?.SetSelectedGameObject(tile.gameObject,axis);
        }
        CardTile Create()
        {
            var slot=view.CreateSlot();
            var tile=slot.Root.gameObject.AddComponent<CardTile>();
            tile.Slot=slot;tile.targetGraphic=slot.Root.GetComponent<Image>();
            tile.Face=CreateFace(slot.Face);
            tile.Feedback=ControlFeedback.Mount(tile,log:log);
            tile.Pick=Toggle;tile.Accept=SubmitFocused;tile.Move=Navigate;tile.Hover=Inspect;
            tile.Focused=i=>{if(Current()){offer.Focus=i;Inspect(i);Refresh();}};
            return tile;
        }
        void ShowRows(bool resized=false)
        {
            if(!Current()||view.RowHeight<=0)return;
            var visible=view.Visible();
            offer.Scroll=view.Offset;
            bool recover=false;
            foreach(int i in cells.Keys.Where(i=>i<visible.First||i>=visible.End).ToArray())
            {
                var old=cells[i];
                if(SelectedObject==old.gameObject){recover=true;EventSystem.current?.SetSelectedGameObject(null);}
                old.Bind(-1);old.gameObject.SetActive(false);
                cells.Remove(i);spare.Return(0,old);
            }
            for(int i=visible.First;i<visible.End;i++)
            {
                if(cells.TryGetValue(i,out var existing))
                {
                    if(resized)
                    {
                        view.Position(existing.Slot,i);
                        if(existing.Face!=null)Fit(existing.Face.gameObject,existing.Slot.Face.rect.size);
                    }
                    continue;
                }
                var tile=spare.Rent(0)??Create();cells.Add(i,tile);
                tile.Bind(i);view.Position(tile.Slot,i);
                tile.gameObject.SetActive(true);
                var result=DrawPhysical(tile.Face,shown[i]);
                tile.Slot.Fallback.text=result.Painted?"":result.Name+"\n"+unavailable;
                tile.Feedback.Refresh();
                Mark(i);
            }
            int visibleFocus=view.VisibleFocus(offer.Focus);
            if(recover||offer.Focus!=visibleFocus)
            {
                offer.Focus=visibleFocus;
                if(recover||SelectedObject?.GetComponent<CardTile>()!=null)Focused()?.Select();
                else
                {
                    if(view.VisibleFocus(inspected)!=inspected)Inspect(visibleFocus);
                    Refresh();
                }
            }
        }
        void Layout()
        {
            if(!Current()||view.Panel.rect.width<=0||view.Panel.rect.height<=0)return;
            view.Arrange(shown.Length,piles.Count>1||offer.Suggested!=null,offer.Scroll);
            view.Reveal(offer.Focus);
            ShowRows(true);
            if(zoom!=null)Fit(zoom.gameObject,view.Preview.rect.size);
            Refresh();
        }
        view.Resized=Layout;
        view.Cards.onValueChanged.AddListener(_=>ShowRows());
        Layout();
        Inspect(offer.Focus);
        Focused()?.Select();
        ControlFeedback.Open(view.Panel);
    }

    private KeywordDisplay? CreateFace(Transform parent)
    {
        try
        {
            var face=CardFace(parent);
            if(face==null)return null;
            var tip=face.GetComponent<KeywordDisplay>()??face.AddComponent<KeywordDisplay>();
            tip.enabled=false;
            return tip;
        }
        catch(Exception error)
        {
            Diag.For(log,"gui.card.preview")?.Write(("subject","DisplayCard"),("reason",error.GetBaseException()));
            return null;
        }
    }

    private static GameObject? CardFace(Transform parent)
    {
        var prefab=ResourceLoader.Load("UI/DisplayCard") as GameObject;if(prefab==null)return null;
        var face=Instantiate(prefab,parent,false);face.SetActive(true);
        foreach(var graphic in face.GetComponentsInChildren<Graphic>(true))graphic.raycastTarget=false;
        foreach(var action in face.GetComponentsInChildren<Selectable>(true))action.enabled=false;
        return face;
    }
    private (bool Painted,string Name,string Rarity,string Effect) DrawPhysical(KeywordDisplay? tip,CombatCardView card)
    {
        string label="",cost=card.CurrentCost.HasValue?PickerText("费用 ","費用 ","Cost ","コスト ")+card.CurrentCost:"";
        try
        {
            var data=(choices.Cards?.Source as NativeCombatCards)?.OriginalPhysicalCard(card.InstanceId);
            if(data!=null&&data.data.TryGetValue("Id",out var id)&&id==card.NativeId)
            {
                label=data.data.Localize(data.FaceKey("Name"))??"";
                if(tip!=null)
                {
                    tip.gameObject.SetActive(true);
                    var info=NativeCardViews.Preview(tip.transform,tip,data,card.CurrentCost,card.Tags);
                    Fit(tip.gameObject,((RectTransform)tip.transform.parent).rect.size);
                    return (true,info.Name,info.Rarity,info.Effect);
                }
            }
        }
        catch(Exception error)
        {Diag.For(log,"gui.card.preview")?.Write(("subject",card.NativeId),("reason",error.GetBaseException()));}
        if(tip!=null)tip.gameObject.SetActive(false);
        return (false,(label+" "+cost).Trim(),"","");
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

internal sealed class CardTile:Button
{
    internal CardPickerSurface.Slot Slot=null!;
    internal KeywordDisplay? Face;
    internal ControlFeedback Feedback=null!;
    internal Action<int> Pick=null!,Accept=null!,Focused=null!,Hover=null!;
    internal Action<int,AxisEventData> Move=null!;
    private int index=-1,pressed=-1;
    private bool Bound=>index>=0&&IsActive()&&IsInteractable();
    internal void Bind(int next){index=next;pressed=-1;}
    public override void OnSelect(BaseEventData e){if(!Bound)return;base.OnSelect(e);Focused(index);}
    public override void OnPointerDown(PointerEventData e){pressed=index;base.OnPointerDown(e);}
    public override void OnPointerClick(PointerEventData e)
    {
        bool accept=Bound&&pressed==index&&e.button==PointerEventData.InputButton.Left;
        pressed=-1;if(accept)Pick(index);
    }
    public override void OnSubmit(BaseEventData e){if(Bound&&EventSystem.current?.currentSelectedGameObject==gameObject)Accept(index);}
    public override void OnMove(AxisEventData e){if(!Bound)return;Move(index,e);e.Use();}
    public override void OnPointerEnter(PointerEventData e){base.OnPointerEnter(e);if(Bound)Hover(index);}
}
