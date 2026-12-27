using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Content.Catalog
{
    internal sealed partial class ContentCatalog
    {
        // The live catalog has already attributed exact package rows, including ambiguous prefixes.
        internal IReadOnlyDictionary<string,Hosting.Modules.PublishedFile>? TacticalFiles(string id)=>
            packages.TryGetValue(id,out var package)?package.Files:null;
        internal IEnumerable<(string,string,string,string,string,string)> TacticalRows()
        {
            var game=GameConfigManager.Instance;if(game==null)yield break;
            foreach(var pair in rows)
            {
                var (kind,id)=pair.Key;
                var type=kind switch
                {
                    ContentKind.Card=>DataType.Card,ContentKind.Buff=>DataType.Buff,ContentKind.Career=>DataType.Career,
                    ContentKind.Relic=>DataType.Relic,ContentKind.Blessing=>DataType.Bless,ContentKind.Enemy=>DataType.Enemy,
                    ContentKind.EnemyIntent=>DataType.EnemyCard,ContentKind.Enchantment=>DataType.EnchTag,_=>(DataType?)null
                };
                if(!type.HasValue||!CurrentEntry(pair.Value)||pair.Value.Source==ContentSource.Unknown||game.AllowedRow(type.Value,id) is not {} row)continue;
                string name=row.Localize("Name");
                if(string.IsNullOrWhiteSpace(name))continue;
                var provider=pair.Value.Source==ContentSource.Game?"Game":pair.Value.Id.Provider.Value;
                var detail=provider=="Game"||!row.ContainsKey("Description")?"":Combat.Tactics.VisibleKnowledge.Plain(row.Localize("Description"),_=>"状态",null);
                yield return (provider,pair.Value.PackageVersion?.ToString()??"1.0.0",
                    kind==ContentKind.EnemyIntent?"EnemyCard":kind==ContentKind.Enchantment?"EnchTag":kind.ToString(),id,name,detail);
            }
        }
        internal bool OwnsDefinition(string provider,string id,ContentKind kind)=>
            rows.TryGetValue((kind,id),out var row)&&CurrentEntry(row)&&
            row.Id.Provider.Value==provider&&row.Source is not (ContentSource.Game or ContentSource.Unknown or ContentSource.Workshop);

        // A career rule may group a card pack without introducing a playable career.
        internal bool AllowsCareerGroup(string provider,string id)=>!rows.ContainsKey((ContentKind.Career,id))||
            OwnsDefinition(provider,id,ContentKind.Career);
        internal bool OwnsCombatRow(string provider,string id,bool status)=>
            OwnsDefinition(provider,id,status?ContentKind.Buff:ContentKind.Card);

        internal bool OwnsTactical(string provider,string id,bool career)
        {
            bool Owns(ContentKind kind)=>rows.TryGetValue((kind,id),out var row)&&CurrentEntry(row)&&row.Id.Provider.Value==provider&&
                row.Source!=ContentSource.Game&&row.Source!=ContentSource.Unknown;
            return career?Owns(ContentKind.Career):Owns(ContentKind.Card)||Owns(ContentKind.Buff);
        }

        internal string TacticalProvider(DataType type,string id)
        {
            var kind=type switch{DataType.Buff=>ContentKind.Buff,DataType.Relic=>ContentKind.Relic,_=>ContentKind.Card};
            return rows.TryGetValue((kind,id),out var row)?row.Id.Provider.Value:"";
        }
        internal string TacticalSource(DataType type,string id)
        {
            string provider=TacticalProvider(type,id);
            if(provider!=null&&packages.TryGetValue(provider,out var package))return provider+" "+package.Version;
            return "当前游戏表 "+Aura.Core.Hosting.ReviewedHost.RecordBuild;
        }

        internal string OpeningProvider(DataType type,string id)
        {
            var kind=type switch {DataType.Card=>ContentKind.Card,DataType.Relic=>ContentKind.Relic,
                DataType.Partner=>ContentKind.Partner,DataType.Bless=>ContentKind.Blessing,_=>ContentKind.Career};
            if(rows.TryGetValue((kind,id),out var row))return row.Id.Provider.Value;
            return packages.Keys.FirstOrDefault(p=>id.StartsWith(p+"_",StringComparison.Ordinal))??"";
        }

        internal string OpeningSource(DataType type,string id)
        {
            var row=Singleton<GameConfigManager>.Instance?.AllowedRow(type,id)??
                throw new InvalidOperationException("开局所需的原生表行不可用　"+id);
            var fields=row.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>new[]{p.Key,p.Value}).ToArray();
            var result=new List<string>{typeof(ScriptExecutor).Module.ModuleVersionId.ToString("N"),type.ToString(),id,JsonConvert.SerializeObject(fields)};
            // An override can attach a script from a second registered package. Freeze both its owners and referenced runtime implementations.
            var providers=new HashSet<string>(StringComparer.Ordinal);
            var kind=type switch {DataType.Relic=>ContentKind.Relic,DataType.Card=>ContentKind.Card,DataType.Buff=>ContentKind.Buff,
                DataType.EnemyCard=>ContentKind.EnemyIntent,_=>ContentKind.Blessing};
            if(rows.TryGetValue((kind,id),out var entry))
            {providers.Add(entry.Id.Provider.Value);foreach(string owner in entry.Owners.Values)providers.Add(owner);}
            foreach(var package in packages.Values.OrderBy(p=>p.Provider,StringComparer.Ordinal))
            {
                if(!providers.Contains(package.Provider)&&!id.StartsWith(package.Provider+"_",StringComparison.OrdinalIgnoreCase)&&
                    !row.Values.Any(v=>v?.IndexOf("CS."+package.Provider+".",StringComparison.Ordinal)>=0))continue;
                result.Add(package.Provider);result.Add(package.Version.ToString());
                result.AddRange(package.Files.Where(p=>p.Key.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)).OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+p.Value.Digest));
            }
            if(row.Values.Any(v=>v?.IndexOf("CS.Aura.Core.",StringComparison.Ordinal)>=0))result.Add(typeof(ContentCatalog).Module.ModuleVersionId.ToString("N"));
            return AtomicFileStore.Key(JsonConvert.SerializeObject(result));
        }
    }
}
