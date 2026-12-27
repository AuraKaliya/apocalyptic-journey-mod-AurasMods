using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal sealed class ExpeditionTerm
    {
        public ExpeditionEffect Kind;
        public int Count,MissingPressure;
        public string Definition="";
        // Only the beneficiary can supply the personal pack offer, including an empty one.
        public string[]? OfferedCards;
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public bool IndependentPack;
        internal static ExpeditionTerm Freeze(ExpeditionChoiceEffect e)=>new ExpeditionTerm{Kind=e.Kind,Count=e.Amount,
            IndependentPack=e.IndependentPack,MissingPressure=e.PressureIfNoTarget,Definition=e.Definition??""};
    }
    internal sealed class ExpeditionOffer
    {
        public string Id="",Title="";
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public string[]? Relics;
        public ExpeditionTerm[] Terms=Array.Empty<ExpeditionTerm>();
        internal static ExpeditionOffer Freeze(ExpeditionOption choice)=>new ExpeditionOffer{Id=choice.Id,Title=choice.Title,
            Terms=choice.Effects.Select(ExpeditionTerm.Freeze).ToArray()};
    }
    internal sealed class ExpeditionDecision
    {
        public string Id="",Save="",Mode="",Run="",Owner="",Source="",Target="",Chosen="",Key="";
        public int Floor,Position=-1,Required=1,Revision=1,Passive;
        public bool Accepted,SharedApplied,AwaitingPackOffer;
        public string[] Members=Array.Empty<string>(),Offers=Array.Empty<string>();
        public bool[] Refreshed=new bool[3];
        public List<string> Picks=new List<string>();
        public ExpeditionOffer[] Pool=Array.Empty<ExpeditionOffer>();
        public Dictionary<string,string> Proofs=new Dictionary<string,string>(StringComparer.Ordinal);
        public Dictionary<string,string> OriginalRoles=new Dictionary<string,string>(StringComparer.Ordinal);
        public Dictionary<string,int> ExpectedMissing=new Dictionary<string,int>(StringComparer.Ordinal);
        public Dictionary<string,int> Missing=new Dictionary<string,int>(StringComparer.Ordinal);
        public Dictionary<string,ExpeditionCheckpoint> Checkpoints=new Dictionary<string,ExpeditionCheckpoint>(StringComparer.Ordinal);
        public Dictionary<string,ExpeditionApproval> Approvals=new Dictionary<string,ExpeditionApproval>(StringComparer.Ordinal);
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public int? TeamMissing;
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public Dictionary<string,string>? CostKeys;
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public bool Skipped;
        internal bool Hazard=>Owner.Length==0;
        internal static int Draw(string seed,int count)=>int.Parse(AtomicFileStore.Key(seed).Substring(0,7),NumberStyles.HexNumber,CultureInfo.InvariantCulture)%count;
        internal static ExpeditionDecision Create(ExpeditionFloor floor,string suffix,string member,IReadOnlyList<ExpeditionOption> pool,
            int required,int passive,string source,int position)
        {
            var result=new ExpeditionDecision{Save=floor.Save,Mode=floor.Mode,Run=floor.Run,Floor=floor.Floor,
                Owner=member,Key=suffix,Position=position,
                Pool=pool.Select(ExpeditionOffer.Freeze).ToArray(),Required=required,Passive=passive,Source=source};
            result.Id=OpeningOrder.Hash(new[]{result.Save,result.Mode,result.Run,result.Floor.ToString(CultureInfo.InvariantCulture),suffix,member});
            var remaining=result.Pool.Select(o=>o.Id).ToList();var choices=new List<string>();
            for(int i=0;i<3;i++)
            {
                int at=Draw(result.Id+"/"+i,remaining.Count);choices.Add(remaining[at]);remaining.RemoveAt(at);
            }
            result.Offers=choices.ToArray();return result;
        }
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public bool Reselect;
        internal bool CanReselect=>!Hazard&&Accepted&&!SharedApplied&&OriginalRoles.Count==0&&Approvals.Count==0&&
            Checkpoints.Count==0&&Proofs.Count==0&&ExpectedMissing.Count==0&&Missing.Count==0;
        internal void ReturnUnapproved()
        {
            if(!CanReselect)throw new InvalidOperationException("已批准的实物只能按原单核实。");
            Picks.Clear();Members=Array.Empty<string>();Target=Chosen="";Accepted=false;Reselect=true;
            Revision=checked(Revision+1);
        }
        internal bool CanComplete(IEnumerable<string> connected)=>Accepted&&!SharedApplied&&
            (Hazard?Members.Where(connected.Contains).All(Proofs.ContainsKey):Proofs.ContainsKey(Owner));
        // Recheck only pending choices. Never change an approved grant or physical checkpoint.
        internal bool RefreshUnapproved(string source,ExpeditionOffer[] current,Func<string,bool> present)
        {
            if(SharedApplied||Proofs.Count!=0||OriginalRoles.Count!=0||
                Approvals.Count!=0||Checkpoints.Count!=0||Missing.Count!=0||ExpectedMissing.Count!=0)return false;
            bool Matches(ExpeditionOffer old)
            {
                var match=current.SingleOrDefault(option=>option.Id==old.Id);
                return match!=null&&match.Terms.Length==old.Terms.Length&&old.Terms.Zip(match.Terms,(a,b)=>
                    a.Kind==b.Kind&&a.Definition==b.Definition&&a.Count==b.Count&&a.IndependentPack==b.IndependentPack&&a.MissingPressure==b.MissingPressure).All(v=>v);
            }
            if(Source!=source&&!Pool.All(Matches))return false;
            bool exhausted=!Hazard&&Required==1&&Effects().Any(t=>t.Kind==ExpeditionEffect.GivePackCard&&t.OfferedCards!=null&&
                t.OfferedCards.Length!=0&&t.OfferedCards.All(id=>!present(id)));
            if(!exhausted&&Source==source)return false;
            if(exhausted)
            {
                Reselect|=Accepted;
                Picks.Clear();Members=Array.Empty<string>();Target=Chosen="";Accepted=false;
            }
            Source=source;Revision=checked(Revision+1);return true;
        }
        internal int TeamPenalty(string[] members,Func<string,ExpeditionOffer,int> missing)=>Picks.Sum(id=>
        {
            var option=Pool.Single(o=>o.Id==id);
            return members.Select(member=>missing(member,option)).DefaultIfEmpty().Max();
        });
        internal bool CanSkip(Func<string,bool> enabled)=>!Hazard&&!Accepted&&!AwaitingPackOffer&&!SharedApplied&&
            !Offers.Any(enabled)&&(Refreshed.All(r=>r)||!Pool.Any(o=>!Offers.Contains(o.Id)&&enabled(o.Id)));
        internal bool VisibleTo(string player)=>Hazard||Owner==player;
        internal bool CanControl(string player,string host)=>Hazard?player==host:player==Owner;
        internal ExpeditionTerm[] Effects()=>Pool.Where(o=>Picks.Contains(o.Id)).SelectMany(o=>o.Terms).ToArray();
        internal string Operation(string member)=>OpeningOrder.Hash(new[]{Id,Chosen,member});
        internal bool Valid(string run,string save,string mode)=>Run==run&&Save==save&&Mode==mode&&Id==OpeningOrder.Hash(new[]{Save,Mode,Run,Floor.ToString(CultureInfo.InvariantCulture),Key,Owner})&&
            Source.Length==64&&Floor>0&&Required>=1&&Required<=3&&Revision>0&&Pool.Length>=3&&Pool.Length<=32&&Pool.Select(c=>c.Id).Distinct().Count()==Pool.Length&&
            Offers.Length==3&&Refreshed.Length==3&&Offers.Distinct().Count()==3&&Offers.All(id=>Pool.Any(p=>p.Id==id))&&Picks.Distinct().Count()==Picks.Count&&Picks.All(Offers.Contains)&&
            (!Skipped||!Hazard&&SharedApplied&&!Accepted&&Picks.Count==0)&&(!TeamMissing.HasValue||Hazard&&TeamMissing.Value>=0)&&
            (CostKeys==null||CostKeys.All(p=>Members.Contains(p.Key)&&p.Value.Length==64))&&(!Accepted||Picks.Count==Required&&Members.Length>0&&Members.Distinct().Count()==Members.Length&&Chosen==OpeningOrder.Hash(new object[]{Id,Picks,Target,Members}))&&
            Proofs.Keys.All(Members.Contains)&&Missing.Keys.All(Proofs.ContainsKey)&&OriginalRoles.Keys.All(Members.Contains)&&ExpectedMissing.Keys.All(OriginalRoles.ContainsKey)&&
            Checkpoints.All(p=>OriginalRoles.ContainsKey(p.Key)&&p.Value!=null&&p.Value.Ordinal>0&&p.Value.Digest.Length==64&&p.Value.Step.Length==64);
        internal string Change(string action,int slot,string target,string[] members,Func<string,bool> enabled)
        {
            if(Accepted||SharedApplied||AwaitingPackOffer)return "正在等待原选项或结算结果。";
            if(action=="skip")
            {
                if(!CanSkip(enabled))return "仍有可领取或可刷新的奖励。";
                Picks.Clear();Skipped=SharedApplied=true;Reselect=false;
            }
            else if(action=="confirm")
            {
                if(Picks.Count!=Required||Picks.Any(id=>!enabled(id)))return "请选择当前可用的足量选项。";
                if(members.Length==0)return "正在等待原生房间和认证成员一致。";
                if(Hazard)Picks=Offers.Where(Picks.Contains).ToList();
                Reselect=false;Target=target;Members=Hazard?members:new[]{Owner};
                Chosen=OpeningOrder.Hash(new object[]{Id,Picks,Target,Members});Accepted=true;
            }
            else
            {
                if(slot<0||slot>=3)return "原选项槽无效。";
                string id=Offers[slot];
                if(action=="pick")
                {
                    if(!Picks.Remove(id))
                    {
                        if(!enabled(id))return "原玩家没有可用目标。";
                        if(Required==1)Picks.Clear();
                        if(Picks.Count>=Required)return "所选数量已满。";Picks.Add(id);
                    }
                }
                else if(action=="refresh")
                {
                    var rest=Pool.Where(row=>!Offers.Contains(row.Id)&&enabled(row.Id)).Select(row=>row.Id).ToArray();
                    if(Refreshed[slot]||rest.Length==0)return "本槽已刷新，或当前没有可替换的候选。";
                    Offers[slot]=rest[Draw(Id+"/refresh/"+slot+"/"+string.Join("/",Offers),rest.Length)];Refreshed[slot]=true;Picks.Remove(id);
                }
                else return "未知选项操作。";
            }
            Revision=checked(Revision+1);return "";
        }
    }
    internal sealed partial class ExpeditionChoiceBook
    {
        public int Schema=1;
        public string Run="",Save="",Mode="";
        public Dictionary<string,ExpeditionDecision> Rows=new Dictionary<string,ExpeditionDecision>(StringComparer.Ordinal);
        internal static ExpeditionChoiceBook Empty(ExpeditionFloor f)=>new ExpeditionChoiceBook{Run=f.Run,Save=f.Save,Mode=f.Mode};
        // Completed grants never mutate again. Isolate all live rows from validation, failed saves and trial commands.
        internal ExpeditionChoiceBook ForEdit()=>new ExpeditionChoiceBook{Save=Save,Mode=Mode,Run=Run,Deferred=Deferred?.ToList(),
            Rows=Rows.ToDictionary(p=>p.Key,p=>p.Value.SharedApplied&&p.Value.Members.All(p.Value.Proofs.ContainsKey)?
                p.Value:JObject.FromObject(p.Value).ToObject<ExpeditionDecision>()!,StringComparer.Ordinal)};
        internal string Encode()
        {
            var data=JObject.FromObject(this);
            return new JObject{["data"]=data,["sha256"]=OpeningOrder.Hash(data)}.ToString(Formatting.None);
        }
        internal static ExpeditionChoiceBook Read(string raw,ExpeditionFloor f)
        {
            var body=JObject.Parse(raw);
            if(body["data"] is not JObject data||(string?)body["sha256"]!=OpeningOrder.Hash(data))throw new FormatException("循环模式选择记录损坏，原选择和刷新次数已保留。");
            var book=data.ToObject<ExpeditionChoiceBook>();
            if(book==null||book.Schema!=1||book.Run!=f.Run||book.Mode!=f.Mode||book.Save!=f.Save||
                book.Rows.Any(p=>p.Key!=p.Value.Id||!p.Value.Valid(f.Run,f.Save,f.Mode))||!book.ValidDeferred())throw new FormatException("循环模式原单与原存档或规则不一致。");
            return book;
        }
    }
}
