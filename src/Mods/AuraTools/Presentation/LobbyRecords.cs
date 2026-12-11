using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal sealed partial class RecordsPanel
{
    private const int LobbyPageSize=5;
    private ViewRegistration lobbyPanel=null!,mapPanel=null!;
    private GuiRegistration mapDpt=null!,mapJourney=null!;
    private GuiRegistration dptTool=null!,journeyTool=null!;
    private IGuiFloatingApi floating=null!;
    private ScopeRef? room;
    private OwnerRef? lobbyPlayer;
    private bool journeyView,originals;
    private string mapNotice="";
    private RecordInfo? run;
    private HistoricalAdventure? original;
    private string journalTab="时间线",lobbyBattle="",member="";
    private int listPage,detailPage,interactionPage;
    private (string Record,string Battle,long End)? interactionKey;
    private IReadOnlyList<RecordObservation> interactions=Array.Empty<RecordObservation>();
    private IReadOnlyList<RecordInfo> library=Array.Empty<RecordInfo>();
    private readonly Dictionary<string,Action> lobbyActions=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Result<AdventureRunSummary>> summaries=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Result<AdventureDamageEvidence>> damageByRun=new(StringComparer.Ordinal);
    private Result<Unit> RegisterLobby(IGuiApi gui)
    {
        floating=(IGuiFloatingApi)gui;
        var detail=views.RegisterView(new ViewDefinition("LobbyRecordDetail","1",ScopeKind.Lobby,new MountSpec(ViewSurface.FloatingDetail,ViewRect.Fill)),
            LobbyRender,(ctx,action)=>{
                if(!room.Equals(ctx.Scope)||!scopes.HasLocalPlayer||!lobbyPlayer.Equals(scopes.LocalPlayer)||!lobbyActions.TryGetValue(action.Key,out var work))
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"记录小窗已改变。");
                work();return views.Refresh(lobbyPanel);
            });
        if(!detail.IsSuccess)return Result<Unit>.Failure(detail.Error);lobbyPanel=detail.Value;handles.Add(lobbyPanel);
        var dpt=gui.Register(new GuiEntry("LobbyDpt","DPT 记录",10,"AuraTools/Gui.damage-statistics","LobbyRecordDetail",LeaveLobbyRecords),c=>OpenLobbyRecords(c.Scope,false),_=>scopes.HasLocalPlayer);
        if(!dpt.IsSuccess)return Result<Unit>.Failure(dpt.Error);dptTool=dpt.Value;
        var journey=gui.Register(new GuiEntry("LobbyJourney","冒险历程",20,"AuraTools/Gui.adventure-archive","LobbyRecordDetail",LeaveLobbyRecords),c=>OpenLobbyRecords(c.Scope,true),_=>scopes.HasLocalPlayer);
        if(!journey.IsSuccess)return Result<Unit>.Failure(journey.Error);journeyTool=journey.Value;
        return Result<Unit>.Success(Unit.Value);
    }
    // Only one floating detail can be active. Both hosts reuse the reader, never a historical
    // selection. Opening a map detail resolves the actual running record for this player.
    private Result<Unit> RegisterMapRecords(IGuiApi gui)
    {
        var detail=views.RegisterView(new ViewDefinition("MapRecordDetail","1",ScopeKind.Adventure,new MountSpec(ViewSurface.FloatingDetail,ViewRect.Fill)),
            LobbyRender,(ctx,action)=>{
                if(!room.Equals(ctx.Scope)||!scopes.HasLocalPlayer||!lobbyPlayer.Equals(scopes.LocalPlayer)||!lobbyActions.TryGetValue(action.Key,out var work))
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"本局记录已改变。");
                work();return views.Refresh(mapPanel);
            });
        if(!detail.IsSuccess)return Result<Unit>.Failure(detail.Error);
        mapPanel=detail.Value;handles.Add(mapPanel);
        var dpt=gui.Register(new GuiMapTool("MapDpt","本局 DPT",10,"AuraTools/Gui.damage-statistics","MapRecordDetail",LeaveLobbyRecords),
            c=>OpenMapRecords(c.Scope,false),c=>scopes.HasLocalPlayer&&tools.On(c.Scope,"Statistics"));
        if(!dpt.IsSuccess)return Result<Unit>.Failure(dpt.Error);mapDpt=dpt.Value;
        var journey=gui.Register(new GuiMapTool("MapJourney","本局冒险历程",20,"AuraTools/Gui.adventure-archive","MapRecordDetail",LeaveLobbyRecords),
            c=>OpenMapRecords(c.Scope,true),_=>scopes.HasLocalPlayer);
        if(!journey.IsSuccess)return Result<Unit>.Failure(journey.Error);mapJourney=journey.Value;
        return Result<Unit>.Success(Unit.Value);
    }
    private Result<Unit> OpenMapRecords(ScopeRef scope,bool journey)
    {
        var book=records.StartRecording(scope,scopes.LocalPlayer);
        if(!book.IsSuccess)return Result<Unit>.Failure(book.Error);
        LeaveLobbyRecords();room=scope;lobbyPlayer=scopes.LocalPlayer;journeyView=journey;run=book.Value;
        return views.Refresh(mapPanel);
    }
    private Result<Unit> OpenLobbyRecords(ScopeRef scope,bool journey)
    {
        var list=records.ListRecords();if(!list.IsSuccess)return Result<Unit>.Failure(list.Error);
        LeaveLobbyRecords();room=scope;lobbyPlayer=scopes.LocalPlayer;journeyView=journey;library=list.Value;return views.Refresh(lobbyPanel);
    }
    private void LeaveLobbyRecords()
    {
        interactionKey=null;interactions=Array.Empty<RecordObservation>();
        room=null;lobbyPlayer=null;mapNotice="";run=null;original=null;originals=false;lobbyBattle=member="";journalTab="时间线";listPage=detailPage=0;
        library=Array.Empty<RecordInfo>();lobbyActions.Clear();summaries.Clear();damageByRun.Clear();if(lobbyPanel!=null)views.Refresh(lobbyPanel);if(mapPanel!=null)views.Refresh(mapPanel);
    }
    private Result<AdventureRunSummary> Overview(RecordInfo item)
    {
        if(!summaries.TryGetValue(item.Id,out var value))
            summaries[item.Id]=value=((IAdventureEvidenceApi)records).ReadRunSummary(item.Id);
        return value;
    }
    private string DamageLine(RecordInfo item,bool members)
    {
        if(!damageByRun.TryGetValue(item.Id,out var result))
            damageByRun[item.Id]=result=((IAdventureEvidenceApi)records).ReadDamageEvidence(item.Id);
        if(!result.IsSuccess)return result.Error.Message;
        var evidence=result.Value;
        var players=evidence.Players;
        string team=members?"队伍 "+string.Join("、",players.Rows.Where(r=>r.Id!="Unattributed").Select(r=>r.Id))+"　":"";
        long? best=evidence.Hits.Select(h=>(long?)h.HealthLost+h.ShieldAbsorbed).Max();
        var ranking=score(players);
        string mvp;
        if(!ranking.IsSuccess)mvp=ranking.Error.Message;
        else
        {
            var name=ranking.Value;
            if(name!=null)mvp=name;
            else
            {
                // Same summary as the capability call; a failed read above still shows its own error only.
                var reason=DamageHistoryScore.Missing(players);
                mvp=reason==null?"—":"—（"+reason+"）";
            }
        }
        return team+"最强一击 "+(best?.ToString()??"—")+"　队伍 DPT "+Rate(players.Team.OutputDpt)+"　MVP "+mvp;
    }
    private static string Known(string? text)=>string.IsNullOrWhiteSpace(text)?"未记录":text!;
    private static string Rate(double? n)=>n?.ToString("0.##",CultureInfo.CurrentCulture)??"—";
    private static string Duration(long? ms,bool partial)
    {
        if(!ms.HasValue)return "时长未记录";
        var elapsed=TimeSpan.FromMilliseconds(ms.Value);
        return (partial?"已记录游玩时间 ":"有效游玩时间 ")+$"{(long)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }
    private static string TimeLabel(string utc)=>DateTimeOffset.TryParse(utc,out var time)?time.ToLocalTime().ToString("yyyy-MM-dd HH:mm"):Known(utc);
    private ViewComponent LobbyButton(string id,string title,Action work)
    {lobbyActions[id]=work;return new ViewComponent(id,ComponentKind.Button,title);}
    private static string DescribeInteraction(RecordObservation e)
    {
        string name=e.Detail switch
        {
            "Joined"=>"入场","Control"=>"控制变化","Restored"=>"恢复控制","Action"=>"行动","Skipped"=>"跳过",
            "Available"=>"生成","Claimed"=>"领取","TimedOut"=>"超时","Settling"=>"结算中","Cancelled"=>"取消",
            "Automatic"=>"自动选择","Random"=>"取消后随机","NeedsReconciliation"=>"待核对","Selected"=>"已选择","Empty"=>"无候选",_=>e.Detail.StartsWith("Exit/",StringComparison.Ordinal)?"离场 · "+e.Detail.Substring(5):e.Detail
        };
        if(e.Kind==RecordObservationKind.CompanionChange)
            return name+"　"+e.Source+"　归属 "+Known(e.OriginalOwner??"")+"　控制 "+Known(e.Controller??"")+
                (string.IsNullOrEmpty(e.Executor)?"":"　执行 "+e.Executor)+(e.Target.Length==0?"":"　→ "+e.Target);
        if(e.Kind==RecordObservationKind.ShieldClaim)
            return "限时护盾　"+name+"　"+e.Target+(string.IsNullOrEmpty(e.Executor)?"":"　→ "+e.Executor+"　护盾 "+e.ShieldAfter);
        return e.Source+"　"+name+(e.Target.Length==0?"":"　"+e.Target)+(string.IsNullOrEmpty(e.CardInstance)?"":"　原件 "+e.CardInstance);
    }
    private ViewComponent LobbyRender(ViewContext ctx)
    {
        if(!room.Equals(ctx.Scope)||!scopes.HasLocalPlayer||!lobbyPlayer.Equals(scopes.LocalPlayer))return new ViewComponent("Hidden",ComponentKind.Hidden);
        bool live=ctx.Scope.Kind==ScopeKind.Adventure;
        if(live&&run==null)return new ViewComponent("Hidden",ComponentKind.Hidden);
        lobbyActions.Clear();
        var lines=new List<ViewComponent>();int labels=0;
        void Label(string value)=>lines.Add(new ViewComponent("Text"+labels++,ComponentKind.Text,value));
        void Button(string key,string title,Action work)=>lines.Add(LobbyButton(key,title,work));
        void Pages(int index,bool more,Action<int> set)
        {
            var nav=new List<ViewComponent>();if(index>0)nav.Add(LobbyButton("Prev","上一页",()=>set(index-1)));
            if(more)nav.Add(LobbyButton("Next","下一页",()=>set(index+1)));
            if(nav.Count>0)lines.Add(new ViewComponent("Pages",ComponentKind.Row,children:nav));
        }
        if(live&&mapNotice.Length>0)Label(mapNotice);
        var old=records as IHistoricalAdventureJournalApi;
        if(run==null&&original==null)
        {
            if(journeyView&&old!=null)Button("Source",originals?"查看当前记录":"查看原 MOD 历程",()=>{originals=!originals;listPage=0;});
            if(originals&&old!=null)
            {
                var list=old.ListHistoricalAdventures(listPage*LobbyPageSize,LobbyPageSize);
                if(!list.IsSuccess)Label(list.Error.Message);
                else
                {
                    foreach(var item in list.Value.Items)
                        Button("Old."+item.Id,TimeLabel(item.StartedUtc)+"　"+Known(item.Role)+" · "+Known(item.Mode)+"\n"+Known(item.Result)+"　"+Duration(item.PlayedMilliseconds,item.PartialDuration)+"　"+Known(item.Stage),
                            ()=>{original=item;journalTab="时间线";detailPage=0;});
                    if(list.Value.Notice!="")Label(list.Value.Notice);
                    if(list.Value.Items.Count==0)Label("未找到本人的原 MOD 冒险历程。");
                    Pages(listPage,list.Value.HasMore,n=>listPage=n);
                }
            }
            else
            {
                if(library.Count==0)Label(journeyView?"尚无本人的冒险历程。":"尚无本人的战斗记录。");
                foreach(var item in library.Skip(listPage*LobbyPageSize).Take(LobbyPageSize))
                {
                    if(!item.Readable){Label(item.Name+"　"+item.StatusReason);continue;}
                    var query=Overview(item);if(!query.IsSuccess){Label(item.Name+"　"+query.Error.Message);continue;}
                    var data=query.Value;string title=Known(item.Mode)+"　"+data.Status+"　"+TimeLabel(data.StartedUtc);
                    if(journeyView)
                    {
                        var journal=((IAdventureJournalApi)records).ReadJournal(item.Id,0,1);
                        title+="\n"+Known(item.Role)+"　"+(journal.IsSuccess?Duration(journal.Value.PlayedMilliseconds,journal.Value.PartialDuration):"时长未记录")+"　层数 "+Known(data.Stage)+"　"+data.Battles.Count+" 场战斗";
                    }
                    else title+="\n"+DamageLine(item,true);
                    Button("Run."+item.Id,title,()=>{run=item;detailPage=0;journalTab="时间线";});
                }
                Pages(listPage,(listPage+1)*LobbyPageSize<library.Count,n=>{summaries.Clear();damageByRun.Clear();listPage=n;});
            }
        }
        else if(original!=null&&old!=null)
        {
            Label(Known(original.Role)+" · "+Known(original.Mode)+"　"+Known(original.Status)+"　"+Duration(original.PlayedMilliseconds,original.PartialDuration));
            Tabs(new[]{"时间线","当前状态","关联战斗"});
            if(journalTab=="关联战斗")Label("此旧档未保存可核对的战斗记录引用。");
            else
            {
                var result=journalTab=="时间线"?old.ReadHistoricalEvents(original.Id,detailPage*LobbyPageSize,LobbyPageSize):old.ReadHistoricalSnapshots(original.Id,detailPage*LobbyPageSize,LobbyPageSize);
                if(!result.IsSuccess)Label(result.Error.Message);
                else{foreach(var item in result.Value.Items){Label(TimeLabel(item.TimeUtc)+"　"+item.Title+"　"+item.Detail);
                    foreach(var asset in item.Inventory)Label(asset.Name+" ×"+asset.Count);}
                    if(result.Value.Items.Count==0)Label("此页没有已保存的记录。");
                    Pages(detailPage,result.Value.HasMore,n=>detailPage=n);}
            }
        }
        else if(run!=null)
        {
            var result=Overview(run);
            if(!result.IsSuccess)Label(result.Error.Message);
            else
            {
                var overview=result.Value;
                Label(Known(run.Mode)+" · "+Known(run.Role)+"　"+overview.Status);
                if(lobbyBattle!="")
                {
                    var stats=records.QueryContributions(run.Id,new ContributionRange(lobbyBattle),ContributionGroup.Player);
                    if(!stats.IsSuccess)Label(stats.Error.Message);else Damage(stats.Value);
                    var key=(run.Id,lobbyBattle,run.LastSequence);
                    if(interactionKey!=key&&records is IBattleInteractionHistory history)
                    {
                        var read=history.ReadBattleInteractions(run.Id,lobbyBattle,run.LastSequence);
                        interactionPage=0;interactions=read.IsSuccess?read.Value:Array.Empty<RecordObservation>();
                        if(read.IsSuccess)interactionKey=key;else Label(read.Error.Message);
                    }
                    if(interactions.Count!=0)
                    {
                        Label("战斗历程 · 本人视角");
                        foreach(var e in interactions.Skip(interactionPage*LobbyPageSize).Take(LobbyPageSize))Label(DescribeInteraction(e));
                        Pages(interactionPage,(interactionPage+1)*LobbyPageSize<interactions.Count,n=>interactionPage=n);
                    }
                }
                else if(journeyView)
                {
                    Tabs(new[]{"时间线","当前状态","关联战斗"});
                    if(journalTab=="关联战斗")Battles(overview);
                    else if(journalTab=="当前状态")
                    {
                        Label("最近记录的层数 "+Known(overview.Stage)+"　已记录战斗 "+overview.Battles.Count+"　"+TimeLabel(run.UpdatedUtc));
                        Label("金币 "+Known(overview.Wallet?.ToString())+"　牌组 "+Known(overview.DeckSize?.ToString())+"　装备遗物 "+Known(overview.EquippedRelics?.ToString()));
                    }
                    else
                    {
                        var journal=((IAdventureOverviewApi)records).ReadTimeline(run.Id,detailPage*LobbyPageSize,LobbyPageSize);
                        if(!journal.IsSuccess)Label(journal.Error.Message);
                        else
                        {
                            Label(Duration(journal.Value.PlayedMilliseconds,journal.Value.PartialDuration));
                            foreach(var evt in journal.Value.Entries)
                            {
                                string when=TimeLabel(evt.TimeUtc)+"　"+evt.Title+"　"+evt.Choice;
                                if(evt.BattleId!="")Button("Event."+evt.BattleId,when+"　查看 DPT",()=>lobbyBattle=evt.BattleId);
                                else Label(when);
                            }
                            if(journal.Value.Entries.Count==0)Label("此档没有时间线条目。");
                            Pages(detailPage,journal.Value.HasMore,n=>detailPage=n);
                        }
                    }
                }
                else {Label(DamageLine(run,false));Battles(overview);}
            }
        }
        void Tabs(string[] names)=>lines.Add(new ViewComponent("Tabs",ComponentKind.Row,children:names.Select((tab,i)=>
            LobbyButton("Tab."+i,tab==journalTab?"● "+tab:tab,()=>{journalTab=tab;detailPage=0;}))));
        void Battles(AdventureRunSummary summary)
        {
            if(summary.Battles.Count==0)Label("此档没有可关联的战斗。");
            int first=detailPage*LobbyPageSize;
            foreach(var b in summary.Battles.Skip(first).Take(LobbyPageSize))
                Button("Battle."+b.Id,"第 "+(++first)+" 场　"+TimeLabel(b.StartedUtc)+"　查看 DPT",()=>lobbyBattle=b.Id);
            Pages(detailPage,(detailPage+1)*LobbyPageSize<summary.Battles.Count,n=>detailPage=n);
        }
        void Damage(ContributionSummary data)
        {
            long team=data.Team.HealthLost+data.Team.ShieldAbsorbed;
            Label("已开始 "+data.Team.StartedRounds+" 回合　总伤害 "+team+"　队伍 DPT "+Rate(data.Team.OutputDpt));
            if(member!="")
            {
                var row=data.Rows.FirstOrDefault(r=>r.Id==member);
                if(row!=null)Label(row.Id+"　生命伤害 "+row.HealthLost+"　破盾 "+row.ShieldAbsorbed+"　"+Format(row));
                return;
            }
            foreach(var r in data.Rows)
            {
                long total=r.HealthLost+r.ShieldAbsorbed;
                Button("Member."+r.Id,(r.Id=="Unattributed"?"归属未知":r.Id)+"　伤害 "+total+"　DPT "+Rate(r.OutputDpt)+"　占比 "+
                    (team==0?"—":((double)total/team).ToString("P1")),()=>member=r.Id);
            }
        }
        var head=new List<ViewComponent>{new ViewComponent("Title",ComponentKind.Text,journeyView?"冒险历程":"DPT 记录")};
        if(live)head.Add(LobbyButton("Refresh","刷新",()=>{interactionKey=null;summaries.Clear();damageByRun.Clear();var book=records.StartRecording(ctx.Scope,scopes.LocalPlayer);if(book.IsSuccess){run=book.Value;mapNotice="";}else mapNotice="刷新失败，仍显示上次记录。"+book.Error.Message;}));
        if(live?member!=""||lobbyBattle!="":run!=null||original!=null||originals)head.Add(LobbyButton("Back","‹ 返回",()=>{
            if(member!="")member="";else if(lobbyBattle!="")lobbyBattle="";else if(original!=null)original=null;else if(run!=null)run=null;else originals=false;
        }));
        head.Add(LobbyButton("Close","关闭",()=>floating.CloseDetail(live?(journeyView?mapJourney:mapDpt):(journeyView?journeyTool:dptTool),ctx.Scope)));
        return new ViewComponent("LobbyHistory",ComponentKind.Column,children:new[]{new ViewComponent("Head",ComponentKind.Row,children:head),
            new ViewComponent("Lines",ComponentKind.Scroll,children:lines)});
    }
}
