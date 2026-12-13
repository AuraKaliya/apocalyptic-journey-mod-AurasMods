using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions.Collection
{
    internal sealed partial class CompanionCollectionFile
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
        private static void RecordOriginalForm(JObject individual,CaptureOrder order)
        {
            if(order.OriginalForm!=null)
            {
                if(!MatchesForm(order.OriginalForm,order.Species,order.Variant,order.Native)||individual["originalForm"]!=null&&!JToken.DeepEquals(order.OriginalForm,individual["originalForm"]))
                    throw new InvalidDataException("原敌形态与同一捕获的已有记录不同。");
                individual["originalForm"]=order.OriginalForm.DeepClone();
            }
        }
    }
}
