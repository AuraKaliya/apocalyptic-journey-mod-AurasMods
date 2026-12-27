using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;

namespace Terrias.Adventure;

// All persistent choices come back from Core on every binding. Only local navigation lives here.
internal sealed partial class SolarPanel:IOpeningPanel
{
    internal const string Bundle="solarpreparation.bundle",Prefab="Assets/Terrias/GUI/SolarPreparation/SolarPreparation.prefab",
        Palette="Assets/SolarPreparationPalette.asset";
    private const string Gold="FFE2A0",Ivory="FFF5E2",Muted="C0BFD6",Green="8DEBD5",Red="FFAA9C",Disabled="82788D";
    private static readonly string[] Pages={"Deck","Origins","Blessings","Review"};
    private static readonly string[] Labels={"开局牌组","分配本源","选择祝福","确认整备"};
    private static readonly string[] Tiers={"四阶","三阶","二阶","一阶"};
    private readonly Dictionary<string,Action> actions=new(StringComparer.Ordinal);
    private readonly Dictionary<string,SelectionArtwork> artwork=new(StringComparer.Ordinal);
    private readonly Dictionary<string,CharacterAppearance> portraits=new(StringComparer.Ordinal);
    private PanelSheet sheet=null!;
    private OpeningForm form=null!;
    private OpeningPanelChange result=null!;
    private readonly List<string> cards=new(),gifts=new();
    private Dictionary<string,int> points=new();
    private Dictionary<string,OpeningCandidate> cardIndex=new(),giftIndex=new();
    private string revision="",search="",pack="",lastCard="",returnTo="",focus="";
    private int step,fee,page,packPage,origin,tier,giftPage;
    private bool picker,waiting;
    private OpeningCandidate? detail;
    private bool Overlay=>picker||detail!=null;
    private int DeckLimit=>form.Rules.DeckSize;
    private int GiftLimit=>form.Rules.BlessingsPerTier.Values.Sum();
    private int Remaining=>form.AvailablePoints-points.Values.Sum();
    private int Limit(int index)=>form.Rules.BlessingsPerTier[4-index];
    private int Chosen(int index)=>gifts.Count(id=>giftIndex.TryGetValue(id,out var g)&&g.Tier==4-index);
    private bool Complete(int index)=>index switch{
        0=>cards.Count==DeckLimit,1=>Remaining==0,2=>Enumerable.Range(0,4).All(i=>Chosen(i)==Limit(i)),_=>Ready(3)};
    private bool Ready(int index)=>Enumerable.Range(0,index).All(Complete);
    public void Reset()
    {
        revision=search=pack=lastCard=returnTo=focus="";
        step=fee=page=packPage=origin=tier=giftPage=0;
        picker=waiting=false;detail=null;form=null!;
        actions.Clear();artwork.Clear();portraits.Clear();cards.Clear();gifts.Clear();points.Clear();
        cardIndex.Clear();giftIndex.Clear();
    }
    private void Art(string path,ContentKind kind,string id)
    {
        if(string.IsNullOrWhiteSpace(id)){sheet.Visible(path,false);return;}
        string key=kind+"/"+id;
        artwork.TryAdd(key,new SelectionArtwork(kind,id));
        sheet.Visible(path,true);sheet.Resource(path,key);
    }
    private void Button(string path,string label,Action action,bool enabled=true)
    {
        sheet.Button(path,path,label,enabled);
        if(enabled)actions.Add(path,action);
    }
    private void Secondary(string path,OpeningCandidate item)
    {
        string key="Info/"+path;
        sheet.Alternate(path,key,"查看详情");
        actions.Add(key,()=>Inspect(item,path));
    }
    private void Segment(string path,bool selected)
    {
        sheet.Image(path,selected?"SegmentSelected":"ButtonFace");
        sheet.Image(path+"/Rim",selected?"PrimaryRim":"ButtonRim");
    }
    private void SaveStep(int next)
    {
        if(!waiting&&next>=0&&next<4&&Ready(next))
            result=new OpeningPanelChange(OpeningPanelCommand.Edit,new OpeningSelection(cards,points,gifts),next);
    }
    private void Collapse()=>result=new OpeningPanelChange(OpeningPanelCommand.Collapse);
    private void Back()
    {
        if(Overlay){picker=false;detail=null;focus=returnTo;return;}
        if(waiting){Collapse();return;}
        if(step==0&&search.Length>0){search="";page=0;focus="Deck/Search";return;}
        if(step==0)Collapse();else SaveStep(step-1);
    }
    public OpeningPanelChange Input(ViewAction input)
    {
        result=new OpeningPanelChange(OpeningPanelCommand.Refresh);
        if(input.Key=="Close")Back();
        else if(!waiting&&!Overlay&&step==0&&input.Key=="Search"){search=input.Value??"";page=0;}
        else if(actions.TryGetValue(input.Key,out var action))action();
        return result;
    }
    public ViewComponent Render(OpeningPanelState state)
    {
        if(revision!=state.Form.Revision)Reset();
        if(!ReferenceEquals(form,state.Form))
        {
            form=state.Form;revision=form.Revision;
            cardIndex=form.Cards.ToDictionary(c=>c.Id,StringComparer.Ordinal);
            giftIndex=form.Blessings.ToDictionary(c=>c.Id,StringComparer.Ordinal);
            detail=null;picker=false;
            if(!form.Cards.Any(c=>c.Pack==pack))pack="";
        }
        actions.Clear();artwork.Clear();portraits.Clear();
        sheet=new PanelSheet(Bundle,Prefab,Palette);
        cards.Clear();cards.AddRange(state.Draft.Cards);
        gifts.Clear();gifts.AddRange(state.Draft.Blessings);
        points=state.Draft.OriginAdds.ToDictionary(p=>p.Key,p=>p.Value);
        waiting=state.Waiting;step=state.Step;
        if(waiting){picker=false;detail=null;step=3;}
        else if(!Ready(step))step=Enumerable.Range(0,step).First(i=>!Complete(i));
        for(int i=0;i<4;i++)
        {
            int index=i;string prefix="Header/Step"+i;
            sheet.Visible(Pages[i],step==i);
            string color=step==i?Gold:i<step?Green:Muted;
            sheet.Text(prefix+"/Name",Labels[i],color);
            sheet.Text(prefix+"/Index",i<step?"✓":(i+1).ToString(),color);
            sheet.Tint(prefix+"/Orbit",step==i?"FFFFFF":i<step?"A0DCD9AB":"B3A5C973");
            Button(prefix,Labels[i],()=>SaveStep(index),!waiting&&Ready(i));
        }
        Button("Header/Close","收起",Collapse);
        sheet.Text("Header/Player",form.CareerName);
        Art("Header/Avatar",ContentKind.Career,form.Career);
        Art("Header/Seal",ContentKind.Card,"Terrias_terrias_solar_coronation");
        switch(step){case 0:Deck();break;case 1:Origins();break;case 2:Blessings();break;default:Review();break;}
        Footer(state.Notice,state.CanQuery);
        foreach(string area in Pages.Concat(new[]{"Header","Footer"}))sheet.Group(area,!Overlay);
        sheet.Visible("Detail",detail!=null);sheet.Visible("PackPicker",picker);
        if(Overlay)
        {
            actions.Clear();
            if(picker)Packs();else Details(detail!);
        }
        if(focus.Length>0){sheet.Focus(focus);focus="";}
        sheet.Shortcut("Close",Overlay?"返回":"返回或收起");
        return ViewComponent.PanelWindow(sheet,portraits).WithPanelArtwork(artwork);
    }
    private void Footer(string notice,bool canQuery)
    {
        bool back=!waiting&&step>0;
        sheet.Visible("Footer/Back",back);
        if(back)Button("Footer/Back","上一步",Back);
        sheet.Rect("Footer/Tip",x:back?202:0);
        string tip=step switch{
            0 when Complete(0)=>"牌组已满。点击卡牌查看详情，点击右侧减号移除一张。",
            0=>"左键加入牌组　　右键查看详情　　收起后保留选择",
            1=>"点击本源查看超凡祝福。分配后仍可返回修改。",
            2 when Chosen(tier)==Limit(tier)=>"本阶已满。点击左侧查看详情，点击右侧移除一份。",
            2=>"点击左侧选择祝福，点击右侧移除一份。",
            _=>"确认后将替换本局初始牌组，并结算本源和祝福。"};
        if(waiting)tip=canQuery?"尚未收到确认，请查询上次提交的结果。":"已提交整备，正在等待房主确认。可收起窗口。";
        sheet.Text("Footer/Tip",notice.Length>0?notice:tip,canQuery||notice.Length>0&&!waiting?Red:Muted);
        string progress=step switch{
            0=>Complete(0)?$"已选满 {DeckLimit} 张":$"还需选择 {DeckLimit-cards.Count} 张",
            1=>Remaining==0?$"已分配 {form.AvailablePoints} 点":$"剩余 {Remaining} 点",
            2=>Complete(2)?$"已选满 {GiftLimit} 份":$"还需选择 {GiftLimit-gifts.Count} 份",
            _=>canQuery?"结果待核对":waiting?"等待确认":"整备齐全"};
        sheet.Text("Footer/Progress",progress,Complete(step)&&!waiting?Green:Gold);
        string title=waiting?(canQuery?"查询结果":"已提交"):step switch{0=>Labels[1],1=>Labels[2],2=>"核对整备",_=>"确认整备"};
        bool enabled=waiting?canQuery:Complete(step);
        sheet.Text("Footer/Next/Label",title,enabled?Gold:Muted);
        Button("Footer/Next",title,()=>{
            if(!waiting&&step<3)SaveStep(step+1);
            else result=new OpeningPanelChange(waiting?OpeningPanelCommand.Query:OpeningPanelCommand.Submit);
        },enabled);
    }
    private void Pager(string parent,int count,int size,ref int index,Action<int> turn,string label,string hint)
    {
        string bar=parent+"/Pages/";
        int pages=Math.Max(1,(count+size-1)/size);
        index=Math.Clamp(index,0,pages-1);
        sheet.Text(bar+"Total",label);sheet.Text(bar+"Hint",hint);
        foreach(string slot in new[]{"Prev","Number","Next"})sheet.Visible(bar+slot,pages>1);
        if(pages==1)return;
        sheet.Text(bar+"Number",$"{index+1} / {pages}");
        sheet.Text(bar+"Prev/Label","‹",index>0?Gold:Disabled);
        sheet.Text(bar+"Next/Label","›",index+1<pages?Gold:Disabled);
        Button(bar+"Prev","上一页",()=>turn(-1),index>0);
        Button(bar+"Next","下一页",()=>turn(1),index+1<pages);
    }
}
