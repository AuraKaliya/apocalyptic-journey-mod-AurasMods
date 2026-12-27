using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;

namespace Aura.Content.Tests;

// Editor-only files and actual Core archives, scoped to the isolated showcase directory.
internal sealed class StudioCollectionExamples : ICardFileSelection
{
    private readonly IWorkshopApi workshop;
    private readonly IWorkshopBlueprintApi nodes;
    private readonly IWorkshopBlueprintEditingApi graph;
    private readonly IWorkshopExchangeApi exchange;
    private readonly ICardCollection cards;
    private readonly StudioPreviewMedia media;
    private readonly ContentCatalog content;
    private static readonly string[] names={"护盾后攻击","星轨","赤焰回响","月下蝶","破晓斩","蚀月","灰烬高塔","余烬","晨曦","光轮","祈愿","流星"};
    private static readonly string[] icons={"morning_light_bulwark","star_map","burning_crown_oath","gold_butterfly","radiant_flame_slash","void_study","ember_tower","gathered_flame_shield","solar_prayer","solar_ignition","solar_coronation","morning_star_stage"};
    internal static readonly string[] Samples={"Home","Library","LibraryCompact","Damage","EditorDamage","Update","Incomplete","Templates","Fragments","Filters","Info","Conflict","Export","Import","Missing","Duplicate","Unreadable","FirstPublish","Publish","Pool","Restricted","Versions","Historic","Stop","Stopped","Available","Recreate"};
    internal static bool Matches(string name)=>Samples.Contains(name.Substring("CardStudio".Length));
    internal StudioCollectionExamples(IWorkshopApi api,StudioPreviewMedia media,ContentCatalog content)
    {
        workshop=api;nodes=(IWorkshopBlueprintApi)api;graph=(IWorkshopBlueprintEditingApi)api;
        exchange=(IWorkshopExchangeApi)api;cards=(ICardCollection)api;this.media=media;this.content=content;
    }
    private static T Take<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidDataException(result.Error.Message);
    private WorkDraft Example(int i,string local)
    {
        var draft=Take(workshop.OpenDraft(WorkKind.Card,local,true));
        var c=draft.Content;c.Name=names[i];c.Art=media.Illustration(icons[i]);c.Nodes.Clear();
        c.Cost=i is 1 or 3 or 7?0:i is 5 or 6?2:1;c.Rarity=i is 2 or 5?3:i is 0 or 1 or 6?2:1;
        c.Retain=i==1;c.Burnout=i is 2 or 3;c.WorkTitle=i==1?"星轨 · 抽牌版":i==7?"余烬 · 试作":"";
        var bp=c.Blueprint=new WorkBlueprint{Targeted=i is 0 or 2 or 4 or 5 or 9};
        var start=Take(nodes.CreateNode("entry.Use","start"));bp.Nodes.Add(start);
        void Connect(string id,string type,int number)
        {
            var n=Take(nodes.CreateNode("effect."+type,id));
            n.X=bp.Nodes.Count*360;n.Numbers["a"]=new WorkOperand{Filled=true,Value=number};
            bp.Edges.Add(new WorkEdge{From=bp.Nodes.Last().Id,To=id});bp.Nodes.Add(n);
        }
        if(i==0)Connect("shield","Shield",5);
        if(i!=7)Connect("effect",bp.Targeted?"Damage":i is 1 or 3?"Draw":"Shield",i is 1 or 3?2:i==0?6:i+3);
        return draft;
    }
    private WorkDraft? export;
    private WorkImportFile? update;
    private WorkDraft? main;
    internal void Seed(string sample)
    {
        var history=(IWorkshopEditHistoryApi)workshop;
        for(int i=names.Length-1;i>0;i--)Take(workshop.SaveDraft(Example(i,"sample"+i)));
        var draft=Example(0,"sample0");var c=draft.Content;
        c.Origin="内置模板 · 护盾后攻击";c.WorkTitle="护盾后攻击 · 初稿";c.PersonalNote="加强反击，保留原有护盾。";
        main=Take(workshop.SaveDraft(draft));
        var first=new Version(1,0,0);
        if(sample!="CardStudioFirstPublish")
        {
            Take(cards.PublishCard(main,first,new CardPublication(notes:"首次发布，获得护盾后攻击目标。")));
            main.Content.Blueprint!.Nodes.Last().Numbers["a"].Value=11;
            main.Content.WorkTitle="护盾后攻击 · 定稿";main.Content.Burnout=true;
            main.Content.Art=media.Illustration("gathered_flame_shield");
            if(sample=="CardStudioRestricted")main.Content.Art!.Source="Dlc";
            main=Take(workshop.SaveDraft(main));
        }
        if(sample is "CardStudioVersions" or "CardStudioHistoric" or "CardStudioStop" or "CardStudioStopped")
        {
            var prior=Take(cards.PublishCard(main,new Version(1,0,1),new CardPublication(notes:"提高伤害，增加焚毁并重绘卡面。")));
            var draw=Take(nodes.CreateNode("entry.Draw","draw"));draw.Y=274;
            var extra=Take(nodes.CreateNode("effect.Shield","extra"));extra.X=360;extra.Y=274;
            extra.Numbers["a"]=new WorkOperand{Filled=true,Value=2};
            var bp=main.Content.Blueprint!;bp.Nodes.AddRange(new[]{draw,extra});bp.Edges.Add(new WorkEdge{From="draw",To="extra"});
            main=Take(workshop.SaveDraft(main));
            Take(cards.PublishCard(main,new Version(1,1,0),new CardPublication(notes:"抽到时，额外获得 2 点护盾。")));
            Take(workshop.PublishDraft(Take(workshop.OpenDraft(WorkKind.Card,"sample1")),first));
            if(sample!="CardStudioStopped")
            {
                var match=content.ResourceStore.ArchivedWorks().Single(r=>r.Identity.Equals(prior.Reference));
                content.SetRoomResources(new[]{match});
            }
        }
        if(sample is "CardStudioAvailable" or "CardStudioRecreate")
        {
            var remote=Example(1,"room");
            remote.Content.Name="夜曲";
            var work=Take(Aura.Core.Workshop.WorkPublication.Prepare(remote,first,new Version(1,0,0),(_,_)=>null,content.ResourceStore.Dependency,
                policy:new CardPublication(sample=="CardStudioRecreate"?CardPermission.Personal:CardPermission.GameOnly)));
            Take(content.ResourceStore.StoreRelease(work.Item,work.Bytes));content.SetRoomResources(new[]{work.Item});
        }
        Take(cards.SetFavorite(main,true));
        Take(cards.SetFavorite(Take(workshop.OpenDraft(WorkKind.Card,"sample1")),true));
        Take(graph.SaveFragment(main,new[]{"shield","effect"},"星盾反击"));
        if(sample!="CardStudioUpdate")Take(history.OpenEditor(main));
        if(sample=="CardStudioConflict"){main.Content.Name="护盾后攻击 · 新稿";Take(workshop.SaveDraft(main));}
        if(sample=="CardStudioEditorDamage"){Take(history.OpenEditor(Take(workshop.OpenDraft(WorkKind.Card,"sample2"))));Take(history.OpenEditor(main));}
        if(sample=="CardStudioUpdate")
        {
            WorkImportFile Send(Version version)
            {
                var release=Take(cards.PublishCard(main,version,new CardPublication(CardPermission.Share,signature:"回声")));
                return Take(exchange.InspectWorkFile(File.ReadAllBytes(Take(exchange.ExportRelease(release.Reference)))));
            }
            var incoming=Take(cards.ImportCard(Send(new Version(1,1,0)),0));
            var saved=Take(history.SaveEditor(incoming,incoming.View));
            saved.Draft.Content.Cost=0;saved.Draft.Content.Retain=true;saved.Draft.Content.Art=media.Illustration("star_map");
            Take(workshop.SaveDraft(saved.Draft));
            main.Content.Cost=2;main.Content.Art=media.Illustration("solar_prayer");
            main.Content.Blueprint!.Nodes.Last().Numbers["a"].Value=15;
            main=Take(workshop.SaveDraft(main));update=Send(new Version(1,2,0));
            Take(history.OpenEditor(main));
        }
        if(sample=="CardStudioDuplicate")
        {
            export=Example(1,"received");
            var incoming=Take(cards.ImportCard(FileOf(export),0));Take(history.SaveEditor(incoming,incoming.View));
            Take(history.OpenEditor(main));
        }
    }
    internal void Select(StudioPreviewSession player,string sample)
    {
        void Click(string id)=>player.Send(id);
        if(sample=="CardStudioConflict")return;
        if(sample=="CardStudioHome"){Click("Card");Click("WorkRetain");Click("More");Click("Home");return;}
        Click("Library");
        switch(sample)
        {
            case "CardStudioDamage":case "CardStudioEditorDamage":Click("Select/sample2");break;
            case "CardStudioUpdate":Click("Import");Click("File/2");break;
            case "CardStudioIncomplete":Click("Select/sample7");break;
            case "CardStudioTemplates":Click("Templates");break;
            case "CardStudioFragments":Click("Fragments");break;
            case "CardStudioFilters":Click("Filters");Click("SetFilter/0/2");Click("SetFilter/2/1");break;
            case "CardStudioInfo":Click("ManageWork");Click("EditSelected");break;
            case "CardStudioExport":Click("Bulk");Click("Mark/sample0");Click("Mark/sample2");Click("Mark/sample5");break;
            case "CardStudioImport":case "CardStudioMissing":case "CardStudioDuplicate":case "CardStudioUnreadable":
                Click("Import");if(sample!="CardStudioImport")Click(sample=="CardStudioMissing"?"File/1":sample=="CardStudioDuplicate"?"File/2":"File/3");break;
            case "CardStudioFirstPublish":case "CardStudioPublish":case "CardStudioPool":case "CardStudioRestricted":
                Click("ReleaseSelected");player.Send("PublicNote",sample=="CardStudioFirstPublish"?"先获得护盾，再攻击选中的目标。":"伤害提高至 11 点，增加焚毁。");
                if(sample=="CardStudioPool"){Click("InPool");Click("Permission/2");}break;
            case "CardStudioVersions":case "CardStudioHistoric":case "CardStudioStop":case "CardStudioStopped":
                Click("Releases");Click("Series/sample0");
                if(sample=="CardStudioHistoric")Click("Edition/1.0.0");
                if(sample is "CardStudioStop" or "CardStudioStopped")Click("Stop");
                if(sample=="CardStudioStopped")Click("ConfirmDialog");break;
            case "CardStudioAvailable":case "CardStudioRecreate":Click("Available");break;
        }
    }
    private WorkImportFile FileOf(WorkDraft work)=>Take(exchange.InspectWorkFile(File.ReadAllBytes(Take(exchange.ExportDraft(work)))));
    private sealed class Done:IDisposable{public void Dispose(){}}
    public Result<IDisposable> ChooseCards(Action<Result<IReadOnlyList<WorkImportFile>>> completed)
    {
        var missing=Example(0,"broken");missing.Content.Name="星痕";missing.Content.Art=media.Illustration("star_map");
        missing.Content.UseCustomDescription=true;
        missing.Content.Description="获得 5 点护盾，对目标造成 6 点普通伤害，施加 1 层星蚀。";
        var source=Take(nodes.CreateNode("effect.AddBuff","missing"));source.StatusId="星蚀";source.X=1080;
        source.Numbers["a"]=new WorkOperand{Filled=true,Value=1};
        missing.Content.Blueprint!.Edges.Add(new WorkEdge{From="effect",To="missing"});
        missing.Content.Blueprint!.Nodes.Add(source);
        completed(Result<IReadOnlyList<WorkImportFile>>.Success(new[]{FileOf(Example(0,"received0")),FileOf(missing),
            update??FileOf(export??Example(1,"received")),Take(exchange.InspectWorkFile(new byte[]{1,2,3}))}));
        return Result<IDisposable>.Success(new Done());
    }
    public Result<IDisposable> ChooseFragment(Action<Result<WorkSavedFragment>> completed)
    {
        var demo=Example(0,"piece");
        completed(cards.ImportFragment("护盾与反击",Take(graph.CopyNodes(demo,new[]{"shield","effect"}))));
        return Result<IDisposable>.Success(new Done());
    }
}
