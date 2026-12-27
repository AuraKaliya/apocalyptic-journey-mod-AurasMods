using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;

namespace Terrias.Adventure;

internal abstract class AbyssSheet
{
    internal const string Bundle="endlessabyss.bundle",Prefab="Assets/Terrias/GUI/EndlessAbyss/EndlessAbyss.prefab",
        Palette="Assets/EndlessAbyssPalette.asset";
    protected const string Stage="Journey/Stage/",Header=Stage+"Header/",Progress=Stage+"Progress/Dialog/";
    protected const string Ivory="F5EBDD",Muted="B8ACBF",Warning="FFA3AA",Gold="FFE3B0";
    protected PanelSheet sheet=null!;
    protected readonly Dictionary<string,Action> actions=new(StringComparer.Ordinal);
    private readonly Dictionary<string,SelectionArtwork> art=new(StringComparer.Ordinal);
    private string focus="",origin="";
    private Action? detail;

    protected static PanelSheet Layers(string page)
    {
        var s=new PanelSheet(Bundle,Prefab,Palette);
        s.Visible("Map",page=="Map");s.Visible("Shock",page=="Shock");s.Visible("Journey",page!="Map"&&page!="Shock");
        return s;
    }
    protected void Begin(string page,string title="",string source="")
    {
        actions.Clear();art.Clear();
        sheet=Layers(page);
        sheet.Shortcut("Close","返回");
        if(page=="Shock")return;
        bool full=page is "Opening" or "Milestone" or "TargetPicker";
        foreach(string layer in new[]{"Opening","Milestone","TargetPicker","Departure","Progress"})sheet.Visible(Stage+layer,page==layer);
        sheet.Visible(Stage+"Landscape",full);
        sheet.Visible(Stage+"Landscape/Wash",page!="Milestone");
        sheet.Visible(Stage+"Header",full);
        sheet.Visible(Stage+"Detail",false);
        sheet.Visible(Header+"Back",page=="TargetPicker");
        sheet.Text(Header+"Title",string.Join(" ",title.ToCharArray()));sheet.Text(Header+"Source",source);
        sheet.Group(Stage+"Header",detail==null);
        sheet.Group(Stage+page,detail==null);
    }
    protected ViewComponent Finish()
    {
        detail?.Invoke();
        if(focus.Length>0){sheet.Focus(focus);focus="";}
        return ViewComponent.PanelWindow(sheet,new Dictionary<string,CharacterAppearance>()).WithPanelArtwork(art);
    }
    protected void Focus(string path)=>focus=path;
    protected void Button(string path,string label,Action change,bool enabled=true)
    {
        enabled&=detail==null||path.StartsWith(Stage+"Detail/",StringComparison.Ordinal);
        sheet.Button(path,path,label,enabled);
        if(enabled)actions.Add(path,change);
    }
    protected void Hover(string path,Action show)
    {
        if(!actions.ContainsKey(path))return;
        sheet.Preview(path,"Preview/"+path,"预览");actions.Add("Preview/"+path,show);
    }
    protected void Art(string path,ContentKind kind,string id)
    {
        string key=kind+"/"+id;
        art.TryAdd(key,new SelectionArtwork(kind,id));sheet.Resource(path,key);
    }
    protected void Pages(string root,int page,int count,Action<int> turn)
    {
        sheet.Text(root+"Pages/Index",(page+1)+" / "+Math.Max(1,count));
        Button(root+"Pages/Prev","上一页",()=>turn(page-1),page>0);
        Button(root+"Pages/Next","下一页",()=>turn(page+1),page+1<count);
    }
    private static string Tags(OpeningCandidate item,ExpeditionTarget? row)
    {
        var tags=row?.Tags??item.Tags;
        return string.IsNullOrWhiteSpace(tags)?item.Type:tags;
    }
    protected void Card(string path,OpeningCandidate item,ExpeditionTarget? row=null)
    {
        int rank=Math.Clamp(item.Rarity,1,3);
        Art(path+"Art",ContentKind.Card,item.Id);
        sheet.Image(path+"Frame",rank switch{1=>"DeckCopper",2=>"DeckGold",_=>"DeckPrism"});
        sheet.Image(path+"Rank","DeckRank"+rank);
        sheet.Text(path+"Caption",item.Name);sheet.Text(path+"Cost",row?.Cost??item.Cost);
        sheet.Text(path+"Tag",Tags(item,row));
        sheet.Text(path+"Text",item.Summary.Length==0?item.Description:item.Summary);
    }
    protected void Inspect(string from,OpeningCandidate item,string note,ExpeditionTarget? row=null)
    {
        const string d=Stage+"Detail/Dialog/";
        origin=from;Focus(d+"Back");
        detail=()=>{
            bool relic=row?.Position==0;
            sheet.Visible(Stage+"Detail",true);
            sheet.Visible(d+"Card",!relic);sheet.Visible(d+"Orbit",relic);sheet.Visible(d+"Art",relic);
            if(relic)Art(d+"Art",ContentKind.Relic,item.Id);else Card(d+"Card/",item,row);
            sheet.Text(d+"Name",item.Name);
            sheet.Text(d+"Property",relic?item.Rarity+" 阶遗物":(row?.Cost??item.Cost)+" 费　"+Tags(item,row));
            sheet.Text(d+"Effect",item.Description);
            sheet.Text(d+"Note",note);
            Button(d+"Back","返回",()=>CloseDetail());
        };
    }
    protected bool CloseDetail()
    {
        if(detail==null)return false;
        detail=null;Focus(origin);return true;
    }
    protected void Clear()
    {detail=null;focus=origin="";actions.Clear();art.Clear();}
    protected void Wait(string name,string text,string next,string label,Action close)
    {
        Begin("Progress");
        sheet.Image(Progress+"Icon","Seal");sheet.Text(Progress+"Name",name);
        sheet.Text(Progress+"Result",text);sheet.Text(Progress+"Next",next);
        sheet.Text(Progress+"Back/Label",label);
        Button(Progress+"Back",label,close);
    }
}
