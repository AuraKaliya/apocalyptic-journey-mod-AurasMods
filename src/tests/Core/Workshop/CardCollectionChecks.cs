using System;
using System.IO;
using System.Linq;
using System.Text;
using Aura.Core.Api.Content;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop;
using static Aura.Services.Tests.Checks;

namespace Aura.Services.Tests;

internal static class CardCollectionChecks
{
    internal static void Run(string root)
    {
        PublishedResourceRef first,second;
        byte[] design,original,personal,shared;
        using(var author=new WorkshopContext(root))
        {
            var api=author.Api;var cards=(ICardCollection)api;
            var tools=(IWorkshopBlueprintApi)api;
            var draft=Take(api.OpenDraft(WorkKind.Card,"book",true));
            var c=draft.Content;c.Name="同名";c.WorkTitle="试作";c.PersonalNote="private-marker";
            c.CustomDescription="inactive-marker";c.UseCustomDescription=false;
            c.ImportReview.Add("review-marker");
            c.Art=new PixelArt{Width=1,Height=1,Frames={new PixelFrame{Rgba=new byte[4]}}};
            c.Nodes.Clear();
            var bp=c.Blueprint=new WorkBlueprint{Targeted=true};
            var start=Take(tools.CreateNode("entry.Use","start"));
            var hit=Take(tools.CreateNode("effect.Damage","hit"));
            hit.Numbers["a"]=new WorkOperand{Filled=true,Value=6};
            var note=Take(tools.CreateNode("node.Note","comment"));note.Label="annotation-marker";
            var unused=Take(tools.CreateNode("effect.Shield","unused"));
            unused.Numbers["a"]=new WorkOperand{Filled=true,Value=4};
            bp.Nodes.AddRange(new[]{start,hit,note,unused});
            bp.Edges.Add(new WorkEdge{From="start",To="hit",Waypoints={new WorkWaypoint{X=310,Y=312}}});
            var saved=Take(api.SaveDraft(draft));
            Take(cards.SetFavorite(saved,true));
            var row=Take(api.ListDrafts(WorkKind.Card)).Single();
            Check(row.Title==c.WorkTitle&&row.Favorite&&row.CreatedUtc>0&&row.SavedUtc>=row.CreatedUtc,"作品独立标题、时间和收藏");
            design=File.ReadAllBytes(Take(author.Exchange.ExportDraft(saved)));
            string portable=Encoding.UTF8.GetString(design);
            Check(portable.Contains("annotation-marker")&&!portable.Contains("review-marker")&&!portable.Contains("private-marker")&&!portable.Contains("inactive-marker"),"设计稿只携带可编辑信息");
            var a=Take(cards.PublishCard(saved,new Version(1,0,0),new CardPublication(notes:"first")));
            first=a.Reference;
            string Pack(WorkRelease edition)=>Take(author.Content.ResolveNative(ContentKind.Card,edition.NativeCardId!,author.Runtime)).Effective["PackBelong"];
            var frozen=Encoding.UTF8.GetString(Take(author.Resources.ReadPublished(first,author.Runtime)));
            Check(Pack(a)==WorkFormat.HistoryPack&&Take(api.ListAvailable(WorkKind.Card)).Count==1&&!frozen.Contains("marker")&&
                !frozen.Contains("unused")&&!frozen.Contains("waypoints")&&Take(api.ReadRelease(first)).Content.Blueprint!.Nodes.Count==2,
                "默认共享不进奖励池，剔除无关节点与编辑数据");
            original=File.ReadAllBytes(Take(author.Exchange.ExportRelease(first)));
            Check(!cards.PublishCard(saved,new Version(1,0,0),new CardPublication(inPool:true)).IsSuccess,"同版本不能偷偷修改发布范围");
            var b=Take(cards.PublishCard(saved,new Version(1,0,1),new CardPublication(CardPermission.Personal,true)));
            second=b.Reference;
            Check(Pack(b)=="cardpack_1"&&Pack(a)==WorkFormat.HistoryPack&&!cards.SetPublishing(first,false).IsSuccess,"只有最新发布版可停止，指定新版加入卡池");
            Check(author.InTacticalCatalog(b.NativeCardId!)&&!author.InTacticalCatalog(a.NativeCardId!),
                "Only the current admitted edition may enter the tactical catalog");
            personal=File.ReadAllBytes(Take(author.Exchange.ExportRelease(second)));
            Take(cards.SetPublishing(second,false));
            Check(!author.InTacticalCatalog(b.NativeCardId!)&&Pack(b)==WorkFormat.HistoryPack&&Take(api.ListAvailable(WorkKind.Card)).Count==0&&Take(api.ReadRelease(first)).Policy.Notes=="first","停止后撤出候选，旧版仍可读");
        }
        using(var author=new WorkshopContext(root))
        {
            var cards=(ICardCollection)author.Api;
            Check(Take(cards.Editions()).All(e=>e.Stopped)&&Take(author.Api.ListAvailable(WorkKind.Card)).Count==0,"停止发布跨重开生效");
            Take(cards.SetPublishing(second,true));
            var saved=Take(author.Api.OpenDraft(WorkKind.Card,"book"));
            var v=Take(cards.PublishCard(saved,new Version(1,1,0),new CardPublication(CardPermission.Share)));
            shared=File.ReadAllBytes(Take(author.Exchange.ExportRelease(v.Reference)));
            saved.Content.Art!.Source="Dlc";saved.Content.Art.Frames[0].Rgba[0]=22;
            saved=Take(author.Api.SaveDraft(saved));
            Check(!author.Exchange.ExportDraft(saved).IsSuccess&&!author.Api.PublishDraft(saved,new Version(2,0,0)).IsSuccess&&
                !File.ReadAllText(Take(cards.ExportWithoutArt(saved))).Contains("\"art\""),"受限素材改一像素仍不得分享，可移除卡面导出");
        }
        using(var guest=new WorkshopContext(root,"B"))
        {
            var cards=(ICardCollection)guest.Api;
            var incoming=Take(guest.Exchange.InspectWorkFile(design));
            var view=Take(cards.InspectCard(incoming,0));
            Check(!guest.Api.SaveDraft(view.Preview).IsSuccess&&!guest.History.OpenEditor(view.Preview).IsSuccess,"只读预览不能冒充作者稿");
            var opened=Take(cards.ImportCard(incoming,0));
            Check(opened.Dirty&&opened.Draft.HasImportOriginal&&Take(guest.Api.ListDrafts(WorkKind.Card)).Count==0,"浏览和导入未自动保存");
        }
        using(var guest=new WorkshopContext(root,"B"))
        {
            var cards=(ICardCollection)guest.Api;
            var before=Take(guest.History.ResumeLastEditor(WorkKind.Card))!;
            Check(before.Dirty&&File.ReadAllBytes(Take(guest.Exchange.ExportImportedOriginal(before.Draft))).SequenceEqual(design),"未保存导入可跨重开并导出原文件");
            Take(guest.History.SaveEditor(before,before.View));
            var replay=Take(cards.InspectCard(Take(guest.Exchange.InspectWorkFile(design)),0));
            Check(replay.Exact&&replay.ExistingId==before.Draft.LocalId&&!cards.SetPublishing(second,false).IsSuccess,"重复文件定位本人副本，禁止越权停止他人发布");
            var file=Take(guest.Exchange.InspectWorkFile(original));
            var restricted=Take(cards.InspectCard(file,0));
            Check(!restricted.Allowed&&restricted.Preview.Content.Blueprint!.Nodes.Count==0&&!cards.ImportCard(file,0).IsSuccess,"仅供游戏使用的原件不能导入副本");
            var local=Take(cards.ImportCard(Take(guest.Exchange.InspectWorkFile(personal)),0));
            var personalDraft=Take(guest.History.SaveEditor(local,local.View)).Draft;
            Check(!guest.Exchange.ExportDraft(personalDraft).IsSuccess&&!cards.ExportWithoutArt(personalDraft).IsSuccess&&
                !((IWorkshopBlueprintEditingApi)guest.Api).CopyNodes(personalDraft,new[]{"hit"}).IsSuccess&&
                !guest.Api.PublishDraft(personalDraft,new Version(1,0,0)).IsSuccess,"个人再创作不可再发布或用片段绕过");
            var grant=Take(cards.ImportCard(Take(guest.Exchange.InspectWorkFile(shared)),0));
            Check(guest.Exchange.ExportDraft(grant.Draft).IsSuccess,"授权可再分享的独立副本可以导出");
        }
    }
}
