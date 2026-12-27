using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch;

namespace Aura.Core.Adventure.Modes
{
    internal sealed class ExpeditionAssetStep
    {
        public ExpeditionEffect Kind;
        public int Amount,Missing;
        public string Id="",Instance="",Definition="",Rule="",Started="",Actual="";
        public string[] Native=Array.Empty<string>();
        public OpeningOrder? Opening;
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public string? OriginSite;
    }
    internal sealed class ExpeditionGrant
    {
        public string Order="",Run="",Player="",Source="";
        public int Schema=1,Cursor,Missing;
        public List<ExpeditionAssetStep> Steps=new List<ExpeditionAssetStep>();
        private static readonly OpeningPreparation Empty=new OpeningPreparation(0,0,new Dictionary<int,int>());
        private static string KindValue(IDictionary<string,string> data,string key)=>data.TryGetValue(key,out var value)?value:"";
        internal static string[] Tags(DataConfig data)=>(data.Vars.TryGetValue("Tag",out var tag)?tag:KindValue(data.data,"Tag"))
            .Split(new[]{'|',',','，',' ',';','；'},StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToArray();
        internal static DataConfig[] PhysicalCards(RoleTable role)=>role.cardList.Concat(role.UnCardList).Where(c=>c!=null&&!string.IsNullOrEmpty(c.InstanceID))
            .GroupBy(c=>c.InstanceID,StringComparer.Ordinal).Where(g=>g.Count()==1).Select(g=>g.Single()).ToArray();
        internal static DataConfig[] MainCards(RoleTable role)=>PhysicalCards(role)
            .Where(card=>role.cardList.Any(main=>ReferenceEquals(main,card))).ToArray();
        private static List<Dictionary<string,string>> Rows(DataType type,bool personal)
        {
            var game=Singleton<GameConfigManager>.Instance??throw new InvalidOperationException("原生内容表尚未就绪。");
            var values=game.AllowedRows(type);
            if(personal)values=game.CardPackCheck(values);
            return values.Where(x=>!string.IsNullOrWhiteSpace(KindValue(x,"Id"))&&!x["Id"].StartsWith("*",StringComparison.Ordinal)&&
                KindValue(x,"Rarity")!="7"&&(!personal||Singleton<GameRuntimeData>.Instance?.IsLocked(x["Id"])==false)).ToList();
        }
        private static IEnumerable<Dictionary<string,string>> Relics(bool personal)=>Rows(DataType.Relic,personal)
            .Where(r=>KindValue(r,"Rarity") is "1" or "2" or "3");
        internal static string[] EligibleRelics(bool personal)=>Relics(personal).Select(r=>r["Id"]).Distinct(StringComparer.Ordinal)
            .OrderBy(id=>id,StringComparer.Ordinal).ToArray();
        internal static IEnumerable<Dictionary<string,string>> RelicTargets(ExpeditionOffer offer,bool personal)=>Relics(personal)
            .Where(r=>offer.Relics==null||offer.Relics.Contains(r["Id"],StringComparer.Ordinal))
            .GroupBy(r=>r["Id"],StringComparer.Ordinal).Select(g=>g.First()).OrderBy(r=>r.Localize("Name"),StringComparer.Ordinal);
        internal static IEnumerable<(string Id,string Name,string Definition)> Targets(ExpeditionOffer offer,RoleTable role,bool personal)
        {
            var terms=offer.Terms.SingleOrDefault(s=>s.Kind==ExpeditionEffect.ChooseRelic||s.Kind==ExpeditionEffect.RemoveCardTag||s.Kind==ExpeditionEffect.EnchantCard);
            if(terms==null)return Array.Empty<(string,string,string)>();
            if(terms.Kind==ExpeditionEffect.ChooseRelic)
                return RelicTargets(offer,personal).Select(r=>(Id:r["Id"],Name:r.Localize("Name"),Definition:r["Id"])).ToArray();
            return MainCards(role).Where(c=>terms.Kind==ExpeditionEffect.RemoveCardTag?Tags(c).Contains(terms.Definition):
                !role.enchasedDict.ContainsKey(c.InstanceID)).Select((c,index)=>{
                    string name=c.data.Localize("Name");
                    string location="主牌组";
                    string cost=c.Vars.TryGetValue("Expend",out var current)?current:KindValue(c.data,"Expend");
                    string fee=int.TryParse(cost,out int value)&&value>=0?"　"+value+" 费":"";
                    var tags=Tags(c);var marks=tags.Select(DisplayName).Where((s,i)=>!string.IsNullOrWhiteSpace(s)&&s!=tags[i]);
                    string note=string.Join("、",marks);
                    return (c.InstanceID,(role.cardList.IndexOf(c)+1)+"　"+name+fee+"　"+location+(note==""?"":"　"+note),KindValue(c.data,"Id"));
                }).ToArray();
        }
        internal static string[] FrozenCards(string[] ids,Func<string,bool> exists)=>ids.Where(exists).ToArray();
        internal static bool PublishedCard(string id)
        {
            var game=Singleton<GameConfigManager>.Instance??throw new InvalidOperationException("原生内容表尚未就绪。");
            var row=game.AllowedRow(DataType.Card,id);
            return row!=null&&KindValue(row,"Id")==id&&KindValue(row,"Rarity")!="7"&&!id.StartsWith("*",StringComparison.Ordinal);
        }
        internal static string[] PackCards(ExpeditionTerm term,bool personal=false)=>FrozenCards(term.OfferedCards??Array.Empty<string>(),
            id=>PublishedCard(id)&&(!personal||Singleton<GameRuntimeData>.Instance?.IsLocked(id)==false));
        internal static bool Identified(RoleTable role)
        {
            bool Unique(IEnumerable<DataConfig> originals)
            {
                var ids=new HashSet<string>(StringComparer.Ordinal);
                return originals.All(c=>c!=null&&!string.IsNullOrWhiteSpace(c.InstanceID)&&ids.Add(c.InstanceID)&&
                    c.data!=null&&c.data.TryGetValue("Id",out var id)&&!string.IsNullOrWhiteSpace(id));
            }
            return role.cardList!=null&&role.UnCardList!=null&&role.relicList!=null&&role.WithoutArmedRelicList!=null&&
                Unique(role.cardList.Concat(role.UnCardList))&&Unique(role.relicList.Concat(role.WithoutArmedRelicList));
        }
        internal static string InventoryKey(RoleTable role)=>OpeningOrder.Hash(new object[]{
            role.cardList.OrderBy(c=>c.InstanceID,StringComparer.Ordinal).Select(c=>new object[]{c.InstanceID,c.data["Id"],Tags(c)}).ToArray(),
            role.relicList.OrderBy(c=>c.InstanceID,StringComparer.Ordinal).Select(c=>new[]{c.InstanceID,c.data["Id"]}).ToArray()});
        internal static string SelectionStamp(RoleTable role)=>OpeningOrder.Hash(new object[]{HasRoom(role),
            MainCards(role).Select(c=>new object[]{c.InstanceID,c.data["Id"],Tags(c),c.Vars.TryGetValue("Expend",out var cost)?cost:"",
                role.enchasedDict.TryGetValue(c.InstanceID,out var seal)?seal.InstanceID:""}).ToArray()});
        internal static bool HasRoom(RoleTable role)=>role.cardList.Count<role.CardTopCount||role.UnCardList.Count<role.MaxAlCardCount;
        internal static bool Available(ExpeditionOffer option,RoleTable role,bool personal)
        {
            foreach(var e in option.Terms)
            {
                if(e.Kind==ExpeditionEffect.GivePackCard&&(PackCards(e,personal).Length==0||
                    !HasRoom(role)))return false;
                if((e.Kind==ExpeditionEffect.ChooseRelic||e.Kind==ExpeditionEffect.RemoveCardTag||e.Kind==ExpeditionEffect.EnchantCard)&&!Targets(option,role,personal).Any())return false;
            }
            return true;
        }
        internal static bool TargetAllowed(ExpeditionOffer option,RoleTable role,string target,bool personal)=>
            option.Terms.Any(s=>s.Kind==ExpeditionEffect.ChooseRelic||s.Kind==ExpeditionEffect.RemoveCardTag||s.Kind==ExpeditionEffect.EnchantCard)?
                Targets(option,role,personal).Any(x=>x.Id==target):target.Length==0;
        internal static string DisplayName(string id)=>Singleton<GameConfigManager>.Instance?.GetOneById(id)?.Localize("Name")??id;
        internal static string Fingerprint(RoleTable role,string? expected=null)=>OpeningBaseline.NativeDigests(role,null,null).Match(expected);
        internal static int MissingFor(RoleTable role,ExpeditionTerm[] terms)=>terms.Sum(e=>
            e.Kind==ExpeditionEffect.LoseEquippedRelic&&role.relicList.Count==0||e.Kind==ExpeditionEffect.MarkRandomCards&&!MainCards(role).Any(c=>!Tags(c).Contains(e.Definition))?e.MissingPressure:0);
        private static bool IsCost(ExpeditionEffect kind)=>kind==ExpeditionEffect.LoseEquippedRelic||kind==ExpeditionEffect.MarkRandomCards;
        // Freeze the eligible originals at confirmation. The same operation seed then selects the same originals on either peer.
        internal static string CostKey(ExpeditionDecision row,RoleTable role)=>OpeningOrder.Hash(row.Effects().Where(t=>IsCost(t.Kind)).Select(t=>
            new {t.Kind,t.Definition,Items=(t.Kind==ExpeditionEffect.LoseEquippedRelic?role.relicList.AsEnumerable():
                MainCards(role).Where(c=>!Tags(c).Contains(t.Definition))).OrderBy(c=>c.InstanceID,StringComparer.Ordinal)
                .Select(c=>new[]{c.InstanceID,c.data["Id"]}).ToArray()}).ToArray());
        internal static ExpeditionGrant Plan(ExpeditionDecision row,RoleTable role,Func<DataType,string,string> source,IReadOnlyDictionary<string,string>? submittedDraws=null)
        {
            var grant=new ExpeditionGrant{Order=row.Operation(role.Id),Run=row.Run,Player=role.Id,Source=row.Source};
            var cards=MainCards(role);int count=0;
            foreach(var term in row.Effects().OrderBy(t=>IsCost(t.Kind)?0:1))
            {
                string seed=grant.Order+"/"+(++count).ToString(CultureInfo.InvariantCulture);
                if(term.Kind==ExpeditionEffect.EvolveEnemies||term.Kind==ExpeditionEffect.RaisePressure)continue;
                void Add(int index,string def="",string instance="",int amount=1)
                {
                    var step=new ExpeditionAssetStep{Kind=term.Kind,Id=OpeningOrder.Hash(new object[]{seed,index}),Amount=amount,Definition=def,Instance=instance};
                    if(term.Kind==ExpeditionEffect.ChooseRelic||term.Kind==ExpeditionEffect.GiveCards||term.Kind==ExpeditionEffect.GivePackCard||
                        term.Kind==ExpeditionEffect.GiveBlessing||term.Kind==ExpeditionEffect.EnchantCard)
                    {
                        var type=term.Kind==ExpeditionEffect.ChooseRelic?DataType.Relic:term.Kind==ExpeditionEffect.GiveBlessing?DataType.Bless:
                            term.Kind==ExpeditionEffect.EnchantCard?DataType.EnchTag:DataType.Card;
                        step.Rule=source(type,def);
                        if(instance.Length==0)step.Instance=new Guid(step.Id.Substring(0,32)).ToString();
                    }
                    grant.Steps.Add(step);
                }
                switch(term.Kind)
                {
                    case ExpeditionEffect.LoseEquippedRelic:
                    case ExpeditionEffect.MarkRandomCards:
                        var candidates=(term.Kind==ExpeditionEffect.LoseEquippedRelic?role.relicList.ToArray():cards.Where(c=>!Tags(c).Contains(term.Definition)).ToArray())
                            .OrderBy(c=>c.InstanceID,StringComparer.Ordinal).ToList();
                        if(candidates.Count==0){grant.Missing=checked(grant.Missing+term.MissingPressure);break;}
                        for(int i=0;i<term.Count&&candidates.Count>0;i++)
                        {
                            int at=ExpeditionDecision.Draw(seed+"/"+i,candidates.Count);var item=candidates[at];candidates.RemoveAt(at);
                            Add(i,term.Kind==ExpeditionEffect.MarkRandomCards?term.Definition:item.data["Id"],item.InstanceID);
                            grant.Steps.Last().Native=new[]{item.data["Id"]};
                        }
                        break;
                    case ExpeditionEffect.GiveCards:
                    case ExpeditionEffect.GivePackCard:
                    case ExpeditionEffect.GiveBlessing:
                        var pool=term.Kind==ExpeditionEffect.GivePackCard
                            ?(row.Hazard?NativeModes.CatalogCards(term.Definition,submittedDraws!=null):PackCards(term,submittedDraws==null))
                            :Rows(term.Kind==ExpeditionEffect.GiveBlessing?DataType.Bless:DataType.Card,submittedDraws==null)
                            .Where(r=>term.Kind==ExpeditionEffect.GiveBlessing||!string.IsNullOrWhiteSpace(KindValue(r,"PackBelong"))&&
                                !KindValue(r,"Tag").Split('|',',',' ').Intersect(new[]{"Curse","Unusable"}).Any()).Select(r=>r["Id"]).Distinct().OrderBy(id=>id,StringComparer.Ordinal).ToArray();
                        if(pool.Length==0)throw new InvalidOperationException("原玩家的可用奖励池为空，领取资格已保留。");
                        for(int i=0;i<term.Count;i++)
                        {
                            string id=OpeningOrder.Hash(new object[]{seed,i});
                            string picked=pool[ExpeditionDecision.Draw(seed+"/"+i,pool.Length)];
                            if(submittedDraws!=null)
                            {
                                if(!submittedDraws.TryGetValue(id,out var reported)||!pool.Contains(reported,StringComparer.Ordinal)||
                                    term.Kind==ExpeditionEffect.GivePackCard&&!row.Hazard&&reported!=picked)
                                    throw new InvalidOperationException("本人的抽取原件未能匹配本次批准的资源池。");
                                picked=reported;
                            }
                            Add(i,picked);
                        }
                        break;
                    case ExpeditionEffect.ChooseRelic:Add(0,row.Target);break;
                    case ExpeditionEffect.RemoveCardTag:
                    case ExpeditionEffect.EnchantCard:Add(0,term.Definition,row.Target);break;
                    case ExpeditionEffect.GiveOrigin:Add(0,OpeningBaseline.Names[ExpeditionDecision.Draw(seed,OpeningBaseline.Names.Length)],amount:term.Count);break;
                    default:Add(0,amount:term.Count);break;
                }
            }
            if(submittedDraws!=null&&grant.Draws().Count!=submittedDraws.Count)
                throw new InvalidOperationException("个人抽取回执包含未批准的额外步骤。");
            return grant;
        }
        internal Dictionary<string,string> Draws()=>Steps.Where(s=>s.Kind==ExpeditionEffect.GiveCards||s.Kind==ExpeditionEffect.GivePackCard||s.Kind==ExpeditionEffect.GiveBlessing)
            .ToDictionary(s=>s.Id,s=>s.Definition,StringComparer.Ordinal);
        internal OpeningOrder ForScript(ExpeditionDecision row,ExpeditionAssetStep s,OpeningBaseline before,Func<DataType,string,string> source)
        {
            var draft=new OpeningDraft{Save=row.Save,Mode=row.Mode,Intent=s.Id,Revision=before.NativeState,OriginAdds=new int[4]};
            if(s.Kind==ExpeditionEffect.GiveBlessing)draft.Blessings=new[]{s.Definition};
            else
            {
                int i=Array.IndexOf(OpeningBaseline.Names,s.Definition);
                draft.OriginAdds[i]=Math.Min(s.Amount,Math.Max(0,before.Caps[i]-before.OriginValues[i]));
            }
            var native=OpeningOrder.Authorize(draft,Player,before,Empty,source);
            if(s.Kind==ExpeditionEffect.GiveBlessing)native.Blessings[0].Instance=s.Instance;
            native.OperationSuffix="."+s.Id;
            return native;
        }
        internal string Encode()
        {
            var raw=JObject.FromObject(this);
            return new JObject{["data"]=raw,["sha256"]=OpeningOrder.Hash(raw)}.ToString(Formatting.None);
        }
        internal static ExpeditionGrant? Read(string path,ExpeditionDecision row,string player)
        {
            byte[] data;try{data=File.ReadAllBytes(path);}catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
            var file=JObject.Parse(AtomicFileStore.ReadUtf8(data));
            if(file["data"] is not JObject body||(string?)file["sha256"]!=OpeningOrder.Hash(body))throw new FormatException("本人的压力或奖励原单损坏。");
            var g=body.ToObject<ExpeditionGrant>();
            if(g==null||g.Schema!=1||g.Run!=row.Run||g.Source!=row.Source||g.Order!=row.Operation(player)||g.Player!=player||
                g.Cursor<0||g.Cursor>g.Steps.Count||g.Missing<0||g.Steps.Take(g.Cursor).Any(s=>s.Actual.Length!=64))throw new FormatException("本人的压力或奖励原单身份无效。");
            return g;
        }
    }
}
