using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Content;

namespace Terrias.Adventure;

internal sealed partial class SolarPanel
{
    private static int Fee(OpeningCandidate card)=>int.TryParse(card.Cost,out int value)&&value>=0?Math.Min(value,3):3;
    private static string Cost(OpeningCandidate card)=>string.IsNullOrWhiteSpace(card.Cost)?"—":card.Cost;
    private static string SourceName(OpeningCandidate card)=>string.IsNullOrEmpty(card.PackName)?"其他卡包":card.PackName.Trim('【','】');
    private bool Extra(string key)=>form.Rules.AdditionalCardPacks.Contains(key,StringComparer.OrdinalIgnoreCase);
    private IEnumerable<OpeningCandidate> Sources()=>form.Cards.GroupBy(c=>c.Pack,StringComparer.OrdinalIgnoreCase)
        .Select(group=>group.First()).OrderByDescending(c=>Extra(c.Pack)).ThenBy(SourceName,StringComparer.Ordinal).ThenBy(c=>c.Pack,StringComparer.Ordinal);
    private void ChangeCard(OpeningCandidate card,int delta)
    {
        if(delta<0)cards.Remove(card.Id);
        else if(cards.Count<DeckLimit)cards.Add(card.Id);
        lastCard=card.Id;SaveStep(0);
    }
    private void Card(string path,OpeningCandidate card)
    {
        int rarity=Math.Clamp(card.Rarity,1,3);
        int copies=cards.Count(id=>id==card.Id);
        Art(path+"/Illustration",ContentKind.Card,card.Id);
        sheet.Image(path+"/Frame",rarity==1?"DeckCopper":rarity==2?"DeckGold":"DeckPrism");
        sheet.Image(path+"/Rank","DeckRank"+rarity);
        sheet.Text(path+"/Name",card.Name);sheet.Text(path+"/Cost",Cost(card));
        sheet.Text(path+"/Description",Brief(card,27));sheet.Text(path+"/Tag",card.Tags);
        sheet.Visible(path+"/Quantity",copies>0);
        sheet.Text(path+"/Quantity/Count","×"+copies);
        sheet.Visible(path+"/Focus",card.Id==lastCard&&path.StartsWith("Deck/",StringComparison.Ordinal));
    }
    private static string Brief(OpeningCandidate item,int length)
    {
        if(item.Summary.Length>0&&item.Summary.Length<=length)return item.Summary;
        string text=(item.Summary.Length>0?item.Summary:item.Description).Replace("\r","").Replace("\n"," ").Trim();
        if(text.Length<=length)return text;
        int cut=text.LastIndexOfAny(new[]{'。','！','？'},length-1);
        return cut>=length/2?text.Substring(0,cut+1):text.Substring(0,char.IsHighSurrogate(text[length-2])?length-2:length-1)+"…";
    }
    private void Deck()
    {
        var sources=Sources().ToArray();
        string active=pack.Length==0?"全部卡包":SourceName(sources.First(c=>c.Pack==pack));
        Segment("Deck/Pack",pack.Length!=0);
        sheet.Text("Deck/Pack/Label",active,pack.Length==0?Ivory:Gold);
        Button("Deck/Pack",active,()=>{
            picker=true;returnTo="Deck/Pack";
            int index=Array.FindIndex(sources,c=>c.Pack==pack)+1;
            packPage=index/8;focus="PackPicker/Dialog/Item"+index%8;
        });
        sheet.Field("Deck/Search","Search",search,"搜索卡牌",32);
        sheet.Image("Deck/Search/Icon","SearchLens");
        sheet.Visible("Deck/Search/Icon",true);
        sheet.Visible("Deck/Search/Clear",search.Length>0);
        if(search.Length>0)
        {
            sheet.Text("Deck/Search/Clear/Label","×",Gold);
            Button("Deck/Search/Clear","清空",()=>{search="";page=0;focus="Deck/Search";});
        }
        for(int i=0;i<5;i++)
        {
            int index=i;string path="Deck/Costs/Item"+i;
            Segment(path,index==fee);
            Button(path,i==0?"全部费用":i==4?"3 费以上":(i-1)+" 费",()=>{fee=index;page=0;});
        }
        string word=search.Trim();
        var matches=form.Cards.Where(c=>(pack.Length==0||c.Pack==pack)&&(fee==0||Fee(c)==fee-1)&&
            c.Name.IndexOf(word,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
        bool hasDay=sources.Any(c=>Extra(c.Pack));
        int ordinary=sources.Count(c=>!Extra(c.Pack));
        string hint=pack.Length>0?(Extra(pack)?"日耀回忆默认卡包":"备战已选卡包"):
            hasDay?(ordinary>0?$"日耀包 ＋ {ordinary} 个备战卡包":"日耀：烬冠天幕"):$"备战已选 {ordinary} 个卡包";
        Pager("Deck",matches.Length,10,ref page,d=>page+=d,$"共 {matches.Length} 种卡牌",hint);
        sheet.Visible("Deck/Empty",matches.Length==0);
        for(int i=0;i<10;i++)
        {
            string path="Deck/Card"+i;
            var card=matches.ElementAtOrDefault(page*10+i);
            sheet.Visible(path,card!=null);
            if(card==null)continue;
            Card(path,card);
            Button(path,card.Name,()=>{if(Complete(0))Inspect(card,path);else ChangeCard(card,1);});
            Secondary(path,card);
        }
        const string basket="Deck/Selection/";
        sheet.Text(basket+"Heading/Count",$"{cards.Count} / {DeckLimit} 张",Complete(0)?Green:Gold);
        var totals=new int[4];
        foreach(string id in cards)if(cardIndex.TryGetValue(id,out var card))totals[Fee(card)]++;
        for(int i=0;i<4;i++)
        {
            int h=(int)Math.Round(27.0*totals[i]/Math.Max(1,totals.Max()));
            string cost=basket+"Costs/Fee"+i;
            sheet.Rect(cost+"/Bar",y:54-h,height:h);
            sheet.Rect(cost+"/Count",y:24-h);
            sheet.Text(cost+"/Count",totals[i].ToString(),totals[i]>0?Ivory:Muted);
        }
        sheet.Visible(basket+"EmptyArt",cards.Count==0);sheet.Visible(basket+"Empty",cards.Count==0);
        if(cards.Count==0)sheet.Image(basket+"EmptyArt","AstralDial","FFD99C84");
        var selected=cards.GroupBy(id=>id).ToArray();
        for(int i=0;i<11;i++)
        {
            string row=basket+"Row"+i;
            sheet.Visible(row,i<selected.Length);
            if(i>=selected.Length)continue;
            var card=cardIndex[selected[i].Key];
            sheet.Visible(row+"/Selected",card.Id==lastCard);
            Art(row+"/Info/Icon",ContentKind.Card,card.Id);
            sheet.Text(row+"/Info/Name",card.Name);sheet.Text(row+"/Info/Cost",Cost(card)+" 费");
            sheet.Text(row+"/Number",selected[i].Count().ToString());
            sheet.Text(row+"/Plus/Label","＋",Complete(0)?Disabled:Gold);
            Button(row+"/Info",card.Name,()=>Inspect(card,row+"/Info"));
            Button(row+"/Minus","移除一张",()=>ChangeCard(card,-1));
            Button(row+"/Plus","加入一张",()=>ChangeCard(card,1),!Complete(0));
        }
    }
    private void Packs()
    {
        const string root="PackPicker/Dialog";
        var sources=Sources().ToArray();
        Button(root+"/Close","返回",Back);
        Pager(root,sources.Length+1,8,ref packPage,d=>packPage+=d,$"共 {sources.Length} 个卡包","备战选包保持不变");
        for(int i=0;i<8;i++)
        {
            int index=8*packPage+i;
            string path=root+"/Item"+i;
            sheet.Visible(path,index<=sources.Length);
            if(index>sources.Length)continue;
            var first=index==0?null:sources[index-1];
            string id=first?.Pack??"",label=first==null?"全部卡包":SourceName(first);
            bool selected=pack==id;
            sheet.Image(path,selected?"CandidateSelected":"Candidate");
            if(first==null)sheet.Image(path+"/Cover","AstralDial");else Art(path+"/Cover",ContentKind.CardPack,id);
            sheet.Text(path+"/Name",label,selected?Gold:Ivory);
            sheet.Text(path+"/Source",first==null?"合并查看":Extra(id)?"日耀回忆":"备战已选",Muted);
            sheet.Text(path+"/Count",form.Cards.Count(c=>first==null||c.Pack==id)+" 种",selected?Green:Gold);
            Button(path,label,()=>{if(pack!=id){pack=id;page=0;}Back();});
        }
    }
    private void Inspect(OpeningCandidate item,string path)
    {detail=item;returnTo=path;focus="Detail/Dialog/Close";}
    private void Details(OpeningCandidate item)
    {
        const string box="Detail/Dialog/";
        bool card=step==0;
        sheet.Visible(box+"Card",card);sheet.Visible(box+"Orbit",!card);sheet.Visible(box+"Art",!card);
        if(card)Card(box+"Card",item);else Art(box+"Art",ContentKind.Blessing,item.Id);
        sheet.Text(box+"Title",item.Name);
        sheet.Text(box+"Kind",card?$"{SourceName(item)}　·　{Cost(item)} 费":Tiers[4-item.Tier]+"祝福");
        sheet.Text(box+"Text",item.Description);
        Button(box+"Close","返回",Back);
    }
}
