using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private WorkDraft? publishTarget;
    private CardPermission permission;
    private bool pool;
    private static string PublicName(string signature)=>string.IsNullOrWhiteSpace(signature)?"匿名":signature;
    private string signature="",notes="",releaseVersion="1.0.0";
    private Page beforePublication,beforeFiles;
    private PublishedResourceRef? selectedEdition,selectedRemote,confirmEdition;
    private static readonly string[] rights={"仅供游戏使用","允许个人再创作","允许再创作与分享"};
    private static string Purpose(bool admitted)=>admitted?"加入游戏卡池":"仅共享作品";
    private CardEdition? LastRelease()=>publishTarget==null?null:Editions().FirstOrDefault(e=>e.Reference.Id.Equals(publishTarget.Resource));
    private CardEdition? CurrentEdition()=>Editions().FirstOrDefault(e=>e.Reference.Equals(selectedEdition));
    private WorkRelease? ReadEdition(PublishedResourceRef reference)
    {
        var result=workshop.ReadRelease(reference);return result.IsSuccess?result.Value:null;
    }
    private static ViewComponent ReleaseProof(string key,WorkContent c)
    {
        var image=c.Art is {} art&&Editable(art,WorkKind.Card)?new ViewBitmap(art.Width,art.Height,art.Frames[0].Rgba):null;
        return new ViewComponent(key,new CardProof(TitleOf(c),c.Description,c.Cost,c.Rarity,c.Retain,c.Burnout,c.Blueprint?.Targeted==true,c.GameIcon,image,c.Note));
    }
    private Result<Unit> StartPublication(WorkDraft? work)
    {
        if(work==null||work.Revision.Value==0)return Message("请先保存当前作品。");
        if(work==draft&&dirty)return Message("请先保存当前修改。");
        if(work==draft&&NeedsReview(CardText()))return ReviewCopy(beforePublish:true);
        InvalidateCollection();publishTarget=work;
        var last=LastRelease();
        var v=last?.Reference.Version;
        releaseVersion=v!=null&&v.Build<int.MaxValue?new Version(v.Major,v.Minor,v.Build+1).ToString():"1.0.0";
        signature=last?.Policy.Signature??"";notes="";permission=last?.Policy.Permission??CardPermission.GameOnly;pool=last?.Policy.InPool??false;
        beforePublication=page;
        return Navigate(Page.Publication);
    }

    private ViewComponent Publication(List<ViewComponent> bottom,out string tip)
    {
        var work=publishTarget!;
        var last=LastRelease();
        var current=ProofOf("Edition/Next",work);
        ViewComponent left;
        if(last==null)
        {
            left=Stack("Initial","Sheet",new[]{44,-1,54},Head("First","本次发布"),
                Band("FirstBody","Plain",new[]{-1,-1},current,Stack("FirstInfo","Plain",new[]{65,55,160,112},
                    Label("Title/First",TitleOf(work.Content)),Hint("FirstMeta",Meta(work.Content)),Label("Effect",current.Card!.Description),
                    Hint("Flavor",work.Content.Note))),Hint("Source","将发布上次保存的设计稿。"));
        }
        else
        {
            var previous=ReadEdition(last.Reference);
            var old=previous?.Content;var next=work.Content;
            var list=new List<ViewComponent>();
            void Diff(string caption,string a,string b)
            {
                if(a==b)return;
                int i=list.Count;
                list.Add(Band("Diff/"+i,"Diff",new[]{-2,-4,42,-4},Hint("What"+i,caption),Label("Old/"+i,a),Label("Center/Arrow"+i,"→"),Label("New/"+i,b)));
            }
            if(old!=null)
            {
                Diff("牌名",old.Name,next.Name);
                Diff("费用",old.Cost+" 费",next.Cost+" 费");Diff("等阶",old.Rarity.ToString(),next.Rarity.ToString());
                Diff("牌型",old.Blueprint?.Targeted==true?"攻击":"技能",next.Blueprint?.Targeted==true?"攻击":"技能");
                var preview=((IWorkshopDescriptionApi)workshop).InspectCardText(work);
                var before=previous!.Automatic;
                string after=preview.IsSuccess?preview.Value.Automatic:"";
                if(before.Length>0&&after.Length>0)Diff("实际效果",before,after);
                if(old.Description!=before||current.Card!.Description!=after)Diff("牌面说明",old.Description,current.Card!.Description);
                string Traits(WorkContent c)=>c.Burnout?c.Retain?"焚毁、保留":"焚毁":c.Retain?"保留":"无";
                Diff("卡牌特性",Traits(old),Traits(next));
                if(old.Art?.Width!=next.Art?.Width||old.Art?.Height!=next.Art?.Height||
                    !(old.Art?.Frames.FirstOrDefault()?.Rgba??Array.Empty<byte>()).SequenceEqual(next.Art?.Frames.FirstOrDefault()?.Rgba??Array.Empty<byte>())||
                    (old.Art==null&&old.GameIcon!=next.GameIcon))Diff("卡面","原卡面","已更换");
                Diff("风味文字",old.Note,next.Note);
                Diff("发布用途",Purpose(last.Policy.InPool),Purpose(pool));
                Diff("公开署名",PublicName(last.Policy.Signature),PublicName(signature));
                Diff("再创作",rights[(int)last.Policy.Permission],rights[(int)permission]);
            }
            if(list.Count==0)list.Add(Hint("Same",old==null?"旧版原件暂不可读。":"牌面及发布设置未改变，请核对蓝图与发布说明。"));
            left=Stack("Changes","Sheet",new[]{40,38,-1,36,228},Head("Compare","版本对照"),
                Line("VersionLabels",Label("Old/Previous","上次发布 "+last.Reference.Version),Label("New/Next","待发布 "+releaseVersion)),
                Line("VersionCards",old==null?Label("Unavailable","旧版暂不可读"):ReleaseProof("Edition/Before",old),current),
                Head("Summary","本次修改"),GuiControls.List("ChangeList",list));
        }
        var check=workshop.ValidateDraft(work);
        var allowed=Cards.CheckSharing(work);
        bool valid=check.IsSuccess&&check.Value.Count==0&&((IWorkshopDescriptionApi)workshop).InspectCardText(work) is {IsSuccess:true} text&&!text.Value.NeedsReview(work.Content);
        bool canVersion=Version.TryParse(releaseVersion,out var parsed)&&parsed.Build>=0&&parsed.ToString()==releaseVersion&&(last==null||parsed>last.Reference.Version);
        var details=new List<ViewComponent>
        {
            Head("Settings","发布设置"),Label("SavedName","作品名称　　 "+WorkName(work.Content)),
            Band("VersionField","Line",new[]{110,-1,-1},Label("Number","发布版本"),BookInput("Version",releaseVersion,"完整版本号"),Hint("Last",last==null?"首次发布":"上次发布  "+last.Reference.Version)),
            Band("SignatureField","Line",new[]{110,-1,192},Label("SignatureTitle","公开署名"),BookInput("PublicSignature",signature,"公开署名，可留空"),Hint("Anonymous","可选 · 留空匿名")),
            Band("PublicNotes","Line",new[]{110,-1},Label("Public","发布说明"),GuiControls.MultilineInput("PublicNote","公开的更新说明",notes)),
            Head("Purpose","发布用途"),Line("Admission",Tab("ShareOnly",Purpose(false),!pool),Tab("InPool",Purpose(true),pool)),
            Label(pool?"Warn/Impact":"Hint/Impact",pool?"参与联机同步，也可能出现在奖励和商店中。":"参与联机同步，不进入普通奖励和商店。"),
            Head("Rights","其他玩家的权限"),
            Line("Modes",rights.Select((name,i)=>Tab("Permission/"+i,name,i==(int)permission)).ToArray()),
            Hint("Permission",permission==CardPermission.GameOnly?"其他玩家可在游戏中使用，工坊不开放复制和导出。":permission==CardPermission.Personal?"其他玩家可以创建副本，仅供个人使用。":"其他玩家可以复制、修改和分享自己的衍生作品。"),
            valid&&allowed.IsSuccess?Line("Checks",Label("New/Valid","效果与引用检查通过"),Label("New/Share","卡面允许分享")):
                Label("Warn/Blocked",!valid?"请先检查卡牌效果、手写说明和依赖。":allowed.Error.Message),
            Hint("Privacy","个人备注、编辑历史和私人注释留在本机。")
        };
        tip=!canVersion?"请填写完整且高于历史版本的版本号。":!allowed.IsSuccess?"暂时无法发布，已保存的作品不受影响。":
            pool?"新版按游戏规则进入卡池，已制作的卡牌保持原效果。":"发布后保留旧版原件，已制作的卡牌保持原效果。";
        if(!allowed.IsSuccess&&Cards.CheckSharing(work,true).IsSuccess)bottom.Add(Command("ChangeArt","更换卡面"));
        bottom.Add(Command("CancelPublish","取消"));
        bottom.Add(GuiControls.Primary("ConfirmPublish","确认发布 "+releaseVersion,valid&&allowed.IsSuccess&&canVersion&&notes.Length<=512&&signature.Length<=32));
        return Band("ReleasePage","Plain",new[]{-54,-46},left,Stack("ReleaseOptions","Sheet",
            new[]{41,39,47,47,114,38,48,43,38,48,45,60,46},details.ToArray()));
    }

    private ViewComponent VersionShelf()
    {
        var groups=Editions().GroupBy(e=>e.LocalId).Select(g=>g.First()).Where(r=>r.Name.Contains(lookup,StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r=>r.PublishedUtc).ToList();
        var selected=CurrentEdition();
        if(selected==null||!groups.Any(r=>r.LocalId==selected.LocalId))selected=groups.FirstOrDefault();
        selectedEdition=selected?.Reference;
        var list=new List<ViewComponent>();
        foreach(var row in groups)
            list.Add(Tab("Series/"+row.LocalId,row.Name+"　·　"+Editions().Count(e=>e.LocalId==row.LocalId)+" 个版本　"+(row.Stopped?"已停止":"已发布"),row.LocalId==selected?.LocalId));
        if(groups.Count==0)list.Add(Hint("Empty","还没有符合条件的发布记录。"));
        var left=Stack("Owned","Sheet",new[]{46,-1,48},GuiControls.Search("Lookup",lookup,"搜索发布作品"),GuiControls.List("MyEditions",list),Command("MyLibrary","返回我的作品"));
        if(selected==null)return Band("Publications","Plain",new[]{-3,-7},left,Label("Center/NoRelease","保存设计稿后，可发布作品。"));
        var history=Editions().Where(e=>e.LocalId==selected.LocalId).ToArray();
        var latest=history[0];
        var active=history.FirstOrDefault(e=>e.Active);
        bool current=selected==latest;
        var entries=new List<ViewComponent>();
        foreach(var entry in history)
        {
            string code=entry.Reference.Version.ToString();
            string state=entry==latest?(entry.Stopped?"已停止发布":"最新发布"):entry.Active&&entry.InRoom?"房间使用中":"历史版本";
            entries.Add(Stack("History/"+code,entry==selected?"Info":"Plain",new[]{50,32,58},
                Tab("Edition/"+code,code+"　　 "+state,entry==selected),Hint("When/"+code,When(entry.PublishedUtc)),Label("Note/"+code,entry.Policy.Notes.Length==0?"未填写发布说明":entry.Policy.Notes)));
        }
        string room=!selected.InRoom?"未加入房间":active==null?"尚未采用":active.Reference.Version+(active!=latest?"   ·   新版待同步":"   ·   使用中");
        var middle=Stack("History","Sheet",new[]{42,-1,44,44,54},Head("Log","发布历史"),GuiControls.List("Versions",entries),
            Label("Local","本机发布　　 "+(latest.Stopped?"已停止":latest.Reference.Version)),Label("Warn/Room","当前房间　　 "+room),Hint("Effective","同步完成前，房间继续使用已核实的版本。"));
        var release=ReadEdition(selected.Reference);
        var side=Stack("VersionStats","Plain",new[]{64,60,76,76,58},Label("Title/Edition",selected.Name),Head("Current",selected.Reference.Version.ToString()),
            Label("Pool","发布用途\n"+Purpose(selected.Policy.InPool)),Label("Allowed","其他玩家的权限\n"+rights[(int)selected.Policy.Permission]),
            Label(release==null?"Warn/Read":"New/Read",release==null?"原件暂不可用":"原件完整可读"));
        var managed=Stack("EditionInfo","Sheet",new[]{44,-1,88,48,54},Head("Edition","版本详情"),
            Band("CardAndStats","Plain",new[]{-1,-1},release==null?Label("Missing","保留原件与历史记录"):ReleaseProof("Edition/Detail",release.Content),side),
            Label("ReleaseNote","署名    "+PublicName(selected.Policy.Signature)+"    ·    "+selected.Policy.Notes),
            Line("FileOperations",Command("ExportEdition","导出发布原件",release!=null),Command("CopyEdition","基于此版创建副本",release!=null)),
            current?Line("PublicationActions",latest.Stopped?Command("Restart","重新发布",release!=null):GuiControls.Danger("Stop","停止发布"),
                GuiControls.Primary("NewVersion","发布新版本",Stored(latest.LocalId)!=null)):
                Line("Reuse",Command("CompareLatest","与最新版对照",release!=null),GuiControls.Primary("RestoreEdition","恢复到编辑区",release!=null&&Stored(latest.LocalId)!=null)));
        return Band("Publications","Plain",new[]{-26,-30,-44},left,middle,managed);
    }

    private ViewComponent AvailableShelf()
    {
        var local=Editions().Select(e=>e.Reference.Id).ToHashSet();
        var found=workshop.ListAvailable(WorkKind.Card);
        var rows=found.IsSuccess?found.Value.Where(v=>!local.Contains(v.Id)).Select(ReadEdition).OfType<WorkRelease>()
            .Where(v=>v.Content.Name.Contains(lookup,StringComparison.OrdinalIgnoreCase)||v.Policy.Signature.Contains(lookup,StringComparison.OrdinalIgnoreCase)).ToList():new List<WorkRelease>();
        var selected=rows.FirstOrDefault(r=>r.Reference.Equals(selectedRemote))??rows.FirstOrDefault();
        selectedRemote=selected?.Reference;
        var list=rows.Select(r=>Tab("Remote/"+ReleaseKey(r.Reference),r.Content.Name+"　·　"+r.Reference.Version,r==selected)).ToList();
        if(list.Count==0)list.Add(Hint("EmptyRemote",!found.IsSuccess?"暂时无法读取房间作品。":lookup.Trim().Length>0?"没有匹配的作品。":"当前暂无其他作者的作品。"));
        var left=Stack("Shared","Sheet",new[]{48,-1},GuiControls.Search("Lookup",lookup,"搜索作品名或公开署名"),GuiControls.List("RemoteList",list));
        if(selected==null)return Band("Publications","Plain",new[]{-3,-7},left,Label("Center/None",found.IsSuccess&&lookup.Trim().Length>0?"清空搜索或尝试其他名称。":"请在完成房间核对后查看。"));
        var card=selected.Content;
        if(showGraph&&selected.Policy.Permission!=CardPermission.GameOnly&&card.Blueprint!=null)return GraphReview(card.Blueprint,card.Name,false);
        bool copy=selected.Policy.Permission!=CardPermission.GameOnly;
        var details=Stack("RemoteDetails","Sheet",new[]{60,46,96,80,62,68,84,46,52},
            Label("Title/Shared",card.Name),Hint("Shared",Meta(card)),Label("Rules",card.Description),Label("Edition","作者    "+PublicName(selected.Policy.Signature)+"  ·  "+selected.Reference.Version+"\n"+Purpose(selected.Policy.InPool)+"   ·   "+(card.Dependencies.Count==0?"无额外作品依赖":"依赖 "+card.Dependencies.Count+" 项")),
            Head("Reuse",rights[(int)selected.Policy.Permission]),Hint("Scope","当前有效版本，按房间规则提供。"),Label("Change",selected.Policy.Notes),
            Command("EnlargeRemote","放大查看"),
            copy?Line("Reuse",Command("ShowGraph","查看蓝图",card.Blueprint!=null),GuiControls.Primary("CopyEdition","创建个人副本")):Hint("Locked","作者未开放复制与导出。"));
        return Band("AvailableShelf","Plain",new[]{-26,-34,-40},left,ReleaseProof("RemoteProof",card),details);
    }
}
