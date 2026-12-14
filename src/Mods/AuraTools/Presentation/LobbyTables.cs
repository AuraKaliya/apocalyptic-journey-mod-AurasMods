using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal sealed partial class RecordsPanel
{
    private static readonly string[] JourneyTabs={"时间线","当前状态","关联战斗"};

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
    private (string Members,string Best,string Dpt,string Mvp,string Error) DamageFields(string recordId)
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

    private ViewComponent LobbyRender(ViewContext ctx)
    {
        if(!room.Equals(ctx.Scope)||!scopes.HasLocalPlayer||!lobbyPlayer.Equals(scopes.LocalPlayer))
            return new ViewComponent("Hidden",ComponentKind.Hidden);
        bool live=ctx.Scope.Kind==ScopeKind.Adventure;
        if(live&&run==null)return new ViewComponent("Hidden",ComponentKind.Hidden);
        lobbyActions.Clear();
        var overview=run==null?null:Overview(run);
        var body=new List<ViewComponent>();
        var pageNav=new List<ViewComponent>();
        string footInfo="本局记录",pageInfo="";

        var titleBar=new List<ViewComponent>{GuiControls.Heading("Title",journeyView?"冒险历程":"DPT 记录")};
        if(live)titleBar.Add(LobbyButton("Refresh","刷新",()=>RefreshLive(ctx.Scope)));
        titleBar.Add(LobbyButton("Close","关闭",()=>floating.CloseDetail(live?(journeyView?mapJourney:mapDpt):(journeyView?journeyTool:dptTool),ctx.Scope)));
        var head=new List<ViewComponent>{GuiControls.Row("TitleBar",titleBar.ToArray())};
        if(overview!=null&&overview.IsSuccess&&journeyView&&lobbyBattle=="")
        {
            var tabs=new List<ViewComponent>();
            for(int i=0;i<JourneyTabs.Length;i++)
            {
                string tab=JourneyTabs[i],key="Tab."+i;
                tabs.Add(LobbyChoice(key,tab,journalTab==tab,()=>{journalTab=tab;detailPage=0;}));
            }
            head.Add(GuiControls.Segments("Tabs",tabs.ToArray()));
        }

        if(live&&mapNotice.Length>0)body.Add(GuiControls.Label("Notice",mapNotice));
        if(run==null)
        {
            footInfo="共 "+library.Count+" 份记录";
            if(library.Count>LobbyPageSize)pageInfo=PageText(listPage);
            RenderLibrary(head,body);
            AddPages(pageNav,listPage,(listPage+1)*LobbyPageSize<library.Count,n=>{summaries.Clear();damageByRun.Clear();listPage=n;});
        }
        else
        {
            var result=overview;
            if(result==null||!result.IsSuccess)
            {
                body.Add(GuiControls.Label("Detail/Error",result==null?"记录未读取。":result.Error.Message));
                footInfo="本局记录";
            }
            else
            {
                var data=result.Value;
                body.Add(GuiControls.Label("Identity",Known(run.Mode)+" · "+Known(run.Role)+"　"+data.Status));
                if(lobbyBattle!="")
                {
                    RenderBattle(body,pageNav);
                    footInfo="本场战斗";
                    if(interactions.Count!=0)pageInfo=PageText(interactionPage);
                }
                else if(journeyView)
                {
                    if(journalTab=="关联战斗")
                    {
                        RenderBattles(body,data);
                        footInfo="共 "+data.Battles.Count+" 场战斗";
                        if(data.Battles.Count>LobbyPageSize)pageInfo=PageText(detailPage);
                        AddPages(pageNav,detailPage,(detailPage+1)*LobbyPageSize<data.Battles.Count,n=>detailPage=n);
                    }
                    else if(journalTab=="当前状态")
                    {
                        RenderCurrentState(body,data,run.UpdatedUtc);
                        footInfo="共 "+data.Battles.Count+" 场战斗";
                    }
                    else
                    {
                        RenderTimeline(body,pageNav,run.Id);
                        footInfo="时间线";
                        pageInfo=PageText(detailPage);
                    }
                }
                else
                {
                    RenderDptSummary(body,run.Id);
                    RenderBattles(body,data);
                    footInfo="共 "+data.Battles.Count+" 场战斗";
                    if(data.Battles.Count>LobbyPageSize)pageInfo=PageText(detailPage);
                    AddPages(pageNav,detailPage,(detailPage+1)*LobbyPageSize<data.Battles.Count,n=>detailPage=n);
                }
            }
        }

        bool showBack=live?(member!=""||lobbyBattle!=""):run!=null;
        var footBar=new List<ViewComponent>();
        if(showBack)footBar.Add(LobbyButton("Back","‹ 返回",()=>{
            if(member!="")member="";else if(lobbyBattle!="")lobbyBattle="";else run=null;
        }));
        footBar.Add(GuiControls.Label("FootInfo",footInfo));
        if(pageInfo.Length>0)footBar.Add(GuiControls.Label("PageInfo",pageInfo));
        var foot=new List<ViewComponent>{GuiControls.Row("FootBar",footBar.ToArray())};
        if(pageNav.Count>0)foot.Add(GuiControls.Row("Pages",pageNav.ToArray()));
        return GuiControls.Workspace("LobbyHistory",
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
        if(library.Count==0)
        {
            body.Add(GuiControls.Label("Library/Empty",journeyView?"尚无本人的冒险历程。":"尚无本人的战斗记录。"));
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
                GuiControls.Label("Journey/Header/Role","角色"),
                GuiControls.Label("Journey/Header/Mode","模式"),
                GuiControls.Label("Journey/Header/Status","状态"),
                GuiControls.Label("Journey/Header/Started","起始时间"),
                GuiControls.Label("Journey/Header/Duration","时长"),
                GuiControls.Label("Journey/Header/Stage","层数"),
                GuiControls.Label("Journey/Header/Battles","战斗数"),
                GuiControls.Label("Journey/Header/Action","操作")));
            foreach(var item in page)
            {
                if(!item.Readable){body.Add(GuiControls.Label("Journey/Unreadable/"+item.Id,item.Name+"　"+item.StatusReason));continue;}
                var query=Overview(item);
                if(!query.IsSuccess){body.Add(GuiControls.Label("Journey/Error/"+item.Id,item.Name+"　"+query.Error.Message));continue;}
                var data=query.Value;
                var journal=((IAdventureJournalApi)records).ReadJournal(item.Id,0,1);
                string duration=journal.IsSuccess?Duration(journal.Value.PlayedMilliseconds,journal.Value.PartialDuration):"时长未记录";
                string row="Journey/Row/"+item.Id;
                body.Add(GuiControls.TableRow(row,
                    GuiControls.Label(row+"/Role",Known(item.Role)),
                    GuiControls.Label(row+"/Mode",Known(item.Mode)),
                    GuiControls.Label(row+"/Status",Known(data.Status)),
                    GuiControls.Label(row+"/Started",TimeLabel(data.StartedUtc)),
                    GuiControls.Label(row+"/Duration",duration),
                    GuiControls.Label(row+"/Stage",Known(data.Stage)),
                    GuiControls.Label(row+"/Battles",data.Battles.Count.ToString()),
                    LobbyChoice("Run."+item.Id,"查看",viewedRun==item.Id,()=>{viewedRun=item.Id;run=item;detailPage=0;journalTab="时间线";})));
            }
            return;
        }
        head.Add(GuiControls.TableRow("Dpt/Header",
            GuiControls.Label("Dpt/Header/Mode","模式"),
            GuiControls.Label("Dpt/Header/Status","状态"),
            GuiControls.Label("Dpt/Header/Members","队伍成员"),
            GuiControls.Label("Dpt/Header/Best","最强一击"),
            GuiControls.Label("Dpt/Header/Dpt","队伍 DPT"),
            GuiControls.Label("Dpt/Header/Mvp","MVP"),
            GuiControls.Label("Dpt/Header/Action","操作")));
        foreach(var item in page)
        {
            if(!item.Readable){body.Add(GuiControls.Label("Dpt/Unreadable/"+item.Id,item.Name+"　"+item.StatusReason));continue;}
            var query=Overview(item);
            if(!query.IsSuccess){body.Add(GuiControls.Label("Dpt/Error/"+item.Id,item.Name+"　"+query.Error.Message));continue;}
            var data=query.Value;
            var damage=DamageFields(item.Id);
            string row="Dpt/Row/"+item.Id;
            body.Add(GuiControls.TableRow(row,
                GuiControls.Label(row+"/Mode",Known(item.Mode)+"\n"+TimeLabel(data.StartedUtc)),
                GuiControls.Label(row+"/Status",Known(data.Status)),
                GuiControls.Label(row+"/Members",damage.Members),
                GuiControls.Label(row+"/Best",damage.Best),
                GuiControls.Label(row+"/Dpt",damage.Dpt),
                GuiControls.Label(row+"/Mvp",damage.Mvp),
                LobbyChoice("Run."+item.Id,"查看",viewedRun==item.Id,()=>{viewedRun=item.Id;run=item;detailPage=0;journalTab="时间线";})));
            if(damage.Error.Length>0)body.Add(GuiControls.Label("Dpt/Evidence/"+item.Id,damage.Error));
        }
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
            GuiControls.Label("Battle/Header/Action","操作")));
        for(int i=0;i<page.Length;i++)
        {
            var battle=page[i];
            string row="Battle/Row/"+battle.Id;
            body.Add(GuiControls.TableRow(row,
                GuiControls.Label(row+"/Number","第 "+(start+i+1)+" 场"),
                GuiControls.Label(row+"/Started",TimeLabel(battle.StartedUtc)),
                GuiControls.Label(row+"/Stage",Known(battle.Stage)),
                LobbyButton("Battle."+battle.Id,"查看 DPT",()=>lobbyBattle=battle.Id)));
        }
    }

    private void RenderTimeline(List<ViewComponent> body,List<ViewComponent> pageNav,string recordId)
    {
        var journal=((IAdventureOverviewApi)records).ReadTimeline(recordId,detailPage*LobbyPageSize,LobbyPageSize);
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
                battleId!=""?LobbyButton("Event."+suffix,"查看 DPT",()=>lobbyBattle=battleId):GuiControls.Label(row+"/Action","—")));
            if(changes.Length>0)body.Add(GuiControls.Label(row+"/Changes",changes));
        }
        AddPages(pageNav,detailPage,journal.Value.HasMore,n=>detailPage=n);
    }

    private void RenderCurrentState(List<ViewComponent> body,AdventureRunSummary overview,string updatedUtc)
    {
        body.Add(GuiControls.TableRow("State/Progress/Header",
            GuiControls.Label("State/Progress/Header/Stage","最近记录的层数"),
            GuiControls.Label("State/Progress/Header/Battles","已记录战斗"),
            GuiControls.Label("State/Progress/Header/Updated","更新时间")));
        body.Add(GuiControls.TableRow("State/Progress/Row",
            GuiControls.Label("State/Progress/Row/Stage",Known(overview.Stage)),
            GuiControls.Label("State/Progress/Row/Battles",overview.Battles.Count.ToString()),
            GuiControls.Label("State/Progress/Row/Updated",TimeLabel(updatedUtc))));
        body.Add(GuiControls.TableRow("State/Assets/Header",
            GuiControls.Label("State/Assets/Header/Deck","牌组"),
            GuiControls.Label("State/Assets/Header/Relics","遗物"),
            GuiControls.Label("State/Assets/Header/Blessings","祝福"),
            GuiControls.Label("State/Assets/Header/Wallet","金币")));
        // The current run snapshot has Wallet, DeckSize and EquippedRelics only. Blessings stay
        // unrecorded; do not invent a count or a content list.
        body.Add(GuiControls.TableRow("State/Assets/Row",
            GuiControls.Label("State/Assets/Row/Deck",CountText(overview.DeckSize," 张")),
            GuiControls.Label("State/Assets/Row/Relics",CountText(overview.EquippedRelics," 件")),
            GuiControls.Label("State/Assets/Row/Blessings","未记录"),
            GuiControls.Label("State/Assets/Row/Wallet",CountText(overview.Wallet,""))));
    }

    private void RenderBattle(List<ViewComponent> body,List<ViewComponent> pageNav)
    {
        if(run==null)return;
        var stats=records.QueryContributions(run.Id,new ContributionRange(lobbyBattle),ContributionGroup.Player);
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
            if(member!="")
            {
                var row=data.Rows.FirstOrDefault(r=>r.Id==member);
                if(row==null)body.Add(GuiControls.Label("Member/Missing","未找到该成员的贡献记录。"));
                else RenderMemberDetail(body,row,team);
            }
            else if(data.Rows.Count==0)body.Add(GuiControls.Label("Members/Empty","本场没有成员伤害记录。"));
            else RenderMembers(body,data,team);
        }
        var key=(run.Id,lobbyBattle,run.LastSequence);
        if(interactionKey!=key&&records is IBattleInteractionHistory history)
        {
            var read=history.ReadBattleInteractions(run.Id,lobbyBattle,run.LastSequence);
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
        :GuiControls.Progress(key,((double)total/team).ToString("P1"),(double)total/team);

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
                LobbyButton("Member."+row.Id,"查看",()=>member=row.Id)));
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
