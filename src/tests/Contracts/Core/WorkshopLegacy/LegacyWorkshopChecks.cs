#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop.LegacyEditor;
using Aura.Foundation.Storage;
using AuraTools.Presentation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static Aura.Product.Tests.Checks;

namespace Aura.Product.Tests;

internal static partial class LegacyWorkshopChecks
{
    private static readonly string Fixtures = Path.Combine(Directory.GetCurrentDirectory(),"src","tests","Fixtures","WorkshopLegacy");
    private static string Source(string name) => Path.Combine(Fixtures,name+".json");
    private static byte[] Original(string name,string digest)
    {
        var bytes=File.ReadAllBytes(Source(name));
        Check(AtomicFileStore.Digest(bytes).Equals(digest,StringComparison.OrdinalIgnoreCase),"旧写器原件摘要 "+name);
        return bytes;
    }
    private static JObject Parse(byte[] data) => (JObject)LegacyEditorJson.Parse(Encoding.UTF8.GetString(data),80);
    private static byte[] Serialize(JToken value) => Encoding.UTF8.GetBytes(value.ToString(Formatting.None));
    private static WorkBlueprint Graph(WorkContent content) => content.Blueprint ?? throw new InvalidDataException("旧节点图丢失。");
    private static WorkBlueprintNode Node(WorkContent content,string id) => Graph(content).Nodes.Single(n=>n.Id==id);
    private static bool Pixel(WorkContent content,int x,int y,params byte[] rgba)
    {
        var art=content.Art ?? throw new InvalidDataException("旧卡面丢失。");
        return art.Width==64 && art.Height==64 && art.Frames.Single().Rgba.Skip(4*(y*64+x)).Take(4).SequenceEqual(rgba);
    }

    internal static void Run(string root)
    {
        // Original writes are isolated from the new reader. No current save file or game instance is consulted.
        var library=Original("CustomCardLibrary","7EAF0D282AD1FCD71567582B4E78CE1248F4427E3066890DAC647463FD305496");
        var editor=Original("CustomCardEditor","6AB1BED0499D0C25DD1309AF0D2E0EECEDCE437BBA5450F0E214CF45E391B6FA");
        var fragment=Original("CardFragment","8C8F1C98317ACEA9810A768C196487BEC739C5C3F2923393A08A8B029A2EB77C");
        var program=Original("LegacyRules.v1","B6F9D7CF45FB56FAB14B726E8AB60F691F07183CB1DDBF5E9C58AC23CCD3D61C");
        WorkImportFile selection;
        using(var first=new WorkshopContext(root))
        {
            selection=ImportedLibrary(first,library,fragment);
            LegacyVersions(first,library,program);
            BrokenRows(first,library,program);
            BrokenEditors(first,editor,root);
            StartHistory(first,editor,library);
        }
        using(var second=new WorkshopContext(root,"B"))
        {
            Check(!second.Exchange.ImportWork(selection,0,"stale").IsSuccess && !second.Exchange.ExportOriginal(selection).IsSuccess,
                "切换作者后不能沿用原文件选择票据");
            Check(Take(second.History.ResumeLastEditor(WorkKind.Card))==null && Take(second.Api.ListDrafts(WorkKind.Card)).Count==0,
                "新作者看不到前一作者的旧库、历史和正在编辑的工作区");
        }
        using(var resumed=new WorkshopContext(root))
        {
            var draft=Take(resumed.Api.OpenDraft(WorkKind.Card,"imported"));
            Check(draft.HasImportOriginal && draft.Content.Name=="改过的来信" &&
                File.ReadAllBytes(Take(resumed.Exchange.ExportImportedOriginal(draft))).SequenceEqual(library),
                "重开后草稿保留编辑，完整旧库沿最初的字节和来源重新导出");
            ResumeHistory(resumed);
        }
        using(var last=new WorkshopContext(root))
        {
            var active=Resume(last);
            Check(active.Draft.LocalId=="restored" && !active.Dirty && !active.CanRedo && active.Draft.Content.Cost==4 &&
                Take(last.Api.OpenDraft(WorkKind.Card,"restored")).Content.Cost==4,"另存分支及已清除的重做栈跨会话保持");
            Take(last.History.DiscardEditor(active));
            Check(Take(last.History.ResumeLastEditor(WorkKind.Card))==null && Take(last.Api.OpenDraft(WorkKind.Card,"restored")).Content.Cost==4,
                "放弃仅关闭编辑工作区，保留正式草稿");
        }
    }

