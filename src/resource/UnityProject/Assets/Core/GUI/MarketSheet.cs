#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Presentation
{
    // A detached quotation. Editor fixtures and the game use the same view and cursor.
    public class MarketSheet
    {
        public const int Columns=3,Equipment=3,SocketCount=6;
        public static string SectionName(int section)=>section switch
        {
            0=>"主牌组",1=>"备用牌",2=>"遗物仓库",_=>"已装备遗物"
        };
        public sealed class CommandSpec
        {
            public readonly string Key,Text;
            public readonly bool Enabled;
            public CommandSpec(string key,string text,bool enabled=true){Key=key;Text=text;Enabled=enabled;}
        }
        public sealed class Lot
        {
            public string Identity="",Name="",Icon="",Description="",Rarity="",Cost="",Location="";
            public string Card="",Tags="",Summary="",Type="",Enchant="",EnchantIcon="",EnchantText="",Keywords="";
            public string Issue="",Badge="";
            public int Section=-1;
            public bool Curse,Back,Short,HasPrice;
            public Lot? Other;
            public CommandSpec? Price,Unequip;
            public int Rank=>int.TryParse(Rarity,out int n)?n:0;
            public string Label=>Name+(Badge.Length==0?"":" "+Badge);
            public string Info=>(Rank>0?Rank+" 阶":"")+(Card.Length>0&&Cost.Length>0?"  "+Cost+" 费":"");
            public string Hint=>Issue.Length>0?Issue:Enchant.Length>0?"出售时会一并移除永久附魔":"";
        }
        public sealed class Currency
        {
            public string Name="",Icon="",Alternative="";
            public int Amount;
        }
        public readonly List<Lot> Cards=new List<Lot>(),Relics=new List<Lot>(),Backpack=new List<Lot>();
        public string Title="商店",Status="",Visit="",Received="";
        public readonly Currency Payment=new Currency(),Proceeds=new Currency();
        public int StockNumber,StockTotal,Minimum,ReserveLimit;
        public CommandSpec? Refresh,PrevStock,NextStock,Confirm;
        public CommandSpec Close=new CommandSpec("Close","离开商店");
        public Lot? ConfirmItem;
        public bool Short,HasBackpack,Busy,RelicUsed,Removing,ClearPin;
        public Lot[][] Sections {get;private set;}=Array.Empty<Lot[]>();
        readonly Dictionary<string,Lot> items=new Dictionary<string,Lot>(StringComparer.Ordinal);
        public Lot? Find(string key)=>key.Length!=0&&items.TryGetValue(key,out var lot)?lot:null;
        public void Organize()
        {
            items.Clear();
            Sections=new Lot[4][];
            for(int section=0;section<4;section++)
            {
                var held=Backpack.Where(x=>x.Section==section);
                if(section!=Equipment)
                    held=held.OrderBy(x=>section==2?x.Rank:int.TryParse(x.Cost,out int n)?n:int.MaxValue)
                        .ThenBy(x=>x.Name,StringComparer.CurrentCulture);
                var list=Sections[section]=held.ToArray();
                foreach(var group in list.GroupBy(x=>(x.Name,x.Enchant)))
                {
                    int i=0;
                    foreach(var lot in group)lot.Badge=group.Count()>1?"·"+(++i):"";
                }
            }
            foreach(var lot in Backpack.Concat(Cards).Concat(Relics))
                if(lot.Identity.Length>0)items.Add(lot.Identity,lot);
        }
    }

    public sealed class MarketCursor
    {
        public MarketSheet Page {get;private set;}=new MarketSheet();
        public readonly float[] Offsets=new float[3];
        public int Tab {get;private set;}
        public string Pin {get;private set;}="";
        public string Hover="",Flipped="",Highlight="";
        public bool Menu {get;private set;}
        public MarketSheet.Lot[] List=>Page.Sections[Tab];
        public MarketSheet.Lot? Locked=>Page.Find(Pin);
        public MarketSheet.Lot? Showing=>Menu?Locked:Page.Find(Hover)??Locked;
        public void Bind(MarketSheet page)
        {
            bool reset=Page.Visit!=page.Visit;
            var previous=Locked;
            Page=page;
            if(reset){Array.Clear(Offsets,0,3);Tab=0;Highlight="";}
            Hover="";
            if(reset||page.ClearPin||Locked==null||Locked.Section!=previous?.Section)Select("");
            if(page.Busy||page.Confirm!=null)Menu=false;
            if(page.Received!=Highlight)Highlight="";
        }
        public void Switch(int tab)
        {
            if(tab<0||tab>2||tab==Tab)return;
            Tab=tab;Select("");
        }
        public void Select(string key,bool quick=false)
        {
            Pin=Page.Find(key)?.Identity??"";
            Menu=quick&&Locked!=null&&Locked.Section>=0;
            Hover=Flipped="";
        }
        public bool Reveal()
        {
            var item=Page.Find(Page.Received);
            if(item==null||item.Section<0)return false;
            if(item.Section<3)Switch(item.Section);
            Select(item.Identity);Highlight=item.Identity;
            return true;
        }
        public bool Back()
        {
            if(Page.Confirm!=null)return false;
            if(Menu){Menu=false;return true;}
            if(Pin.Length==0)return false;
            Select("");return true;
        }
    }
}
