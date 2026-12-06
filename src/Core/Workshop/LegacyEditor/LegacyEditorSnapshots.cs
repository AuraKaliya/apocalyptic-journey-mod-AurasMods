using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop.Graph;
using Newtonsoft.Json.Linq;
using static Aura.Core.Workshop.LegacyEditor.LegacyEditorJson;

namespace Aura.Core.Workshop.LegacyEditor;

internal sealed class LegacyEditorSnapshots
{
    private readonly JObject document;
    private static readonly string[] AttributeKeys = { "Name","Note","Cost","Rarity","Targeted","Burnout","Retain","MigrationReview" };

    internal LegacyEditorSnapshots(JObject original) { document=original; }

    internal void VerifyCurrent(JToken[] archived)
    {
        var graph=Object(document["Graph"],"当前历史缺少对应的原生节点图");
        var groups=graph["Groups"] as JArray ?? throw Bad("当前图的分组");
        var meta=new JObject {
            ["Name"]=document["Name"], ["Note"]=document["Note"]??"", ["Cost"]=document["Cost"]??1,
            ["Rarity"]=document["Rarity"]??1, ["Targeted"]=document["Targeted"]??true, ["Burnout"]=document["Burnout"]??false,
            ["Retain"]=document["Retain"]??false, ["MigrationReview"]=document["MigrationReview"]??new JArray()
        };
        var names=new JArray();
        var folded=new List<string>();
        foreach(var item in groups)
        {
            var group=Object(item,"当前分组");
            var id=String(group["Id"],100,"分组 ID");
            names.Add(new JObject { ["Id"]=id, ["Name"]=String(group["Name"],500,"分组名称") });
            if(Flag(group,"Collapsed"))folded.Add(id);
        }
        folded.Sort(StringComparer.Ordinal);
        var actual=new JToken?[] { meta,graph["Nodes"],graph["Edges"],names,new JArray(folded),document["Artwork"] };
        string[] labels={"属性","节点","连线","分组","折叠","卡面"};
        for(int i=0;i<actual.Length;i++)
            if(actual[i]==null || !JToken.DeepEquals(actual[i],archived[i]))
                throw Bad("历史的当前"+labels[i]+"与所选作品不一致");
    }

    internal WorkContent Convert(JToken[] parts)
    {
        var attributes=Object(parts[0],"历史属性");
        if(attributes.Count!=AttributeKeys.Length || AttributeKeys.Any(k=>attributes[k]==null))throw Bad("历史属性不完整");
        String(attributes["Name"],int.MaxValue,"历史名称");String(attributes["Note"],int.MaxValue,"历史说明");
        Integer(attributes["Cost"],"历史费用");Integer(attributes["Rarity"],"历史品级");
        Flag(attributes,"Targeted");Flag(attributes,"Burnout");Flag(attributes,"Retain");
        if(attributes["MigrationReview"] is not JArray notes || notes.Any(note=>note.Type!=JTokenType.String))
            throw Bad("历史迁移说明");
        if(parts[1] is not JArray nodes || nodes.Count>1024 || parts[2] is not JArray edges || edges.Count>4096 ||
            parts[3] is not JArray groups || groups.Count>128)throw Bad("历史节点、连线或分组");
        var collapsed=Strings(parts[4],128,100,"历史折叠分组");
        var folded=new HashSet<string>(collapsed,StringComparer.Ordinal);
        if(folded.Count!=collapsed.Count)throw Bad("重复的折叠分组");
        var named=new HashSet<string>(StringComparer.Ordinal);
        var restoredGroups=new JArray();
        foreach(var item in groups)
        {
            var group=Object(item,"历史分组");
            var id=String(group["Id"],100,"历史分组 ID");
            if(!named.Add(id))throw Bad("重复的历史分组 ID");
            restoredGroups.Add(new JObject {["Id"]=id,["Name"]=String(group["Name"],500,"历史组名"),["Collapsed"]=folded.Contains(id)});
        }
        if(!folded.IsSubsetOf(named))throw Bad("折叠状态引用未知分组");
        var artwork=Object(parts[5],"历史卡面");
        var restored=(JObject)document.DeepClone();
        foreach(var key in AttributeKeys)restored[key]=attributes[key]!.DeepClone();
        var graph=Object(restored["Graph"],"历史原图");
        graph["Nodes"]=nodes.DeepClone(); graph["Edges"]=edges.DeepClone(); graph["Groups"]=restoredGroups;
        restored["Artwork"]=artwork.DeepClone();
        return LegacyWorkshopBlueprint.ReadDocument(restored);
    }
}
