using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private static void ImportRoster(JObject doc,TrainingCatalog catalog,byte[] bytes,string checksum)
    {
        var data=JObject.Parse(AtomicFileStore.ReadUtf8(bytes),new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
        if(data["Instances"] is not JArray items||items.Count>4096||data["Version"]?.Type!=JTokenType.Integer||(int)data["Version"]! is <1 or >3)
            throw new InvalidDataException("不支持该本人旧使魔存档格式。");
        int version=(int)data["Version"]!;
        int Number(JObject r,string name,int def)
        {if(r[name]==null)return def;if(r[name]!.Type!=JTokenType.Integer)throw new InvalidDataException("旧使魔数值字段类型错误。");return (int)r[name]!;}
        IEnumerable<string> List(JObject r,string name)
        {
            if(r[name]==null)return Array.Empty<string>();
            if(r[name] is not JArray a||a.Any(t=>t.Type!=JTokenType.String||!TrainingCatalog.Name((string?)t)))throw new InvalidDataException("旧使魔祝福列表无法解析。");
            return a.Values<string>()!.Select(v=>v!);
        }
        var originals=new List<(FamiliarBody Body,bool Main)>();
        foreach(var token in items)
        {
            if(token is not JObject v)throw new InvalidDataException("旧使魔本体不是文档。");
            if((bool?)v["Deleted"]==true)continue;
            string raw=(string?)v["FullSpeciesId"]??(string?)v["SpeciesId"]??"";
            if(!TrainingCatalog.Name(raw))throw new InvalidDataException("旧使魔没有完整种族编号。");
            string partner=catalog.Definition(raw)?.FullSpeciesId??raw;var body=FamiliarBody.Fresh(partner,catalog);
            if(v["Name"]!=null){if(v["Name"]!.Type!=JTokenType.String)throw new InvalidDataException("旧昵称字段无效。");string name=((string)v["Name"]!).Trim();if(name.Length>0)body.Name=name;}
            body.Rebirth=Number(v,"RebirthCount",0);body.Level=Number(v,"Level",1);body.Experience=Number(v,"Experience",0);
            body.Roll=Number(v,"BlessingRollIndex",0);body.Aptitude=Number(v,"Aptitude",TrainingCatalog.Aptitude(partner,body.Rebirth));
            if(body.Aptitude==0&&(version<3||Number(v,"CreatedVersion",version)<3))body.Aptitude=TrainingCatalog.Aptitude(partner,body.Rebirth);
            var owned=List(v,"GrowthBlessingIds").ToList();var legacy=List(v,"Blessings").ToList();
            body.Growth=owned.Concat(legacy.Where(id=>catalog.Traits.TryGetValue(id,out var t)&&t.Category=="growth")).Distinct(StringComparer.Ordinal).Take(new[]{2,4,6}.Count(x=>x<=body.Level)).ToList();
            body.Final=(string?)v["FinalBlessingId"]??"";if(body.Level>=8&&body.Final=="")body.Final=legacy.FirstOrDefault(id=>catalog.Traits.TryGetValue(id,out var t)&&t.Category!="growth")??"";
            if(v["PendingBlessingChoices"] is JToken pending)
            {
                if(pending is not JArray arr||arr.Count>1)throw new InvalidDataException("旧使魔待选记录无法唯一对应。");
                if(arr.First is JObject choice)
                {body.PendingId=(string?)choice["ChoiceId"]??"";body.At=Number(choice,"Level",0);body.Options=List(choice,"BlessingIds").ToList();body.OfferSource=catalog.Signature;}
            }
            body.Validate(catalog);if(body.PendingId=="")catalog.Offer(body);
            originals.Add((body,(bool?)v["IsBody"]==true));
        }
        foreach(var group in originals.GroupBy(x=>x.Body.Partner,StringComparer.Ordinal))
        {
            var chosen=group.OrderByDescending(x=>x.Body.Level).ThenByDescending(x=>x.Body.Experience).ThenByDescending(x=>x.Body.Aptitude).ThenByDescending(x=>x.Main).First().Body;
            var current=doc["bodies"]?[chosen.Partner];if(current!=null&&!JToken.DeepEquals(current,JObject.FromObject(FamiliarBody.Fresh(chosen.Partner,catalog)))&&
                !JToken.DeepEquals(current,JObject.FromObject(chosen)))throw new InvalidDataException("本人已有不同的培养进度，保留两份原件。");
            FamiliarTrainingStore.Put(doc,chosen);
        }
        doc["legacy"]![checksum]=Convert.ToBase64String(bytes);
    }
}
