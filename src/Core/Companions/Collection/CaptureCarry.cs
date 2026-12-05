using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions.Collection
{
    internal sealed partial class CaptureCollectionFile
    {
        internal static bool MatchesForm(JObject f,string species,string variant,string original)=>
            (string?)f["definition"]==species&&(string?)f["variant"]==variant&&(string?)f["unit"]==original&&
            Named((string?)f["source"])&&Named(species)&&Named(variant)&&Named(original)&&
            new[]{"name","description","animation"}.All(k=>f[k]?.Type==JTokenType.String)&&
            new[]{"hp","attack","defense","rarity"}.All(k=>f[k]?.Type==JTokenType.Integer&&(long)f[k]!>=int.MinValue&&(long)f[k]!<=int.MaxValue)&&
            f["cards"] is JArray cards&&cards.Count<=512&&cards.All(v=>v.Type==JTokenType.String&&Named((string?)v));
        internal static CapturedForm PublicForm(JObject f)=>new CapturedForm((string)f["source"]!,(string)f["definition"]!,(string)f["variant"]!,
            (string)f["unit"]!,(string)f["name"]!,(string)f["description"]!,(string)f["animation"]!,(int)f["hp"]!,(int)f["attack"]!,
            (int)f["defense"]!,(int)f["rarity"]!,((JArray)f["cards"]!).Values<string>().Select(s=>s!));
        private static void ValidateCarry(JObject body,JObject individuals)
        {
            foreach(var p in individuals.Properties())
            {
                if(p.Value["originalForm"]!=null&&(p.Value["originalForm"] is not JObject f||
                    !MatchesForm(f,(string)p.Value["species"]!,(string?)f["variant"]??"",(string?)f["unit"]??"")))throw new InvalidDataException("收藏中的原敌形态凭据损坏。");
                if(p.Value["originalCarrySlot"] is JToken slot&&(slot.Type!=JTokenType.Integer||(long)slot<0||(long)slot>=128))
                    throw new InvalidDataException("首次携带位置无效。");
            }
            if(body["carry"]==null)return;
            if(body["carry"] is not JObject carry||carry["capacity"]?.Type!=JTokenType.Integer||(long)carry["capacity"]!<1||(long)carry["capacity"]!>128||
                carry["default"] is not JArray standard||carry["adventures"] is not JObject saves)throw new InvalidDataException("携带队的容量或原存档结构无效。");
            int cap=(int)carry["capacity"]!;
            void Check(JArray slots)
            {
                if(slots.Count!=cap)throw new InvalidDataException("携带队的原槽数不同。");
                var seen=new HashSet<string>(StringComparer.Ordinal);
                foreach(var cell in slots)
                {
                    if(cell.Type==JTokenType.Null)continue;
                    if(cell.Type!=JTokenType.String||!Named((string?)cell)||!seen.Add((string)cell!)||individuals[(string)cell!]==null)
                        throw new InvalidDataException("携带队中存在重复、损坏或不属于本人的个体。");
                }
            }
            Check(standard);
            foreach(var save in saves.Properties())
                if(!CaptureLedger.DigestId(save.Name)||save.Value is not JArray slots)throw new InvalidDataException("携带队缺少原局身份。");else Check(slots);
        }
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
        internal static string? Selected(Development doc,int capacity,string save)
        {if(capacity>0)Roster(doc.Body,capacity,save);return (string?)doc.Party[save];}
        internal static bool CanDeploy(Development doc,int capacity,string save,string individual)
            =>capacity<=0||Roster(doc.Body,capacity,save).Values<string>().Contains(individual,StringComparer.Ordinal);
        private static int? Add(JArray slots,string individual)
        {
            for(int i=0;i<slots.Count;i++)if((string?)slots[i]==individual)return i;
            for(int i=0;i<slots.Count;i++)if(slots[i]!.Type==JTokenType.Null){slots[i]=individual;return i;}
            return null;
        }
        private static void StampCapture(JObject body,JObject individual,CaptureOrder order,CaptureFileState state)
        {
            if(order.OriginalForm!=null)
            {
                if(!MatchesForm(order.OriginalForm,order.Species,order.Variant,order.Native)||individual["originalForm"]!=null&&!JToken.DeepEquals(order.OriginalForm,individual["originalForm"]))
                    throw new InvalidDataException("原敌形态与同一捕获的已有记录不同。");
                individual["originalForm"]=order.OriginalForm.DeepClone();
            }
            if(state!=CaptureFileState.Owned||order.CarryCapacity==0||(bool?)individual["carryAwarded"]==true)return;
            // The original run first inherits the pre-capture default. A full run can differ from the default for a new run.
            var run=Roster(body,order.CarryCapacity,order.Save);
            int? slot=Add(run,order.Individual);
            Add(Roster(body,order.CarryCapacity,null),order.Individual);
            individual["carryAwarded"]=true;if(slot.HasValue)individual["originalCarrySlot"]=slot.Value;
        }
    }
}
