using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal sealed partial class RecordsPanel
{
    private static readonly string[] JourneyTabs={"概览","时间线","战斗","成长"};

    // Old observations do not include a trustworthy nickname. Keep aliases stable for this open view.
    private string viewedRun="";
    private readonly Dictionary<string,string> lobbyNames=new(StringComparer.Ordinal);
    private string MemberName(string id)
    {
        if(id.Length==0||id=="Unattributed")return "归属未知";
        if(lobbyPlayer.HasValue&&string.Equals(lobbyPlayer.Value.Id,id,StringComparison.Ordinal))return "本人";
        if(!lobbyNames.TryGetValue(id,out var label))lobbyNames.Add(id,label="队友 "+(lobbyNames.Count+1));
        return label;
    }
    private string InteractionMember(string? id)=>string.IsNullOrWhiteSpace(id)?"未记录":MemberName(id!);

    // Same evidence order as the original DamageLine: largest recorded HealthLost+ShieldAbsorbed hit,
    // team DPT from Core OutputDpt and MVP from the score capability with DamageHistoryScore.Missing
    // as the unavailable reason. A failed evidence read shows placeholders, never a fake zero.
    private (string Members,string Best,string Dpt,string Mvp,string Error) DamageFields(string recordId,bool includeMvp=true)
    {
        var result=DamageFieldsFor(recordId);
        if(!result.IsSuccess)return ("未核实","—","—","未核实",result.Error.Message);
        var evidence=result.Value;
        var players=evidence.Players;
        string members=string.Join("、",players.Rows.Where(r=>r.Id!="Unattributed").Select(r=>MemberName(r.Id)));
        if(members.Length==0)members="未记录";
        var hit=evidence.Hits.Aggregate((RecordedHit?)null,(best,next)=>
            best==null||(long)next.HealthLost+next.ShieldAbsorbed>(long)best.HealthLost+best.ShieldAbsorbed?next:best);
        string strongest="—";
        if(hit!=null)
        {
            strongest=((long)hit.HealthLost+hit.ShieldAbsorbed).ToString();
            var owner=players.Rows.FirstOrDefault(row=>row.Sequences.Contains(hit.Sequence));
            if(owner!=null)strongest+="\n"+MemberName(owner.Id);
        }
        if(!includeMvp)return (members,strongest,Rate(players.Team.OutputDpt),"","");
        var ranking=score(players);
        string mvp;
        if(!ranking.IsSuccess)mvp=ranking.Error.Message;
        else
        {
            var name=ranking.Value;
            if(name!=null)mvp=MemberName(name);
            else
            {
                var reason=DamageHistoryScore.Missing(players);
                mvp=reason==null?"—":"—（"+reason+"）";
            }
        }
        return (members,strongest,Rate(players.Team.OutputDpt),mvp,"");
    }

    // One BattleId can be cited by several timeline entries. Session and Order keep each action key
    // stable and unique; entries appended from battle facts carry a unique BattleId.
    private static string TimelineKey(AdventureJournalEntry entry)=>
        (entry.Session.Length==0?"battle":entry.Session)+"."+entry.Order.ToString(CultureInfo.InvariantCulture)+"."+(entry.BattleId.Length==0?"journal":entry.BattleId);

    private static string PageText(int page)=>"第 "+(page+1)+" 页";
    private static string CountText(int? count,string unit)=>count.HasValue?"已记录 "+count.Value+unit:"未记录";
    private static string ShareText(long total,long team)=>team<=0?"—":((double)total/team).ToString("P1");
    private ViewComponent LobbyButton(string id,string title,Action work)
    {lobbyActions[id]=work;return GuiControls.Action(id,title);}
    private ViewComponent LobbyChoice(string id,string title,bool selected,Action work)
    {lobbyActions[id]=work;return GuiControls.Choice(id,title,selected);}

    private ViewComponent LobbyRender(ViewContext ctx)
    {
        if(!room.Equals(ctx.Scope)||!scopes.HasLocalPlayer||!lobbyPlayer.Equals(scopes.LocalPlayer))
            return new ViewComponent("Hidden",ComponentKind.Hidden);
        bool live=ctx.Scope.Kind==ScopeKind.Adventure;
        lobbyActions.Clear();
        var body=new List<ViewComponent>();
        var pageNav=new List<ViewComponent>();
        string footInfo="本局记录",pageInfo="";

        var titleBar=new List<ViewComponent>{GuiControls.Heading("Title",journeyView?"冒险历程":"DPT 记录")};
        if(live)titleBar.Add(LobbyButton("Refresh","刷新",()=>RefreshLobbyView(ctx.Scope,live)));
        titleBar.Add(LobbyButton("Close","关闭",()=>floating.CloseDetail(live?(journeyView?mapJourney:mapDpt):(journeyView?journeyTool:dptTool),ctx.Scope)));
        if(extended)titleBar.Insert(1,LobbyButton("Summary","返回摘要",()=>{extended=false;member=lobbyBattle="";}));
        var head=new List<ViewComponent>{GuiControls.Row("TitleBar",titleBar.ToArray())};
        if(journeyView&&lobbyBattle==""&&run!=null)
        {
            var tabs=new List<ViewComponent>();
            for(int i=0;i<JourneyTabs.Length;i++)
            {
                string tab=JourneyTabs[i],key="Tab."+i;
                tabs.Add(LobbyChoice(key,tab,journalTab==tab,()=>{journalTab=tab;detailPage=0;member="";interactionPage=0;interactionKey=null;interactions=Array.Empty<RecordObservation>();lobbyNotice="";}));
            }
            head.Add(GuiControls.Segments("Tabs",tabs.ToArray()));
        }
        if(lobbyNotice.Length>0)body.Add(GuiControls.Label("Notice",lobbyNotice));

        var record=run;
        if(record==null)
        {
            footInfo="共 "+library.Count+" 份记录";
            if(library.Count>LobbyPageSize)pageInfo=PageText(listPage);
            RenderLibrary(head,body);
            AddPages(pageNav,listPage,(listPage+1)*LobbyPageSize<library.Count,n=>{summaries.Clear();damageByRun.Clear();listPage=n;});
        }
        else
        {
            var overview=Overview(record);
            var data=overview.IsSuccess?overview.Value:null;
            if(lobbyBattle!=""||!journeyView||journalTab!="概览")
                body.Add(GuiControls.Label("Identity",Known(record.Mode)+" · "+Known(record.Role)+"　"+(data==null?"状态未读取":Known(data.Status))));
            if(lobbyBattle!="")
            {
                RenderBattle(body,pageNav);
                footInfo="本场战斗";
                if(interactions.Count!=0)pageInfo=PageText(interactionPage);
            }
            else if(journeyView)
            {
                if(journalTab=="战斗")
                {
                    if(data==null)body.Add(GuiControls.Label("Battle/Error",overview.Error.Message));
                    else
                    {
                        RenderBattles(body,data);
                        footInfo="共 "+data.Battles.Count+" 场战斗";
                        if(data.Battles.Count>LobbyPageSize)pageInfo=PageText(detailPage);
                        AddPages(pageNav,detailPage,(detailPage+1)*LobbyPageSize<data.Battles.Count,n=>{detailPage=n;});
                    }
                }
                else if(journalTab=="成长")
                {
                    RenderGrowth(body,pageNav,record.Id,ctx.Scope);
                    footInfo="资产成长";
                    pageInfo=PageText(detailPage);
                }
                else if(journalTab=="时间线")
                {
                    RenderTimeline(body,pageNav,record.Id);
                    footInfo="时间线";
                    pageInfo=PageText(detailPage);
                }
                else
                {
                    RenderOverview(body,record,overview);
                    footInfo="概览";
                }
            }
            else
            {
                RenderDptSummary(body,record.Id);
                if(data==null)body.Add(GuiControls.Label("Battle/Error",overview.Error.Message));
                else
                {
                    RenderBattles(body,data);
                    footInfo="共 "+data.Battles.Count+" 场战斗";
                    if(data.Battles.Count>LobbyPageSize)pageInfo=PageText(detailPage);
                    AddPages(pageNav,detailPage,(detailPage+1)*LobbyPageSize<data.Battles.Count,n=>{detailPage=n;});
                }
            }
        }

        bool showBack=live?(member!=""||lobbyBattle!=""||(record!=null&&!viewingCurrent)):record!=null;
        var footBar=new List<ViewComponent>();
        if(showBack)footBar.Add(LobbyButton("Back","‹ 返回",()=>
        {
            if(member!=""){member="";}
            else if(lobbyBattle!=""){lobbyBattle="";interactionPage=0;interactionKey=null;interactions=Array.Empty<RecordObservation>();}
            else
            {
                run=null;lobbyBattle="";member="";detailPage=0;interactionPage=0;interactionKey=null;interactions=Array.Empty<RecordObservation>();
                lobbyNotice=live&&!mapHasCurrent?MapNoRecordNotice:"";
            }
        }));
        footBar.Add(GuiControls.Label("FootInfo",footInfo));
        if(pageInfo.Length>0)footBar.Add(GuiControls.Label("PageInfo",pageInfo));
        var foot=new List<ViewComponent>{GuiControls.Row("FootBar",footBar.ToArray())};
        if(pageNav.Count>0)foot.Add(GuiControls.Row("Pages",pageNav.ToArray()));
        return GuiControls.Detail("LobbyHistory",journeyView?GuiDetailLayout.Records:GuiDetailLayout.Comparison,
            new ViewComponent("Head",ComponentKind.Column,children:head),
            GuiControls.List("Lines",body),
            new ViewComponent("Foot",ComponentKind.Column,children:foot));
    }

    private void AddPages(List<ViewComponent> nav,int index,bool more,Action<int> set)
    {
        if(index>0)nav.Add(LobbyButton("Prev","上一页",()=>set(index-1)));
        if(more)nav.Add(LobbyButton("Next","下一页",()=>set(index+1)));
    }

    private void RenderLibrary(List<ViewComponent> head,List<ViewComponent> body)
    {
        if(libraryError.Length>0)body.Add(GuiControls.Label("Library/Error",libraryError));
        if(library.Count==0)
        {
            if(libraryError.Length==0)body.Add(GuiControls.Label("Library/Empty",journeyView?"尚无本人的冒险历程。":"尚无本人的战斗记录。"));
            return;
        }
        var page=library.Skip(listPage*LobbyPageSize).Take(LobbyPageSize).ToArray();
        if(page.Length==0)
        {
            body.Add(GuiControls.Label("Library/EmptyPage","没有更多记录。"));
            return;
        }
        if(journeyView)
        {
            head.Add(GuiControls.TableRow("Journey/Header",
                GuiControls.Label("Journey/Header/Favorite","收藏"),
                GuiControls.Label("Journey/Header/Role","角色与模式"),
                GuiControls.Label("Journey/Header/Status","状态与战果"),
                GuiControls.Label("Journey/Header/Started","起始时间"),
                GuiControls.Label("Journey/Header/Duration","时长"),
                GuiControls.Label("Journey/Header/Stage","层数"),
                GuiControls.Label("Journey/Header/Battles","战斗数"),
                GuiControls.Label("Journey/Header/Action","操作")));
            foreach(var item in page)
            {
                if(!item.Readable){body.Add(GuiControls.Label("Journey/Unreadable/"+item.Id,item.Name+"　"+item.StatusReason));continue;}
                var query=Overview(item);
                var data=query.IsSuccess?query.Value:null;
                bool favorite=IsFavorite(item);
                bool hasFavorites=HasFavoriteContent(item);
                string row="Journey/Row/"+item.Id;
                body.Add(GuiControls.TableRow(row,
                    GuiControls.Label(row+"/Favorite",FavoriteMark(favorite,hasFavorites)),
                    GuiControls.Label(row+"/Role",Known(item.Role)+"\n"+Known(item.Mode)),
                    GuiControls.Label(row+"/Status",data==null?"读取失败":Known(data.Status)+" · "+BattleResultLabel(LatestResult(data))),
                    GuiControls.Label(row+"/Started",data==null?"—":TimeLabel(data.StartedUtc)),
                    GuiControls.Label(row+"/Duration",DurationFor(item,data)),
                    GuiControls.Label(row+"/Stage",data==null?"—":Known(data.Stage)),
                    GuiControls.Label(row+"/Battles",data==null?"—":data.Battles.Count.ToString()),
                    LobbyChoice("Run."+item.Id,"查看",viewedRun==item.Id,()=>SelectLibraryRecord(item))));
                if(!query.IsSuccess)body.Add(GuiControls.Label(row+"/Error","摘要读取失败："+query.Error.Message));
            }
            return;
        }
        head.Add(GuiControls.TableRow("Dpt/Header",
            GuiControls.Label("Dpt/Header/Favorite","收藏"),
            GuiControls.Label("Dpt/Header/Role","角色与模式"),
            GuiControls.Label("Dpt/Header/Status","状态与战果"),
            GuiControls.Label("Dpt/Header/Duration","时长"),
            GuiControls.Label("Dpt/Header/Members","队伍成员"),
            GuiControls.Label("Dpt/Header/Best","最强一击"),
            GuiControls.Label("Dpt/Header/Dpt","队伍 DPT"),
            GuiControls.Label("Dpt/Header/Mvp","MVP"),
            GuiControls.Label("Dpt/Header/Action","操作")));
        foreach(var item in page)
        {
            if(!item.Readable){body.Add(GuiControls.Label("Dpt/Unreadable/"+item.Id,item.Name+"　"+item.StatusReason));continue;}
            var query=Overview(item);
            var data=query.IsSuccess?query.Value:null;
            bool favorite=IsFavorite(item);
            bool hasFavorites=HasFavoriteContent(item);
            var damage=DamageFields(item.Id);
            string row="Dpt/Row/"+item.Id;
            body.Add(GuiControls.TableRow(row,
                GuiControls.Label(row+"/Favorite",FavoriteMark(favorite,hasFavorites)),
                GuiControls.Label(row+"/Role",Known(item.Role)+" · "+Known(item.Mode)+"\n"+(data==null?"":TimeLabel(data.StartedUtc))),
                GuiControls.Label(row+"/Status",data==null?"读取失败":Known(data.Status)+" · "+BattleResultLabel(LatestResult(data))),
                GuiControls.Label(row+"/Duration",DurationFor(item,data)),
                GuiControls.Label(row+"/Members",damage.Members),
                GuiControls.Label(row+"/Best",damage.Best),
                GuiControls.Label(row+"/Dpt",damage.Dpt),
                GuiControls.Label(row+"/Mvp",damage.Mvp),
                LobbyChoice("Run."+item.Id,"查看",viewedRun==item.Id,()=>SelectLibraryRecord(item))));
            if(!query.IsSuccess)body.Add(GuiControls.Label(row+"/SummaryError","摘要读取失败："+query.Error.Message));
            if(damage.Error.Length>0)body.Add(GuiControls.Label("Dpt/Evidence/"+item.Id,damage.Error));
        }
    }

    private void RenderOverview(List<ViewComponent> body,RecordInfo item,Result<AdventureRunSummary> summary)
    {
        body.Add(GuiControls.Section("Overview/Title","冒险概览"));
        if(!summary.IsSuccess){body.Add(GuiControls.Label("Overview/Error",summary.Error.Message));return;}
        var data=summary.Value;
        var damage=DamageFields(item.Id);
        bool favorite=IsFavorite(item);
        bool hasFavorites=HasFavoriteContent(item);
        int favoriteBattles=data.Battles.Count(b=>b.Favorite);
        body.Add(GuiControls.TableRow("Overview/Identity/Header",
            GuiControls.Label("Overview/Identity/Header/Mode","模式与角色"),
            GuiControls.Label("Overview/Identity/Header/Status","状态与战果"),
            GuiControls.Label("Overview/Identity/Header/Started","开始时间"),
            GuiControls.Label("Overview/Identity/Header/Updated","更新时间")));
        body.Add(GuiControls.TableRow("Overview/Identity/Row",
            GuiControls.Label("Overview/Identity/Row/Mode",Known(item.Mode)+" · "+Known(item.Role)),
            GuiControls.Label("Overview/Identity/Row/Status",Known(data.Status)+" · "+BattleResultLabel(LatestResult(data))),
            GuiControls.Label("Overview/Identity/Row/Started",TimeLabel(data.StartedUtc)),
            GuiControls.Label("Overview/Identity/Row/Updated",TimeLabel(item.UpdatedUtc))));
        body.Add(GuiControls.TableRow("Overview/Progress/Header",
            GuiControls.Label("Overview/Progress/Header/Duration","时长"),
            GuiControls.Label("Overview/Progress/Header/Stage","层数"),
            GuiControls.Label("Overview/Progress/Header/Battles","战斗数"),
            GuiControls.Label("Overview/Progress/Header/Result","最近战果")));
        body.Add(GuiControls.TableRow("Overview/Progress/Row",
            GuiControls.Label("Overview/Progress/Row/Duration",DurationFor(item,data)),
            GuiControls.Label("Overview/Progress/Row/Stage",Known(data.Stage)),
            GuiControls.Label("Overview/Progress/Row/Battles",data.Battles.Count.ToString()),
            GuiControls.Label("Overview/Progress/Row/Result",BattleResultLabel(LatestResult(data)))));
        body.Add(GuiControls.TableRow("Overview/Favorite/Header",
            GuiControls.Label("Overview/Favorite/Header/State","收藏与保护"),
            GuiControls.Label("Overview/Favorite/Header/Battles","收藏战斗"),
            GuiControls.Label("Overview/Favorite/Header/Level","记录级别与回放")));
        body.Add(GuiControls.TableRow("Overview/Favorite/Row",
            GuiControls.Label("Overview/Favorite/Row/State",FavoriteMark(favorite,hasFavorites)+"；收藏与进行中记录不参与保留清理"),
            GuiControls.Label("Overview/Favorite/Row/Battles",favoriteBattles+" 场"),
            GuiControls.Label("Overview/Favorite/Row/Level",RecordLevelText(data)+" · "+ReplayText(data))));
        body.Add(LobbyChoice("FavoriteRecord",favorite?"取消收藏本记录":"收藏本记录",favorite,ToggleRecordFavorite));
        body.Add(GuiControls.TableRow("Overview/Damage/Header",
            GuiControls.Label("Overview/Damage/Header/Dpt","队伍 DPT"),
            GuiControls.Label("Overview/Damage/Header/Best","最强一击"),
            GuiControls.Label("Overview/Damage/Header/Mvp","MVP")));
        body.Add(GuiControls.TableRow("Overview/Damage/Row",
            GuiControls.Label("Overview/Damage/Row/Dpt",damage.Dpt),
            GuiControls.Label("Overview/Damage/Row/Best",damage.Best),
            GuiControls.Label("Overview/Damage/Row/Mvp",damage.Mvp)));
        if(damage.Error.Length>0)body.Add(GuiControls.Label("Overview/Damage/Error",damage.Error));
        body.Add(GuiControls.Section("Overview/Assets/Title","最近资产"));
        if(data.Wallet.HasValue||data.DeckSize.HasValue||data.EquippedRelics.HasValue)
        {
            body.Add(GuiControls.TableRow("Overview/Assets/Header",
                GuiControls.Label("Overview/Assets/Header/Wallet","金币"),
                GuiControls.Label("Overview/Assets/Header/Deck","牌组"),
                GuiControls.Label("Overview/Assets/Header/Relics","遗物")));
            body.Add(GuiControls.TableRow("Overview/Assets/Row",
                GuiControls.Label("Overview/Assets/Row/Wallet",CountText(data.Wallet," 金币")),
                GuiControls.Label("Overview/Assets/Row/Deck",CountText(data.DeckSize," 张")),
                GuiControls.Label("Overview/Assets/Row/Relics",CountText(data.EquippedRelics," 件"))));
        }
        else body.Add(GuiControls.Label("Overview/Assets/Missing","基础记录未采集当前资产，或尚未记录资产快照。"));
        var coverage=records.GetCoverage(item.Id);
        if(coverage.IsSuccess)body.Add(GuiControls.Label("Overview/Coverage","记录完整性　"+(coverage.Value.Gaps.Count==0?"未发现已知缺口":"已知缺口　"+GapSummary(coverage.Value.Gaps))));
        else body.Add(GuiControls.Label("Overview/Coverage/Error","记录完整性不可读："+coverage.Error.Message));
    }

    private void RenderDptSummary(List<ViewComponent> body,string recordId)
    {
        var damage=DamageFields(recordId);
        body.Add(GuiControls.TableRow("Dpt/Summary/Header",
            GuiControls.Label("Dpt/Summary/Header/Best","最强一击"),
            GuiControls.Label("Dpt/Summary/Header/Dpt","队伍 DPT"),
            GuiControls.Label("Dpt/Summary/Header/Mvp","MVP")));
        body.Add(GuiControls.TableRow("Dpt/Summary/Row",
            GuiControls.Label("Dpt/Summary/Row/Best",damage.Best),
            GuiControls.Label("Dpt/Summary/Row/Dpt",damage.Dpt),
            GuiControls.Label("Dpt/Summary/Row/Mvp",damage.Mvp)));
        if(damage.Error.Length>0)body.Add(GuiControls.Label("Dpt/Summary/Error",damage.Error));
    }

    private void RenderBattles(List<ViewComponent> body,AdventureRunSummary summary)
    {
        if(summary.Battles.Count==0)
        {
            body.Add(GuiControls.Label("Battle/Empty","此档没有可关联的战斗。"));
            return;
        }
        int start=detailPage*LobbyPageSize;
        var page=summary.Battles.Skip(start).Take(LobbyPageSize).ToArray();
        if(page.Length==0)
        {
            body.Add(GuiControls.Label("Battle/EmptyPage","没有更多关联战斗。"));
            return;
        }
        body.Add(GuiControls.TableRow("Battle/Header",
            GuiControls.Label("Battle/Header/Number","场次"),
            GuiControls.Label("Battle/Header/Started","开始时间"),
            GuiControls.Label("Battle/Header/Stage","阶段"),
            GuiControls.Label("Battle/Header/Result","战果"),
            GuiControls.Label("Battle/Header/Rounds","回合"),
            GuiControls.Label("Battle/Header/Detail","记录级别"),
            GuiControls.Label("Battle/Header/Replay","回放"),
            GuiControls.Label("Battle/Header/Action","操作")));
        for(int i=0;i<page.Length;i++)
        {
            var battle=page[i];
            string row="Battle/Row/"+battle.Id;
            body.Add(GuiControls.TableRow(row,
                GuiControls.Label(row+"/Number","第 "+(start+i+1)+" 场"+(battle.Favorite?" ★":"")),
                GuiControls.Label(row+"/Started",TimeLabel(battle.StartedUtc)),
                GuiControls.Label(row+"/Stage",Known(battle.Stage)),
                GuiControls.Label(row+"/Result",BattleResultLabel(battle.Result)),
                GuiControls.Label(row+"/Rounds",battle.Rounds>0?battle.Rounds+" 回合":"未记录"),
                GuiControls.Label(row+"/Detail",DetailTitle(battle.Detail)),
                GuiControls.Label(row+"/Replay",battle.ReplayRetained?"可回放":"无完整回放"),
                GuiControls.Row(row+"/Actions",
                    LobbyButton("Battle."+battle.Id,"查看 DPT",()=>{lobbyBattle=battle.Id;member="";interactionPage=0;interactionKey=null;interactions=Array.Empty<RecordObservation>();}),
                    LobbyChoice("BattleFavorite."+battle.Id,battle.Favorite?"取消收藏":"收藏",battle.Favorite,()=>ToggleBattleFavorite(battle)))));
        }
    }

    private void RenderTimeline(List<ViewComponent> body,List<ViewComponent> pageNav,string recordId)
    {
        if(records is not IAdventureOverviewApi overview)
        {
            body.Add(GuiControls.Label("Timeline/Error","当前记录不支持冒险时间线。"));
            return;
        }
        var journal=overview.ReadTimeline(recordId,detailPage*LobbyPageSize,LobbyPageSize);
        if(!journal.IsSuccess)
        {
            body.Add(GuiControls.Label("Timeline/Error",journal.Error.Message));
            AddPages(pageNav,detailPage,false,n=>detailPage=n);
            return;
        }
        body.Add(GuiControls.Label("Timeline/Duration",Duration(journal.Value.PlayedMilliseconds,journal.Value.PartialDuration)));
        if(journal.Value.Entries.Count==0)
        {
            body.Add(GuiControls.Label("Timeline/Empty",detailPage>0?"此页没有时间线条目。":"此档没有时间线条目。"));
            AddPages(pageNav,detailPage,journal.Value.HasMore,n=>detailPage=n);
            return;
        }
        body.Add(GuiControls.TableRow("Timeline/Header",
            GuiControls.Label("Timeline/Header/Time","时间"),
            GuiControls.Label("Timeline/Header/Event","记录"),
            GuiControls.Label("Timeline/Header/Detail","详情"),
            GuiControls.Label("Timeline/Header/Action","操作")));
        // Session and Order distinguish journal entries; if entries ever repeat the same identity,
        // their page order keeps the row and action keys unique and deterministic.
        var used=new HashSet<string>(StringComparer.Ordinal);
        foreach(var entry in journal.Value.Entries)
        {
            string suffix=TimelineKey(entry);
            if(!used.Add(suffix))
            {
                string baseKey=suffix;
                int n=1;
                do { suffix=baseKey+"#"+n.ToString(CultureInfo.InvariantCulture); n++; } while(!used.Add(suffix));
            }
            string row="Timeline/Row/"+suffix;
            string battleId=entry.BattleId;
            string changes="";
            if(room.HasValue&&entry.Changes.Count>0)
                changes=string.Join("　",entry.Changes.Select(change=>
                    AssetTitle(change.Container,change.Definition,room.Value)+" "+change.Before+" → "+change.After));
            body.Add(GuiControls.TableRow(row,
                GuiControls.Label(row+"/Time",TimeLabel(entry.TimeUtc)),
                GuiControls.Label(row+"/Event",Known(entry.Title)),
                GuiControls.Label(row+"/Detail",string.IsNullOrWhiteSpace(entry.Choice)&&changes.Length>0?"物品变动":Known(entry.Choice)),
                battleId!=""?LobbyButton("Event."+suffix,"查看 DPT",()=>{lobbyBattle=battleId;member="";interactionPage=0;interactionKey=null;interactions=Array.Empty<RecordObservation>();}):GuiControls.Label(row+"/Action","—")));
            if(changes.Length>0)body.Add(GuiControls.Label(row+"/Changes",changes));
        }
        AddPages(pageNav,detailPage,journal.Value.HasMore,n=>detailPage=n);
    }

    private void RenderGrowth(List<ViewComponent> body,List<ViewComponent> pageNav,string recordId,ScopeRef scope)
    {
        if(records is not IAdventureOverviewApi overview)
        {
            body.Add(GuiControls.Label("Growth/Unavailable","当前记录不支持资产成长。"));
            return;
        }
        var grown=overview.ReadGrowth(recordId,detailPage*LobbyPageSize,LobbyPageSize);
        if(!grown.IsSuccess)
        {
            body.Add(GuiControls.Label("Growth/Error",grown.Error.Message));
            AddPages(pageNav,detailPage,false,n=>detailPage=n);
            return;
        }
        var model=grown.Value;
        bool basic=run!=null&&IsBasicRecord(run);
        body.Add(GuiControls.Section("Growth/Title","资产成长"));
        body.Add(GuiControls.TableRow("Growth/Assets/Header",
            GuiControls.Label("Growth/Assets/Header/Wallet","金币"),
            GuiControls.Label("Growth/Assets/Header/Deck","牌组"),
            GuiControls.Label("Growth/Assets/Header/Relics","遗物")));
        body.Add(GuiControls.TableRow("Growth/Assets/Row",
            GuiControls.Label("Growth/Assets/Row/Wallet",CountText(model.Wallet," 金币")),
            GuiControls.Label("Growth/Assets/Row/Deck",CountText(model.DeckSize," 张")),
            GuiControls.Label("Growth/Assets/Row/Relics",CountText(model.EquippedRelics," 件"))));
        if(model.PlayedMilliseconds.HasValue)body.Add(GuiControls.Label("Growth/Duration",Duration(model.PlayedMilliseconds,model.PartialDuration)));
        body.Add(GuiControls.Section("Growth/ChangesTitle","资产变化"));
        if(model.Changes.Count==0)
        {
            body.Add(GuiControls.Label("Growth/Empty",basic?"基础记录未采集个人历程与资产变化。":"尚无资产变化。"));
            AddPages(pageNav,detailPage,false,n=>detailPage=n);
            return;
        }
        body.Add(GuiControls.TableRow("Growth/Header",
            GuiControls.Label("Growth/Header/Time","时间"),
            GuiControls.Label("Growth/Header/Title","变化"),
            GuiControls.Label("Growth/Header/Asset","资产"),
            GuiControls.Label("Growth/Header/Amount","数量")));
        int index=detailPage*LobbyPageSize;
        foreach(var change in model.Changes)
        {
            string row="Growth/Row/"+(index++);
            string title=SafeText(change.Title,SafeText(change.Event,"资产变化"));
            bool noAsset=string.IsNullOrWhiteSpace(change.Container)&&string.IsNullOrWhiteSpace(change.Definition);
            string asset=noAsset?"—":AssetTitle(change.Container,change.Definition,scope);
            string amount=noAsset?"—":change.Before+" → "+change.After;
            body.Add(GuiControls.TableRow(row,
                GuiControls.Label(row+"/Time",TimeLabel(change.TimeUtc)),
                GuiControls.Label(row+"/Title",title),
                GuiControls.Label(row+"/Asset",asset),
                GuiControls.Label(row+"/Amount",amount)));
        }
        AddPages(pageNav,detailPage,model.HasMore,n=>detailPage=n);
    }

    private void RenderBattle(List<ViewComponent> body,List<ViewComponent> pageNav)
    {
        if(run==null)return;
        var record=run;
        var stats=records.QueryContributions(record.Id,new ContributionRange(lobbyBattle),ContributionGroup.Player);
        if(!stats.IsSuccess)body.Add(GuiControls.Label("Battle/Error",stats.Error.Message));
        else
        {
            var data=stats.Value;
            long team=data.Team.HealthLost+data.Team.ShieldAbsorbed;
            body.Add(GuiControls.Label("Battle/Team","已开始 "+data.Team.StartedRounds+" 回合　总伤害 "+team+"　队伍 DPT "+Rate(data.Team.OutputDpt)));
            // Explain missing DPT and MVP inputs without changing totals, order or shares.
            if(data.Team.OutputDpt==null)
                body.Add(GuiControls.Label("Battle/Note/Dpt","队伍 DPT 未记录 · "+(data.Team.StartedRounds==0?"尚无可确认的团队回合分母":"部分回合起点缺失")));
            if(data.Opening.Sequences.Count>0)
                body.Add(GuiControls.Label("Battle/Note/Opening","开场段　损血 "+data.Opening.HealthLost+"　破盾 "+data.Opening.ShieldAbsorbed));
            if(data.Unattributed.Sequences.Count>0)
                body.Add(GuiControls.Label("Battle/Note/Unattributed","队内未归属　损血 "+data.Unattributed.HealthLost+"　破盾 "+data.Unattributed.ShieldAbsorbed));
            if(data.Unverified.Sequences.Count>0)
                body.Add(GuiControls.Label("Battle/Note/Unverified","阵营、结算或原轮次待核对　"+data.Unverified.Sequences.Count+" 步"));
            if(data.Gaps.Count>0)
                body.Add(GuiControls.Label("Battle/Note/Gaps","记录缺口　"+GapSummary(data.Gaps)));
            if(member!="")
            {
                var row=data.Rows.FirstOrDefault(r=>r.Id==member);
                if(row==null)body.Add(GuiControls.Label("Member/Missing","未找到该成员的贡献记录。"));
                else RenderMemberDetail(body,row,team);
            }
            else if(data.Rows.Count==0)body.Add(GuiControls.Label("Members/Empty","本场没有成员伤害记录。"));
            else
            {
                body.Add(GuiControls.Segments("MemberModes",new[]{
                    LobbyChoice("MemberTable","表格",!lobbyBars,()=>lobbyBars=false),
                    LobbyChoice("MemberBars","进度条",lobbyBars,()=>lobbyBars=true)}));
                if(lobbyBars)RenderMemberBars(body,data,team);else RenderMembers(body,data,team);
            }
        }
        var key=(record.Id,lobbyBattle,record.LastSequence);
        if(interactionKey!=key&&records is IBattleInteractionHistory history)
        {
            var read=history.ReadBattleInteractions(record.Id,lobbyBattle,record.LastSequence);
            interactionPage=0;interactions=read.IsSuccess?read.Value:Array.Empty<RecordObservation>();
            if(read.IsSuccess)interactionKey=key;else body.Add(GuiControls.Label("Interactions/Error",read.Error.Message));
        }
        if(interactions.Count!=0)
        {
            body.Add(GuiControls.Label("Interactions/Title","战斗历程 · 本人视角"));
            int start=interactionPage*LobbyPageSize;
            var page=interactions.Skip(start).Take(LobbyPageSize).ToArray();
            var counts=new Dictionary<string,int>(StringComparer.Ordinal);
            foreach(var entry in interactions)
            {
                if(string.IsNullOrEmpty(entry.Id))continue;
                counts[entry.Id]=counts.TryGetValue(entry.Id,out var count)?count+1:1;
            }
            var used=new HashSet<string>(StringComparer.Ordinal);
            for(int i=0;i<page.Length;i++)
            {
                var observation=page[i];
                string labelKey=!string.IsNullOrEmpty(observation.Id)&&counts[observation.Id]==1?"Interaction/"+observation.Id:"Interaction/"+(start+i);
                if(!used.Add(labelKey))
                {
                    string baseKey=labelKey;
                    int n=1;
                    do { labelKey=baseKey+"#"+n.ToString(CultureInfo.InvariantCulture); n++; } while(!used.Add(labelKey));
                }
                body.Add(GuiControls.Label(labelKey,DescribeInteraction(observation)));
            }
            AddPages(pageNav,interactionPage,(interactionPage+1)*LobbyPageSize<interactions.Count,n=>interactionPage=n);
        }
    }

    private static ViewComponent Share(string key,long total,long team)=>team<=0?GuiControls.Label(key,"—")
        :GuiControls.Progress(key,ShareText(total,team),(double)total/team);

    private void RenderMembers(List<ViewComponent> body,ContributionSummary data,long team)
    {
        body.Add(GuiControls.TableRow("Members/Header",
            GuiControls.Label("Members/Header/Member","成员"),
            GuiControls.Label("Members/Header/Total","总伤害"),
            GuiControls.Label("Members/Header/Dpt","平均 DPT"),
            GuiControls.Label("Members/Header/Share","占比"),
            GuiControls.Label("Members/Header/Action","操作")));
        foreach(var row in data.Rows)
        {
            long total=row.HealthLost+row.ShieldAbsorbed;
            string key="Members/Row/"+row.Id;
            body.Add(GuiControls.TableRow(key,
                GuiControls.Label(key+"/Member",MemberName(row.Id)),
                GuiControls.Label(key+"/Total",total.ToString()),
                GuiControls.Label(key+"/Dpt",Rate(row.OutputDpt)),
                Share(key+"/Share",total,team),
                LobbyChoice("Member."+row.Id,member==row.Id?"已选":"查看",member==row.Id,()=>member=row.Id)));
        }
    }

    private void RenderMemberBars(List<ViewComponent> body,ContributionSummary data,long team)
    {
        foreach(var row in data.Rows)
        {
            long total=row.HealthLost+row.ShieldAbsorbed;
            string key="MemberBars/"+row.Id;
            string label=MemberName(row.Id)+"　总伤害 "+total+"　DPT "+Rate(row.OutputDpt)+"　占比 "+ShareText(total,team);
            body.Add(GuiControls.Row(key,
                GuiControls.Progress(key+"/Bar",label,team>0?(double)total/team:0),
                LobbyChoice("Member."+row.Id,member==row.Id?"已选":"查看",member==row.Id,()=>member=row.Id)));
        }
    }

    private void RenderMemberDetail(List<ViewComponent> body,ContributionRow row,long team)
    {
        long total=row.HealthLost+row.ShieldAbsorbed;
        body.Add(GuiControls.Section("Member/Title","成员 · "+MemberName(row.Id)));
        body.Add(GuiControls.TableRow("Member/Header",
            GuiControls.Label("Member/Header/Health","生命伤害"),
            GuiControls.Label("Member/Header/Shield","破盾"),
            GuiControls.Label("Member/Header/Total","总伤害"),
            GuiControls.Label("Member/Header/Dpt","平均 DPT"),
            GuiControls.Label("Member/Header/Share","占比")));
        body.Add(GuiControls.TableRow("Member/Row",
            GuiControls.Label("Member/Row/Health",row.HealthLost.ToString()),
            GuiControls.Label("Member/Row/Shield",row.ShieldAbsorbed.ToString()),
            GuiControls.Label("Member/Row/Total",total.ToString()),
            GuiControls.Label("Member/Row/Dpt",Rate(row.OutputDpt)),
            Share("Member/Row/Share",total,team)));
        body.Add(GuiControls.Label("Member/Format",Format(row)));
        if(run==null||!room.HasValue||row.Sequences.Count==0)return;
        var sources=records.QueryContributions(run.Id,new ContributionRange(lobbyBattle),ContributionGroup.Source);
        var damage=DamageFieldsFor(run.Id);
        if(!sources.IsSuccess||!damage.IsSuccess)
        {
            body.Add(GuiControls.Label("Member/MissingSources","未记录可核对的伤害来源。"));
            return;
        }
        int index=0;
        foreach(var (source,part) in DamageHistoryScore.SourceTotals(row,sources.Value.Rows,damage.Value.Hits))
        {
            if(index==0)body.Add(GuiControls.Section("Member/Sources","已记录的伤害来源"));
            string key="Member/Source/"+(++index);
            string title=source=="Unattributed"?"归属未知":Lookup(ContentKind.Card,source,room.Value,"来源 "+index);
            body.Add(GuiControls.TableRow(key,GuiControls.Label(key+"/Title",title),GuiControls.Label(key+"/Damage",part.ToString())));
        }
        if(index==0)body.Add(GuiControls.Label("Member/MissingSources","未记录可核对的伤害来源。"));
    }
}
