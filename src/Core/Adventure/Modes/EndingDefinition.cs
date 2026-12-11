using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes
{
    internal static class EndingDefinition
    {
        internal static string[]? Pages(RouteDialogue route)
        {
            if(route==null||string.IsNullOrEmpty(route.First)||string.IsNullOrEmpty(route.Last))return null;
            int left=route.First.LastIndexOf('_'),right=route.Last.LastIndexOf('_');
            if(left<0||left!=right||string.CompareOrdinal(route.First,0,route.Last,0,left+1)!=0||
                !int.TryParse(route.First.Substring(left+1),NumberStyles.None,CultureInfo.InvariantCulture,out int first)||
                !int.TryParse(route.Last.Substring(right+1),NumberStyles.None,CultureInfo.InvariantCulture,out int last)||
                first<1||last<first||(long)last-first>=128)return null;
            string head=route.First.Substring(0,left+1);
            var pages=Enumerable.Range(first,last-first+1).Select(n=>head+n.ToString(CultureInfo.InvariantCulture)).ToArray();
            return pages[0]==route.First&&pages[pages.Length-1]==route.Last?pages:null;
        }
        internal static string Signature(ModePlan plan,string package)
        {
            var route=plan.Spec.Route!;var end=route.Finale!;
            var data=Singleton<GameConfigManager>.Instance;
            var definitions=new SortedDictionary<string,SortedDictionary<string,string>>(StringComparer.Ordinal);
            void Add(DataType type,string id)
            {
                var row=data?.GetTable(type)?.GetOneById(id)??throw new InvalidOperationException("The original ending definition is unavailable: "+id);
                definitions[type+"/"+id]=new SortedDictionary<string,string>(row,StringComparer.Ordinal);
            }
            Add(DataType.Card,end.RequiredCard);
            foreach(var slot in route.Nodes.Where(n=>n.Content==end.MainLevel||n.Content==end.HiddenLevel)){Add(DataType.Map,slot.Map);Add(DataType.Level,slot.Content);}
            foreach(var line in new[]{end.StandardEnding,end.HiddenPrelude,end.HiddenEnding})
                foreach(var id in Pages(line)??throw new InvalidOperationException("Invalid native dialogue boundaries."))Add(DataType.Dialogue,id);
            foreach(var boss in route.Encounters){Add(DataType.Enemy,boss.Enemy);Add(DataType.Buff,boss.Trait);foreach(var action in boss.Actions)Add(DataType.EnemyCard,action.Card);}
            var mode=AdventureModeService.GameplayFields(Newtonsoft.Json.Linq.JObject.FromObject(plan.Spec));
            return AtomicFileStore.Key(JsonConvert.SerializeObject(new { Package=package,Mode=mode,Definitions=definitions },Formatting.None));
        }
    }
}
