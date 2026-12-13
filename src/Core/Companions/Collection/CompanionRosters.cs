using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions.Collection
{
    // One shared collection transaction, with independent rules for a run and the player's defaults.
    internal static class CompanionRosters
    {
        internal static JArray Roster(JObject body,int capacity,string? save)
        {
            if(capacity<=0||capacity>128)throw new InvalidDataException("该收藏未声明可用的携带队容量。");
            if(body["carry"]==null)
                body["carry"]=new JObject{["capacity"]=capacity,["default"]=new JArray(Enumerable.Repeat<object?>(null,capacity)),["adventures"]=new JObject()};
            var carry=(JObject)body["carry"]!;
            if((int)carry["capacity"]! !=capacity)throw new InvalidDataException("原档的携带队容量与当前声明不同。");
            var standard=(JArray)carry["default"]!;
            if(save==null)return standard;
            if(!CaptureLedger.DigestId(save))throw new InvalidDataException("缺少原冒险存档身份。");
            var runs=(JObject)carry["adventures"]!;
            if(runs[save]==null)
            {
                var initial=(JArray)standard.DeepClone();
                if(body["development"]?["party"] is JObject selections&&selections.Property(save)==null&&
                    (string?)body["defaultActive"] is string first&&initial.Values<string>().Contains(first,StringComparer.Ordinal))selections[save]=first;
                if((string?)body["development"]?["party"]?[save] is string previous&&body["individuals"]?[previous] is JObject old&&((bool?)old["settled"]??true))
                    Add(initial,previous);
                runs[save]=initial;
            }
            return (JArray)runs[save]!;
        }
        internal static string? Selected(CompanionCollectionFile.Development doc,int capacity,string save)
        {if(capacity>0)Roster(doc.Body,capacity,save);return (string?)doc.Party[save];}
        internal static bool CanDeploy(CompanionCollectionFile.Development doc,int capacity,string save,string individual)
            =>capacity<=0||Roster(doc.Body,capacity,save).Values<string>().Contains(individual,StringComparer.Ordinal);
        private static int? Add(JArray slots,string individual)
        {
            for(int i=0;i<slots.Count;i++)if((string?)slots[i]==individual)return i;
            for(int i=0;i<slots.Count;i++)if(slots[i]!.Type==JTokenType.Null){slots[i]=individual;return i;}
            return null;
        }
        internal static void OfferRunSlot(JObject body,JObject member,string id,int capacity,string save)
        {
            if(capacity==0||(bool?)member["carryAwarded"]==true)return;
            int? slot=Add(Roster(body,capacity,save),id);
            member["carryAwarded"]=true;
            if(slot.HasValue)member["originalCarrySlot"]=slot.Value;
        }
    }
}
