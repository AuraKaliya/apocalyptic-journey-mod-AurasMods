#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;
using Aura.Core.Api.Workshop;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static Aura.Product.Tests.Checks;

namespace Aura.Product.Tests;

internal static partial class LegacyWorkshopChecks
{
    private static void Clipboard(WorkshopContext c,WorkDraft draft,byte[] fragment)
    {
        var api=(IWorkshopBlueprintEditingApi)c.Api;
        var original=Graph(draft.Content);
        var old=Encoding.UTF8.GetString(fragment);
        var copied=Take(api.CopyNodes(draft,new[]{"pick","guard"}));
        var seen=original.Nodes.Select(n=>n.Id).ToHashSet(StringComparer.Ordinal);
        foreach(var text in new[]{old,copied})
        {
            var paste=Take(api.PasteNodes(draft,text,30,-5));
            var added=paste.Graph.Nodes.Where(n=>paste.Inserted.Contains(n.Id)).ToArray();
            Check(paste.Inserted.Count==2 && paste.Inserted.All(seen.Add) && added.Length==2 &&
                  added[0].X==472 && added[0].Y==25 && added[1].X==884 && added[1].Y==25 &&
                  added[0].Group!="" && added[0].Group!="post" && added[0].Group==added[1].Group &&
                  paste.Graph.Groups.Single(g=>g.Id==added[0].Group).Collapsed==(text==old),
                  "剪贴节点与组均换新身份，保留位置偏移及各自折叠态");
            Check(paste.Graph.Edges.Count==3 && paste.Graph.Edges.Any(e=>e.From==added[0].Id && e.To==added[1].Id &&
                  e.Input=="in" && e.Output=="next") && paste.Graph.Edges.All(e=>paste.Inserted.Contains(e.From)==paste.Inserted.Contains(e.To)),
                  "剪贴内部连线只引用新节点，不跨接原入口或原组");
        }
        string withEntry=Take(api.CopyNodes(draft,new[]{"use","pick"}));
        Check(!api.PasteNodes(draft,withEntry,0,0).IsSuccess &&
              !api.PasteNodes(draft,old.Replace("\"Graph\":","\"Version\":99,\"Graph\":"),0,0).IsSuccess &&
              !api.PasteNodes(draft,old.Replace("\"SelectFromDeck\"","\"FutureAction\""),0,0).IsSuccess &&
              !api.PasteNodes(draft,old,double.NaN,0).IsSuccess && original.Nodes.Count==3 && original.Edges.Count==2 &&
              original.Groups.Single().Id=="post","拒绝重复入口、未来节点、混合版本及非数坐标，原图不变");
    }

    private static JObject LibraryRow(byte[] library,int index) => (JObject)Parse(library)["data"]!["Items"]![index]!;
    private static WorkDraft Import(WorkshopContext c,JObject row,string id)
    {
        var file=Take(c.Exchange.InspectWorkFile(Serialize(row)));
        Check(file.Rows.Count==1 && file.Rows[0].Issue=="","可识别旧版草稿 "+id+"　"+file.Rows[0].Issue);
        return Take(c.Exchange.ImportWork(file,0,id));
    }

    private static void LegacyVersions(WorkshopContext c,byte[] library,byte[] program)
    {
        var first=Import(c,Parse(program),"oldV1");
        var graph=Graph(first.Content);
        Check(graph.Nodes.Count(n=>n.TypeId=="entry.Use")==1 && graph.Nodes.Any(n=>n.TypeId=="node.PickEnemy") &&
              first.Content.ImportReview.Count>=2,"规则版按触发顺序合并并保留随机对象、异步续步的迁移提示");

        // These are explicit down-version inputs derived from the real old writer, not purported v2/v3/v4 exports.
        var old=LibraryRow(library,0);
        old["SchemaVersion"]=2;
        var pick=(JObject)old["Graph"]!["Nodes"]![1]!;
        pick["Kind"]="CaptureObject";pick["Subject"]="RandomEnemy";pick["Label"]="抽样";
        var second=Import(c,old,"oldV2");
        Check(Node(second.Content,"pick").TypeId=="node.PickEnemy" &&
              Graph(second.Content).Edges.Any(e=>e.From=="pick" && e.Output=="then" && e.To=="guard") &&
              second.Content.ImportReview.Any(t=>t.Contains("无可选目标")),"旧随机捕获转换为选择分支，原 next 指向选中后续步");

        old=LibraryRow(library,0);old["SchemaVersion"]=3;
        var g=(JObject)old["Graph"]!;
        ((JArray)g["Nodes"]!).Add(new JObject{["Id"]="ratio",["Kind"]="Value",["Version"]=1,["ValueKind"]="Read",
            ["Subject"]="Self",["Field"]="HealthPercent",["X"]=12,["Y"]=48});
        ((JArray)g["Edges"]!).Add(new JObject{["Id"]="ratioNext",["From"]="ratio",["To"]="guard",["Output"]="result",["Input"]="a"});
        var third=Graph(Import(c,old,"oldV3").Content);
        var scalar=third.Nodes.Single(n=>n.TypeId=="value.PercentPoints");
        Check(third.Edges.Any(e=>e.From=="ratio" && e.To==scalar.Id && e.Input=="a") &&
              third.Edges.Any(e=>e.From==scalar.Id && e.To=="guard" && e.Input=="a"),
            "百分比旧值经专用转换后才交给消费节点，保留原 50% 对应数值 50 的语义");

        old=LibraryRow(library,0);old["SchemaVersion"]=4;
        byte[] small=new byte[32*32];small[0]=6;small[^1]=23;
        old["Artwork"]=new JObject{["Size"]=32,["Pixels"]=Convert.ToBase64String(small),["UsePixels"]=true};
        var fourth=Import(c,old,"oldV4").Content;
        Check(Pixel(fourth,0,63,184,46,53,255) && Pixel(fourth,1,62,184,46,53,255) &&
              Pixel(fourth,2,63,0,0,0,0) && Pixel(fourth,63,0,98,169,209,255),"32 方格转 64 方格，每格铺满 2×2，顶部与底部方向一致");
        old["Artwork"]!["UsePixels"]=false;
        var inactive=Import(c,old,"oldTemplate").Content;
        Check(inactive.Art==null && inactive.InactiveCanvas?.Width==64 && inactive.GameIcon=="Icon/Card/元素升华",
            "旧模板图仍为当前来源，停用的像素画布单独保留");
        old=LibraryRow(library,0);old.Remove("Artwork");old.Remove("Retain");old.Remove("Burnout");
        var fifth=Import(c,old,"oldV5").Content;
        Check(fifth.Art?.Frames.Single().Rgba.All(n=>n==0)==true && !fifth.Retain && !fifth.Burnout,
            "第五版可缺项按旧构造器补空白画布和默认标签");
    }