    private static WorkImportFile ImportedLibrary(WorkshopContext c,byte[] library,byte[] fragment)
    {
        var file=Take(c.Exchange.InspectWorkFile(library));
        Check(file.Rows.Select(row=>row.SuggestedId).SequenceEqual(new[]{"amber_pick","empty_branch"}) &&
              file.Rows.All(row=>row.Issue.Length==0),"旧库原槽次序、选牌后继续、随机及无目标分支均可读取");
        Check(File.ReadAllBytes(Take(c.Exchange.ExportOriginal(file))).SequenceEqual(library),"选择阶段能原样导出完整旧库");
        var draft=Take(c.Exchange.ImportWork(file,0,"imported"));
        Check(draft.HasImportOriginal && draft.Content.Cost==1 && !Graph(draft.Content).Targeted &&
              draft.Content.Description.Contains("抽牌堆") && draft.Content.Description.Contains("护盾") &&
              Node(draft.Content,"pick").TypeId=="effect.SelectFromDeck" && Node(draft.Content,"guard").Numbers["a"].Value==3 &&
              Pixel(draft.Content,0,63,184,46,53,255),"旧模板 8 还原实牌选择、后续 3 盾、卡面说明和左下红色像素");
        Check(Take(c.Api.ValidateDraft(draft)).Count==0,"旧选牌模板通过现行蓝图编译");
        var proof=Take(c.Api.PreviewCard(draft,null,null,Array.Empty<string>()));
        var snapshot=proof.Snapshot;
        Check(proof.FirstGap==null && snapshot.Power==2 && snapshot.Units.Single(u=>u.InstanceId=="author").Shield==3 &&
              snapshot.DiscardCount==1,"原抽牌堆为空时无需选择，正常扣 1 费、获得 3 盾并归弃");
        var occupied=new BattleSnapshot(snapshot.Battle,snapshot.Player,snapshot.Revision,snapshot.ActorUnitId,true,3,1,0,
            snapshot.Hand,snapshot.Units,snapshot.Boundary);
        var wait=Take(c.Api.PreviewCard(draft,occupied,null,Array.Empty<string>()));
        Check(wait.FirstGap?.Operation=="pick" && wait.Snapshot.DrawCount==1 && wait.Snapshot.Hand.Count==0 &&
              wait.Snapshot.DiscardCount==0 && wait.Snapshot.Units.Single(u=>u.InstanceId=="author").Shield==3,
              "有原牌时停在本人选牌节点，不虚构选择、额外护盾或归弃");
        Clipboard(c,draft,fragment);
        draft.Content.Name="改过的来信";
        draft=Take(c.Api.SaveDraft(draft));
        var same=Take(c.Exchange.ImportWork(file,0,"imported"));
        Check(same.Revision.Equals(draft.Revision) && same.Content.Name==draft.Content.Name &&
              !c.Exchange.ImportWork(file,1,"imported").IsSuccess,"同源重导打开已编辑版本，异槽同名不覆盖");
        var random=Take(c.Exchange.ImportWork(file,1,"randomBranch"));
        var requires=Take(c.Api.PreviewCard(random,null,null,Array.Empty<string>()));
        var used=Take(c.Api.PreviewCard(random,null,null,new[]{"target"}));
        var enemy=used.Snapshot.Units.Single(u=>u.InstanceId=="target");
        Check(requires.FirstGap?.Operation=="sample" && used.FirstGap==null && used.UsedRandomInputs.SequenceEqual(new[]{"target"}) &&
              enemy.Shield==0 && enemy.Health==8,"原模板 10 缺随机事实时停下，给定目标后 6 点伤害先消掉 2 盾再扣 4 血");
        var noEnemy=new BattleSnapshot(snapshot.Battle,snapshot.Player,snapshot.Revision,snapshot.ActorUnitId,true,3,0,0,snapshot.Hand,
            snapshot.Units.Where(u=>u.InstanceId!="target"),snapshot.Boundary);
        var fallback=Take(c.Api.PreviewCard(random,noEnemy,null,Array.Empty<string>()));
        Check(fallback.FirstGap==null && fallback.UsedRandomInputs.Count==0 &&
              fallback.Snapshot.Units.Single(u=>u.InstanceId=="author").Shield==6,"无候选时不消耗抽样，走空分支再加 3 盾");
        return file;
    }
}
