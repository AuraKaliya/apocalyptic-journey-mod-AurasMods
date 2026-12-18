#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;

namespace AuraTools.Opening
{
    public sealed class Entry
    {
        public string Id="",Name="",Cost="",Description="",Tags="",Pack="",PackName="",Provider="",Type="";
        public int Tier,Rarity;
        public bool Curse;
        public string Summary="",Explanation="",OtherFace="",Emphasis="";
    }
    public sealed class Loadout
    {
        public string Role="",CardsMode="native",RelicsMode="native";
        public List<string> Cards=new(),Relics=new();
        public string Mode(bool deck)=>deck?CardsMode:RelicsMode;
        public void Set(bool deck,string mode){if(deck)CardsMode=mode;else RelicsMode=mode;}
        public List<string> List(bool deck)=>deck?Cards:Relics;
        public Loadout Copy()=>new Loadout{Role=Role,CardsMode=CardsMode,RelicsMode=RelicsMode,Cards=new(Cards),Relics=new(Relics)};
    }
    public sealed class Plan
    {
        public bool PerRole;
        public Loadout Global=new();
        public List<Loadout> Roles=new();
        public string Name="",SingleRole="",Error="";
        public object Source;
        public Dictionary<string,string> Missing=new();
        public Dictionary<string,string> Names=new();
        public Loadout Get(string role,bool create=false)
        {
            if(role=="")return Global;
            var value=Roles.Find(v=>v.Role==role);
            if(value!=null)return value;
            value=new Loadout{Role=role,CardsMode="inherit",RelicsMode="inherit"};
            if(create)Roles.Add(value);
            return value;
        }
#if UNITY_EDITOR
        internal bool SameLoadout(Plan other)
        {
            static bool Same(Loadout a,Loadout b)=>a.CardsMode==b.CardsMode&&a.RelicsMode==b.RelicsMode&&
                a.Cards.SequenceEqual(b.Cards)&&a.Relics.SequenceEqual(b.Relics);
            return other!=null&&PerRole==other.PerRole&&Same(Global,other.Global)&&Roles.Count==other.Roles.Count&&
                Roles.All(r=>other.Roles.Any(v=>v.Role==r.Role&&Same(r,v)));
        }
#endif
        public Plan Copy()=>new Plan{PerRole=PerRole,Global=Global.Copy(),Roles=Roles.Select(v=>v.Copy()).ToList(),
            SingleRole=SingleRole,Name=Name,Missing=new(Missing),Names=new(Names),Source=Source};
    }
    public sealed class OpeningSession
    {
        public bool CompactCards;
        public Plan Draft=new(),Saved=new(),Applied;
        public readonly List<Entry> Roles=new(),Cards=new(),Relics=new();
        public readonly List<Plan> Presets=new();
        public readonly List<string> BaseDeck=new();
        public bool Enabled=true,Dirty,Unapplied,Ready=true,InLobby;
        #if UNITY_EDITOR
        public Action Return;
#endif
        public string Notice="",Language="简体中文";
        // The host owns storage, authority, accepted identities, file pickers and navigation.
        public Action<string,Plan,string,string> Command;
        public Func<Plan,Plan> ReadPreview;
        public static string Identity(string kind,string id)=>kind+"/"+id;
    }
    public sealed class OpeningPage
    {
        public string Context="",Feature="";
        public string Title="",Back="",Hint="",Status="",Save="",Apply="",Close="关闭",Overview="配置总览",Escape="";
        public readonly List<InventoryCell> Cells=new();
        public readonly List<string> AdjacentCards=new();
    }
}
