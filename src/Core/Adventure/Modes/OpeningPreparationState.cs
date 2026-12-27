using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Core.Content.Catalog;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal sealed class OpeningAsset
    {
        public string Definition="",Instance="",Parameters="";
        internal static OpeningAsset Read(DataConfig original)=>new OpeningAsset {Definition=original.data["Id"],Instance=original.InstanceID,
            Parameters=OpeningOrder.Hash(original.Vars.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>new[]{p.Key,p.Value}).ToArray())};
        internal DataConfig Create(DataType type)
        {
            var result=new DataConfig(Definition,type);
            result.Vars["InstanceID"]=Instance;
            return result;
        }
    }
    internal sealed class OpeningBaseline
    {
        public string Career="",NativeState="";
        public string[] Chosen=Array.Empty<string>(),Extraordinary=Array.Empty<string>();
        public int[] OriginValues=Array.Empty<int>(),Caps=Array.Empty<int>();
        public OpeningAsset[] Deck=Array.Empty<OpeningAsset>(),Reserve=Array.Empty<OpeningAsset>(),Blessings=Array.Empty<OpeningAsset>();
        public SortedDictionary<string,OpeningAsset> Enchantments=new SortedDictionary<string,OpeningAsset>(StringComparer.Ordinal);
        internal static readonly string[] Names={"Strength","Lucky","Perceive","Wisdom"};
        internal static Dictionary<string,int> Additions(int[] values)=>Names.Select((name,i)=>(name,i)).ToDictionary(p=>p.name,p=>values[p.i]);
        // Native RoleTable.VarsCheck numbers Wisdom before Perceive.
        internal static string Milestone(string name,int index)=>"blessing_"+(100+4*index+
            (name switch{"Strength"=>1,"Lucky"=>2,"Wisdom"=>3,"Perceive"=>4,_=>throw new ArgumentException(nameof(name))}));
        internal static OpeningBaseline Read(RoleTable role,string? excludedBlessing=null,string? operation=null,string? expected=null)
        {
            var chosen=role.ChooseVars??new List<string>();
            return new OpeningBaseline{Career=role.Career?.data["Id"]??"",NativeState=NativeDigests(role,excludedBlessing,operation).Match(expected),Chosen=chosen.ToArray(),
                Extraordinary=role.ExtraordinaryBlessings.ToArray(),
                OriginValues=Names.Select(n=>role.VarsMap[n]).ToArray(),
                Caps=Names.Select(n=>role.GetVarUpperBound(n)).ToArray(),
                Deck=role.cardList.Select(OpeningAsset.Read).ToArray(),Reserve=role.UnCardList.Select(OpeningAsset.Read).ToArray(),
                Enchantments=new SortedDictionary<string,OpeningAsset>(role.enchasedDict.ToDictionary(p=>p.Key,p=>OpeningAsset.Read(p.Value)),StringComparer.Ordinal),
                Blessings=role.blessingConfigs.Select(OpeningAsset.Read).ToArray()};
        }
        internal static IEnumerable<string> NativeDigests(RoleTable role,string? excludedBlessing,string? operation)
        {
            // The host saves these gameplay fields with Newtonsoft. Remove the protocol's own cursor before hashing the role.
            var stored=JObject.FromObject(role);
            if(stored.GetValue("SpecialVarMap",StringComparison.OrdinalIgnoreCase) is JObject marks)
            {
                AdventureModeService.OmitAwardProtocol(marks);
                foreach(var name in new[]{"Aura.Core.Opening.Progress","Aura.Core.Opening.Applied","Aura.Core.Opening.RoleSync"})
                {marks.Remove(name);if(operation!=null)marks.Remove(name+operation);}
            }
            if(excludedBlessing!=null&&stored.GetValue("blessingConfigs",StringComparison.OrdinalIgnoreCase) is JArray blessings)
            {
                int index=role.blessingConfigs.ToList().FindIndex(b=>b.InstanceID==excludedBlessing);
                if(index>=0&&index<blessings.Count)blessings.RemoveAt(index);
            }
            return RoleDigests(stored);
        }
        // Only the initial/reused launch flag is session state. Old accepted orders
        // may have sealed either bit. Compare their exact digest without mutating
        // the role or dropping any other field, including physical identities.
        internal static IEnumerable<string> RoleDigests(JObject stored)
        {
            const string flag="Aura.Core.StartReused";
            var marks=stored.GetValue("SpecialVarMap",StringComparison.OrdinalIgnoreCase) as JObject;
            bool known=marks?[flag]?.Type==JTokenType.String&&(string?)marks[flag] is "0" or "1";
            if(known)marks!.Remove(flag);
            yield return OpeningOrder.Hash(Canonical(stored));
            if(!known)yield break;
            marks![flag]="0";yield return OpeningOrder.Hash(Canonical(stored));
            marks[flag]="1";yield return OpeningOrder.Hash(Canonical(stored));
        }
        internal static JToken Canonical(JToken token)
        {
            if(token is JObject obj)return new JObject(obj.Properties().OrderBy(p=>p.Name,StringComparer.Ordinal).Select(p=>new JProperty(p.Name,Canonical(p.Value))));
            if(token is JArray array)return new JArray(array.Select(Canonical));
            return token.DeepClone();
        }
        internal IEnumerable<OpeningOrigin> Origins()=>Names.Select((n,i)=>new OpeningOrigin(n,OriginValues[i],Caps[i]));
        internal string Revision(string save,string mode,string player,long rules)=>OpeningOrder.Hash(new object[]{save,mode,player,rules,this});
    }
    internal static class RoleDigestComparison
    {
        internal static string Match(this IEnumerable<string> candidates,string? expected)
        {
            using var hashes=candidates.GetEnumerator();
            if(!hashes.MoveNext())throw new InvalidOperationException("缺少原生角色摘要。");
            string current=hashes.Current;
            if(expected!=null&&current!=expected)
                while(hashes.MoveNext())if(hashes.Current==expected)return expected;
            return current;
        }
    }
    internal sealed class OpeningDraft
    {
        public string Save="",Mode="",Revision="",Intent="";
        public string[] Packs=Array.Empty<string>(),Cards=Array.Empty<string>(),Blessings=Array.Empty<string>();
        public int[] OriginAdds=Array.Empty<int>();
        internal static OpeningDraft From(OpeningForm form,OpeningSelection selection,string intent)=>new OpeningDraft{
            Save=form.Save,Mode=form.Mode,Revision=form.Revision,Intent=intent,Packs=form.Packs.ToArray(),Cards=selection.Cards.ToArray(),Blessings=selection.Blessings.ToArray(),
            OriginAdds=OpeningBaseline.Names.Select(n=>selection.OriginAdds.TryGetValue(n,out int value)?value:0).ToArray()};
    }
    internal sealed class OpeningOrder
    {
        public string Save="",Mode="",Player="",Intent="",Signature="",Actual="",OriginalRevision="";
        public string? OperationSuffix;
        public string[] OriginalPacks=Array.Empty<string>();
        public SortedDictionary<string,string> Sources=new SortedDictionary<string,string>(StringComparer.Ordinal);
        public OpeningBaseline Before=new OpeningBaseline();
        public OpeningAsset[] Cards=Array.Empty<OpeningAsset>(),Blessings=Array.Empty<OpeningAsset>();
        public int[] OriginAdds=Array.Empty<int>();
        public bool ReplaceDeck,Committed;
        internal static string Hash(object value)=>AtomicFileStore.Key(JsonConvert.SerializeObject(value,Formatting.None));
        internal static OpeningOrder Authorize(OpeningDraft draft,string player,OpeningBaseline before,OpeningPreparation rules,Func<DataType,string,string> source)
        {
            string sig=Hash(draft);
            OpeningAsset[] Assets(string[] ids,string kind)=>ids.Select((id,i)=>new OpeningAsset{Definition=id,
                Instance=new Guid(Hash(new object[]{draft.Save,draft.Mode,player,sig,kind,i}).Substring(0,32)).ToString()}).ToArray();
            var sources=new SortedDictionary<string,string>(StringComparer.Ordinal);
            foreach(string card in draft.Cards.Distinct(StringComparer.Ordinal))sources["Card/"+card]=source(DataType.Card,card);
            var needed=new HashSet<string>(draft.Blessings,StringComparer.Ordinal);
            // Any selected OwnScript can cross a native threshold, including in a descendant script.
            if(draft.OriginAdds.Any(delta=>delta>0)||draft.Blessings.Length>0)
                foreach(int number in Enumerable.Range(101,16))needed.Add("blessing_"+number);
            foreach(string bless in needed)sources["Bless/"+bless]=source(DataType.Bless,bless);
            return new OpeningOrder{Save=draft.Save,Mode=draft.Mode,Player=player,Intent=draft.Intent,Signature=sig,Before=before,
                OriginalRevision=draft.Revision,OriginalPacks=draft.Packs.ToArray(),Sources=sources,
                Cards=Assets(draft.Cards,"card"),Blessings=Assets(draft.Blessings,"bless"),OriginAdds=draft.OriginAdds.ToArray(),
                ReplaceDeck=rules.DeckSize>0};
        }
        internal bool HasSources(Func<DataType,string,string> source)=>Sources.All(pair=>{
            int cut=pair.Key.IndexOf('/');return cut>0&&pair.Value==source(pair.Key.StartsWith("Card/",StringComparison.Ordinal)?DataType.Card:DataType.Bless,pair.Key.Substring(cut+1));});
        internal static string Encode(OpeningOrder row)
        {
            var body=JObject.FromObject(row);
            return new JObject{["version"]=1,["digest"]=AtomicFileStore.Key(body.ToString(Formatting.None)),["order"]=body}.ToString(Formatting.None);
        }
        internal static OpeningOrder Decode(string text,string save,string mode,string member)
        {
            var envelope=JObject.Parse(text);
            if((int?)envelope["version"]!=1||envelope["order"] is not JObject body||
                (string?)envelope["digest"]!=AtomicFileStore.Key(body.ToString(Formatting.None)))throw new FormatException("整备原单结构或摘要不符。");
            var row=body.ToObject<OpeningOrder>()??throw new FormatException("缺少整备原单。");
            if(row.Save!=save||row.Mode!=mode||row.Player!=member||string.IsNullOrEmpty(row.Intent)||row.Signature.Length!=64||
                row.OriginAdds?.Length!=4||row.Before?.OriginValues?.Length!=4||row.Before.Caps?.Length!=4||row.Cards==null||row.Blessings==null)
                throw new FormatException("整备原单的玩家、存档或字段不符。");
            return row;
        }
    }
    internal sealed class OpeningPool
    {
        internal readonly OpeningCandidate[] Cards,Blessings;
        internal readonly string[] Packs;
        private readonly bool peer;
        private readonly ExpeditionTheme[]? decks;
        private static bool Ready(GameConfigManager game,DataType type,string id)=>
            game.DataConfigCache.TryGetValue(id,out var cached)&&cached?.data!=null&&cached.Type==type&&!cached.isCompiling;
        internal static string[] Sources(IEnumerable<string> allowed,IEnumerable<string> selected,IEnumerable<string> extra)
        {
            var wanted=new HashSet<string>(selected,StringComparer.OrdinalIgnoreCase);
            wanted.UnionWith(extra);
            return allowed.Where(id=>wanted.Contains(id)&&id!=Workshop.WorkFormat.HistoryPack)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
        }
        internal static string[] PeerPacks(string[] selected,bool online,Func<string,bool> defined)
        {
            var known=selected.Where(id=>!id.StartsWith("*",StringComparison.Ordinal)&&
                (id!="cardpack_13"||online)&&defined(id));
            return Sources(known,selected,Array.Empty<string>());
        }
        internal static bool AllowedTheme(IEnumerable<ExpeditionTheme> themes,IEnumerable<string> packs,IEnumerable<string> cards)=>
            themes.Any(t=>(t.RequiredPack==null||packs.Contains(t.RequiredPack,StringComparer.OrdinalIgnoreCase))&&
                t.Cards.SequenceEqual(cards,StringComparer.Ordinal));
        internal OpeningPool(OpeningPreparation rules,string[]? submitted=null,OrdinaryStartCatalog.CandidateText? display=null,
            IReadOnlyList<ExpeditionTheme>? themes=null)
        {
            var game=Singleton<GameConfigManager>.Instance;
            var profile=Singleton<GameRuntimeData>.Instance;
            peer=submitted!=null;
            var allowed=game.AllowedRows(DataType.CardPack).Where(row=>row.TryGetValue("Id",out var id)&&
                !string.IsNullOrWhiteSpace(id)&&!id.StartsWith("*",StringComparison.Ordinal)&&(id!="cardpack_13"||GameConfigManager.ShouldEnableOnlineCardPack())&&
                (submitted!=null||!profile.IsLocked(id))).Select(row=>row["Id"]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            // A peer's selected pack list is descriptive. Never use the host's DLC entitlement
            // to strip an unused selection, or the peer's list to grant access to content.
            Packs=submitted==null?Sources(allowed,GameContentBoundary.EffectivePacks(profile),Array.Empty<string>()):
                PeerPacks(submitted,GameConfigManager.ShouldEnableOnlineCardPack(),
                    id=>game.GetTable(DataType.CardPack)?.GetOneById(id)?.GetValueOrDefault("Id")==id);
            var cardPacks=Sources(allowed,Packs,rules.AdditionalCardPacks);
            OpeningCandidate[] Collect(DataType type)
            {
                var enabled=new HashSet<string>(type==DataType.Card?cardPacks:Packs.Intersect(allowed,StringComparer.OrdinalIgnoreCase),StringComparer.OrdinalIgnoreCase);
                var rows=game.AllowedRows(type).Where(row=>enabled.Contains(game.GetPackBelong(row)));
                var items=new List<OpeningCandidate>();
                var seen=new HashSet<string>(StringComparer.Ordinal);
                foreach(var row in rows)
                {
                    if(!row.TryGetValue("Id",out var id)||string.IsNullOrWhiteSpace(id)||id.StartsWith("*",StringComparison.Ordinal)||!Ready(game,type,id)||
                        submitted==null&&profile.IsLocked(id)||!seen.Add(id))continue;
                    int tier=row.TryGetValue("Rarity",out var raw)&&int.TryParse(raw,out int value)?value:-1;
                    if(type==DataType.Card)
                    {
                        if(id.StartsWith("event_",StringComparison.OrdinalIgnoreCase)||new[]{"Type","Note"}.Any(key=>
                            row.TryGetValue(key,out var kind)&&(string.Equals(kind,"Event",StringComparison.OrdinalIgnoreCase)||kind=="事件")||
                            string.Equals(row.Localize(key),"Event",StringComparison.OrdinalIgnoreCase)))continue;
                        string[] fields={"Id","Type","Note","Tag","Action","UseScript"};
                        if(fields.Any(key=>row.TryGetValue(key,out var text)&&text!=null&&rules.ExcludedCardMarkers.Any(m=>text.IndexOf(m,StringComparison.OrdinalIgnoreCase)>=0)))continue;
                    }
                    else if(!rules.BlessingsPerTier.ContainsKey(tier)||rules.ExcludedBlessings.Contains(id,StringComparer.OrdinalIgnoreCase))continue;
                    items.Add(display?.Describe(type,row)??new OpeningCandidate(id,id,tier));
                }
                return items.OrderBy(c=>c.Name,StringComparer.Ordinal).ThenBy(c=>c.Id,StringComparer.Ordinal).ToArray();
            }
            if(themes?.Count>0&&rules.DeckSize>0)
            {
                // The preset, not the pack of each constituent card, grants access to its fixed contents.
                decks=themes.Where(t=>t.RequiredPack==null||Packs.Contains(t.RequiredPack,StringComparer.OrdinalIgnoreCase)&&
                    allowed.Contains(t.RequiredPack,StringComparer.OrdinalIgnoreCase)).ToArray();
                Cards=decks.SelectMany(t=>t.Cards).Distinct(StringComparer.Ordinal)
                    .Where(id=>Ready(game,DataType.Card,id)&&game.AllowedRow(DataType.Card,id)!=null)
                    .Select(id=>display?.Describe(DataType.Card,game.AllowedRow(DataType.Card,id)!)??new OpeningCandidate(id,id,0)).ToArray();
            }
            else Cards=Collect(DataType.Card);
            Blessings=rules.BlessingsPerTier.Count==0?Array.Empty<OpeningCandidate>():Collect(DataType.Bless);
        }
        internal Result<Unit> Validate(OpeningDraft draft,OpeningBaseline before,OpeningPreparation rules)
        {
            if(draft.Packs==null||draft.OriginAdds==null||draft.OriginAdds.Length!=4||draft.Cards==null||draft.Blessings==null)
                return AdventureModeService.No(CoreErrorCode.InvalidInput,"整备提交内容不完整。");
            if(decks!=null&&!AllowedTheme(decks,Packs,draft.Cards))
                return AdventureModeService.No(CoreErrorCode.InvalidInput,"请按本人已启用的卡包选择完整主题牌组。");
            if(peer&&(draft.Cards.Any(id=>!Cards.Any(c=>c.Id==id))||draft.Blessings.Any(id=>!Blessings.Any(c=>c.Id==id))))
                return AdventureModeService.No(CoreErrorCode.SourceUnavailable,"房主无法核对所选卡牌或祝福，请确认双方已启用对应内容，或改选双方均可用的项目。");
            if(!draft.Packs.SequenceEqual(Packs,StringComparer.Ordinal)||draft.Cards.Length!=rules.DeckSize||draft.Cards.Any(id=>!Cards.Any(c=>c.Id==id)))
                return AdventureModeService.No(CoreErrorCode.InvalidInput,"开局牌的数量、启用牌包或可用范围有变。");
            var origins=before.Origins().ToArray();
            long capacity=Math.Min(rules.OriginPoints,origins.Sum(o=>(long)o.Room));
            if(draft.OriginAdds.Any(n=>n<0)||draft.OriginAdds.Sum(n=>(long)n)!=capacity||
                origins.Where((origin,i)=>draft.OriginAdds[i]>origin.Room).Any())
                return AdventureModeService.No(CoreErrorCode.InvalidInput,"本源需要用完可分配额度，并逐项遵守当前角色的上限。");
            var tiers=Blessings.ToDictionary(b=>b.Id,b=>b.Tier,StringComparer.Ordinal);
            if(draft.Blessings.Length!=rules.BlessingsPerTier.Values.Sum()||draft.Blessings.Any(id=>id==null||!tiers.ContainsKey(id))||
                rules.BlessingsPerTier.Any(q=>draft.Blessings.Count(id=>tiers[id]==q.Key)!=q.Value))
                return AdventureModeService.No(CoreErrorCode.InvalidInput,"请按各阶层选择足量且已开放的祝福。");
            if((draft.OriginAdds.Any(n=>n>0)||draft.Blessings.Length>0)&&
                Enumerable.Range(101,16).Any(i=>!Ready(GameConfigManager.Instance,DataType.Bless,"blessing_"+i)))
                return AdventureModeService.No(CoreErrorCode.SourceUnavailable,"本源对应的超凡祝福尚未就绪，请稍后重新确认。");
            return AdventureModeService.Ok();
        }
    }
}