    private static void BrokenRows(WorkshopContext c,byte[] library,byte[] program)
    {
        var good=LibraryRow(library,0);
        var broken=LibraryRow(library,0);broken["Id"]="badLabel";broken["SchemaVersion"]=2;
        broken["Graph"]!["Nodes"]![1]!["Kind"]="CaptureNumber";broken["Graph"]!["Nodes"]![1]!["Label"]=JValue.CreateNull();
        var badInputs=Parse(program);
        var expression=(JObject)badInputs["Rules"]![0]!["Blocks"]![0]!["Value"]!;
        expression["Kind"]="Add";expression["Inputs"]=new JArray(new JObject(),new JObject(),new JObject(),new JObject());
        var duplicate=LibraryRow(library,1);
        var rows=new JArray(broken,badInputs,duplicate,good,duplicate.DeepClone());
        var mixed=new JObject{["SchemaVersion"]=3,["Items"]=rows};
        var mixedFile=Take(c.Exchange.InspectWorkFile(Serialize(mixed)));
        Check(mixedFile.Rows.Count==5 && mixedFile.Rows.Select(r=>r.Issue=="").SequenceEqual(new[]{false,false,false,true,false}) &&
              mixedFile.Rows[2].Issue.Contains("ID") && mixedFile.Rows[4].Issue.Contains("ID"),
              "坏标签、越界表达式与重复 ID 逐行隔离，健康项保留原槽次序");
        Check(!c.Exchange.ImportWork(mixedFile,2,"rejected").IsSuccess &&
              Take(c.Exchange.ImportWork(mixedFile,3,"healthy")).Content.Name=="纸鸢的来信",
              "重读相同文件只解选中行，仍遵守首读的重复身份拒绝");
        var invalid=good.ToString(Formatting.None).Replace("\"Cost\":1,","\"Cost\":1 2,");
        var partlyBroken="{\"SchemaVersion\":3,\"Items\":["+invalid+","+duplicate.ToString(Formatting.None)+"]}";
        var review=Take(c.Exchange.InspectWorkFile(Encoding.UTF8.GetBytes(partlyBroken)));
        Check(review.Rows.Count==2 && review.Rows[0].Issue.Length>0 && review.Rows[1].Issue=="",
            "缩进读取不能拼成另一个整数，非法空格不影响后续健康项");
        var capacity=new JArray(Enumerable.Repeat(0,128));
        capacity[0]=good.DeepClone();
        capacity[127]=duplicate.DeepClone();
        var full=new JObject{["SchemaVersion"]=3,["Items"]=capacity};
        var atLimit=Take(c.Exchange.InspectWorkFile(Serialize(full)));
        Check(atLimit.Rows.Count==128 && atLimit.Rows[0].Issue=="" && atLimit.Rows[127].Issue=="",
              "原库 128 项以内的首尾健康作品均可读");
        var extra=LibraryRow(library,0);
        extra["Id"]="oneTooMany";
        capacity.Add(extra);
        var oversized=Take(c.Exchange.InspectWorkFile(Serialize(full)));
        Check(oversized.Rows.Count==1 && oversized.Rows[0].Issue.Contains("超过 128 项") &&
              !c.Exchange.ImportWork(oversized,0,"overLimit").IsSuccess,"超过原库容量时整库拒绝并禁止导入首项");
        var unknown=LibraryRow(library,0);unknown["SchemaVersion"]=6;
        var unsupported=Take(c.Exchange.InspectWorkFile(Serialize(unknown)));
        Check(unsupported.Rows.Single().Issue.Length!=0 && !c.Exchange.ImportWork(unsupported,0,"future").IsSuccess &&
              File.ReadAllBytes(Take(c.Exchange.ExportOriginal(unsupported))).SequenceEqual(Serialize(unknown)),
              "不支持的原件能导出原字节，不产生草稿");
    }
}
