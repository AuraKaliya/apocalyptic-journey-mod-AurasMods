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
        internal string OpeningSource(DataType type,string id)
        {
            var row=Singleton<GameConfigManager>.Instance?.GetTable(type)?.GetOneById(id)??
                throw new InvalidOperationException("开局所需的原生表行不可用　"+id);
            var fields=row.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>new[]{p.Key,p.Value}).ToArray();
            var result=new List<string>{typeof(ScriptExecutor).Module.ModuleVersionId.ToString("N"),type.ToString(),id,JsonConvert.SerializeObject(fields)};
            // An override can attach a script from a second registered package. Freeze both its owners and referenced runtime implementations.
            var providers=new HashSet<string>(StringComparer.Ordinal);
            if(rows.TryGetValue((type==DataType.Relic?ContentKind.Relic:type==DataType.Card?ContentKind.Card:type==DataType.Buff?ContentKind.Buff:ContentKind.Blessing,id),out var entry))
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
