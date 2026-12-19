using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal sealed partial class RecordsPanel
{
    private ViewRegistration battlePanel=null!;
    private GuiRegistration combatDpt=null!,combatJourney=null!;
    private IDisposable? activity;
    private bool history,extended,pinned,liveDirty;
    private AdventureJournalEntry? focusEvent;
    private string range="",roundKey="",notice="";
    private int memberPage;

    private Result<Unit> RegisterBattleRecords(IGuiApi gui)
    {
        var detail=views.RegisterView(new ViewDefinition("BattleRecordDetail","1",ScopeKind.Battle,
            new MountSpec(ViewSurface.FloatingDetail,ViewRect.Fill)),SceneReader,(ctx,action)=>
        {
            if(!room.Equals(ctx.Scope)||!scopes.HasLocalPlayer||!lobbyPlayer.Equals(scopes.LocalPlayer)||
                !lobbyActions.TryGetValue(action.Key,out var work))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"本场记录已改变。");
            work();return views.Refresh(battlePanel);
        });
        if(!detail.IsSuccess)return Result<Unit>.Failure(detail.Error);
        battlePanel=detail.Value;handles.Add(battlePanel);
        foreach(bool journey in new[]{false,true})
        {
            var entry=gui.Register(new GuiEntry(journey?"BattleJourney":"BattleDpt",journey?"冒险历程":"DPT 统计",
                journey?20:10,journey?"Book":"Dpt","BattleRecordDetail",LeaveLobbyRecords,"Core/BattleToolbox",ScopeKind.Battle),
                c=>OpenMapRecords(c.Scope,journey),_=>scopes.HasLocalPlayer);
            if(!entry.IsSuccess)return Result<Unit>.Failure(entry.Error);
            if(journey)combatJourney=entry.Value;else combatDpt=entry.Value;
        }
        return Result<Unit>.Success(Unit.Value);
    }

    private Result<Unit> StartLive(ScopeRef scope)
    {
        var handle=scope.Kind==ScopeKind.Battle?battlePanel:mapPanel;
        range=scope.Kind==ScopeKind.Battle?"Fight":"Run";liveDirty=true;
        if(records is IRecordActivityApi source)
        {
            var watch=source.ObserveActivity(scope,scopes.LocalPlayer,journeyView,()=>
            {
                if(!room.Equals(scope)||history||!scopes.HasLocalPlayer||!lobbyPlayer.Equals(scopes.LocalPlayer))return;
                liveDirty=true;views.Refresh(handle);
            });
            if(watch.IsSuccess)activity=watch.Value;
        }
        return views.Refresh(handle);
    }

    private ViewComponent SceneReader(ViewContext ctx)
    {
        var scope=ctx.Scope;
        if(!room.Equals(scope)||!scopes.HasLocalPlayer||!lobbyPlayer.Equals(scopes.LocalPlayer))
            return new ViewComponent("Hidden",ComponentKind.Hidden);
        if(extended&&scope.Kind==ScopeKind.Lobby&&run!=null)return LobbyRender(ctx);
        bool combat=scope.Kind==ScopeKind.Battle,live=combat||scope.Kind==ScopeKind.Adventure;
        if(live&&!history&&liveDirty){RefreshLive(scope);liveDirty=false;}
        lobbyActions.Clear();
        var tool=combat?(journeyView?combatJourney:combatDpt):live?(journeyView?mapJourney:mapDpt):(journeyView?journeyTool:dptTool);
        lobbyActions["Close"]=()=>floating.CloseDetail(tool,scope);
        lobbyActions["Back"]=()=>
        {
            notice="";
            if(member!=""){member="";return;}
            if(lobbyBattle!=""){lobbyBattle="";return;}
            if(focusEvent!=null){focusEvent=null;return;}
            if(history||!live)
            {
                if(run!=null){run=null;detailPage=0;return;}
                history=false;liveDirty=true;return;
            }
            floating.CloseDetail(tool,scope);
        };
        lobbyActions["History"]=()=>
        {
            history=true;run=null;pinned=false;listPage=detailPage=0;notice="";member=lobbyBattle="";
            focusEvent=null;ReloadLibrary();
        };
        lobbyActions["Refresh"]=()=>{if(live&&!history)liveDirty=true;else RefreshLobbyView(scope,false);};
        lobbyActions["Details"]=()=>{extended=true;member=lobbyBattle="";};
        lobbyActions["StartTemp"]=()=>
        {
            var start=records.BeginTemporaryDpt(scope,scopes.LocalPlayer);
            notice=start.IsSuccess?"":start.Error.Message;
            liveDirty=true;range="Fight";
        };
        lobbyActions["StopTemp"]=()=>
        {
            var stop=records.EndTemporaryDpt(scope,scopes.LocalPlayer);
            notice=stop.IsSuccess?"":stop.Error.Message;
            liveDirty=true;pinned=false;
        };
        SceneSheet content;
        if(run==null)content=live&&!history?MissingRecord(combat):HistoryList(live);
        else if(journeyView&&run.Temporary)content=MissingRecord(combat);
        else if(journeyView&&lobbyBattle=="")content=JourneySheet(run,scope,live&&!history);
        else content=ScoreSheet(run,combat&&!history,live&&!history);
        return ViewComponent.SceneWindow(content);
    }

    private SceneSheet MissingRecord(bool combat)
    {
        bool invite=combat&&!journeyView;
        var s=new SceneSheet(468,296,journeyView?"冒险历程":"DPT 统计",journeyView?"Book":"Dpt");
        s.Label(invite?"本场尚未开启统计":"本局暂无可读取的记录",20,80,428,48,24,SceneInk.Gold,0);
        s.Label(notice!=""?notice:invite?"从现在起记录，收起后继续。战斗结束后自动清除。":
            journeyView?"需要个人历程记录，临时统计不包含历程。":"记录未开启或还没有可读数据。",32,129,404,77,20,SceneInk.Soft,0);
        s.Button("History","查看历史",20,232,194,44);
        s.Button(invite?"StartTemp":"Refresh",invite?"开启本场统计":"重新读取",225,232,223,44,SceneStyle.Primary);
        return s;
    }

    private SceneSheet HistoryList(bool back)
    {
        var s=new SceneSheet(594,460,journeyView?"历史冒险历程":"历史 DPT",journeyView?"Book":"Dpt",back:back);
        listPage=Math.Min(listPage,Math.Max(0,(library.Count-1)/5));
        s.Label(listPage==0?"最近 5 局":"更早的冒险",24,65,204,36,19,SceneInk.Soft);
        bool battleHistory=room?.Kind==ScopeKind.Battle;
        s.Label(journeyView?"关卡    ·    历时":battleHistory?"最高一击   ·   队伍 DPT":"最高一击   ·   队伍 DPT   ·   MVP",235,65,333,36,18,SceneInk.Gold,1);
        if(library.Count==0)s.Label(libraryError.Length==0?"还没有历史记录":libraryError,25,136,544,130,22,SceneInk.Soft,0);
        int i=0;
        foreach(var record in library.Skip(listPage*5).Take(5))
        {
            string key="Run"+i;int y=105+i++*57;
            s.Row(y,52,record.Readable?key:"");
            if(record.Readable)lobbyActions[key]=()=>{SelectLibraryRecord(record);range="Run";memberPage=0;};
            s.Label(SafeText(record.Role,SafeText(record.Name,"冒险记录")),31,y,200,29,20);
            s.Label(TimeLabel(record.UpdatedUtc),31,y+26,200,23,16,SceneInk.Soft);
            string value="无法读取";
            if(record.Readable)
            {
                if(journeyView)
                {
                    var summary=Overview(record);
                    value=summary.IsSuccess?Known(summary.Value.Stage)+"   ·   "+DurationFor(record,summary.Value):"未核实";
                }
                else
                {
                    var fields=DamageFields(record.Id,!battleHistory);
                    value=fields.Best.Split('\n')[0]+"     ·     "+fields.Dpt+(battleHistory?"":"     ·     "+fields.Mvp);
                }
            }
            s.Label(value,228,y+2,320,48,20,SceneInk.Gold,1);
            if(record.Readable)s.Label("›",550,y,23,50,24,SceneInk.Gold,0);
        }
        Pages(s,399,listPage,(listPage+1)*5<library.Count,n=>{listPage=n;summaries.Clear();damageByRun.Clear();});
        return s;
    }

    private void Pages(SceneSheet sheet,int y,int page,bool more,Action<int> change)
    {
        int w=sheet.Width;
        sheet.Button("Previous","‹",20,y,50,40,enabled:page>0,size:28);
        sheet.Label("第 "+(page+1)+" 页",76,y,w-152,40,19,SceneInk.Soft,0);
        sheet.Button("Next","›",w-70,y,50,40,enabled:more,size:28);
        lobbyActions["Previous"]=()=>change(Math.Max(0,page-1));
        lobbyActions["Next"]=()=>change(page+1);
    }

    private SceneSheet JourneySheet(RecordInfo record,ScopeRef scope,bool live)
    {
        if(focusEvent is {} item)
        {
            var detail=new SceneSheet(466,383,"历程详情","Book",back:true);
            detail.Label(Known(item.Title),24,70,418,44,24,SceneInk.Gold);
            detail.Label(TimeLabel(item.TimeUtc),24,114,418,32,18,SceneInk.Soft);
            var lines=new List<string>();
            if(!string.IsNullOrWhiteSpace(item.Choice))lines.Add(item.Choice.StartsWith("目标 ",StringComparison.Ordinal)?"已为目标卡牌附魔":item.Choice);
            if(item.WalletBefore.HasValue&&item.WalletAfter.HasValue)lines.Add($"金币   {item.WalletBefore} → {item.WalletAfter}");
            foreach(var v in item.Changes)lines.Add(AssetTitle(v.Container,v.Definition,scope)+"   "+v.Before+" → "+v.After);
            detail.Label(lines.Count==0?"未记录更多变动":string.Join("\n",lines),24,154,418,150,20);
            if(item.BattleId.Length>0)
            {
                lobbyActions["Score"]=()=>{lobbyBattle=item.BattleId;memberPage=0;};
                detail.Footer("Score","查看战斗统计");
            }
            else detail.Footer("BackToList","返回历程");
            lobbyActions["BackToList"]=lobbyActions["Back"];
            return detail;
        }
        bool fight=live&&scope.Kind==ScopeKind.Battle;
        int rows=fight?4:5;
        var s=new SceneSheet(496,fight?407:476,"冒险历程","Book",back:!live);
        bool more=false;
        if(records is IAdventureOverviewApi journal)
        {
            var data=journal.ReadTimeline(record.Id,detailPage*rows,rows);
            if(data.IsSuccess)
            {
                more=data.Value.HasMore;
                s.Label(fight?"战斗中":live?"本局历程":"历史历程",23,65,175,38,21,SceneInk.Gold);
                s.Label("有效时长  "+Duration(data.Value.PlayedMilliseconds,data.Value.PartialDuration),194,65,278,38,19,SceneInk.Soft,1);
                int i=0;
                foreach(var evt in data.Value.Entries)
                {
                    string key="Event"+TimelineKey(evt)+"."+i;
                    int y=109+i++*58;s.Row(y,53,key);
                    s.Label("◆",27,y,25,53,16,SceneInk.Gold,0);
                    s.Label(Known(evt.Title),59,y,267,53,21);
                    var stamp=TimeLabel(evt.TimeUtc);
                    s.Label((stamp.Length>=16?stamp.Substring(11,5):stamp)+"   ›",330,y,131,53,19,SceneInk.Soft,1);
                    lobbyActions[key]=()=>focusEvent=evt;
                }
                if(i==0)s.Label("本局尚未采集个人历程",22,130,452,88,21,SceneInk.Soft,0);
            }
            else s.Label("个人历程暂不可用",22,130,452,88,21,SceneInk.Soft,0);
        }
        Pages(s,s.Height-59,detailPage,more,n=>detailPage=n);
        if(!live&&scope.Kind==ScopeKind.Lobby)s.Button("Details","完整记录",87,s.Height-59,109,40,size:17);
        if(live)s.Button("History","历史",87,s.Height-59,100,40,size:18);
        if(fight&&record.CurrentBattle!="")
        {
            s.Button("Combat","本场统计",300,s.Height-59,108,40,size:18);
            lobbyActions["Combat"]=()=>{lobbyBattle=record.CurrentBattle;memberPage=0;};
        }
        return s;
    }
}
