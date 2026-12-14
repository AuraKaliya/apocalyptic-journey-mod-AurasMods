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
    private const int LobbyPageSize=5;
    private ViewRegistration lobbyPanel=null!,mapPanel=null!;
    private GuiRegistration mapDpt=null!,mapJourney=null!;
    private GuiRegistration dptTool=null!,journeyTool=null!;
    private IGuiFloatingApi floating=null!;
    private ScopeRef? room;
    private OwnerRef? lobbyPlayer;
    private bool journeyView;
    private string mapNotice="";
    private RecordInfo? run;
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
        var dpt=gui.Register(new GuiEntry("LobbyDpt","DPT 记录",10,"AuraTools/Gui.damage-statistics","LobbyRecordDetail",LeaveLobbyRecords).WithWideDetail(),c=>OpenLobbyRecords(c.Scope,false),_=>scopes.HasLocalPlayer);
        if(!dpt.IsSuccess)return Result<Unit>.Failure(dpt.Error);dptTool=dpt.Value;
        var journey=gui.Register(new GuiEntry("LobbyJourney","冒险历程",20,"AuraTools/Gui.adventure-archive","LobbyRecordDetail",LeaveLobbyRecords).WithWideDetail(),c=>OpenLobbyRecords(c.Scope,true),_=>scopes.HasLocalPlayer);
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
        var dpt=gui.Register(new GuiMapTool("MapDpt","本局 DPT",10,"AuraTools/Gui.damage-statistics","MapRecordDetail",LeaveLobbyRecords).WithWideDetail(),
            c=>OpenMapRecords(c.Scope,false),c=>scopes.HasLocalPlayer&&tools.On(c.Scope,"Statistics"));
        if(!dpt.IsSuccess)return Result<Unit>.Failure(dpt.Error);mapDpt=dpt.Value;
        var journey=gui.Register(new GuiMapTool("MapJourney","本局冒险历程",20,"AuraTools/Gui.adventure-archive","MapRecordDetail",LeaveLobbyRecords).WithWideDetail(),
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
        room=null;lobbyPlayer=null;mapNotice="";run=null;lobbyBattle=member="";journalTab="时间线";listPage=detailPage=interactionPage=0;
        library=Array.Empty<RecordInfo>();viewedRun="";lobbyNames.Clear();lobbyActions.Clear();summaries.Clear();damageByRun.Clear();if(lobbyPanel!=null)views.Refresh(lobbyPanel);if(mapPanel!=null)views.Refresh(mapPanel);
    }
    private Result<AdventureRunSummary> Overview(RecordInfo item)
    {
        if(!summaries.TryGetValue(item.Id,out var value))
            summaries[item.Id]=value=((IAdventureEvidenceApi)records).ReadRunSummary(item.Id);
        return value;
    }
    private Result<AdventureDamageEvidence> DamageFieldsFor(string recordId)
    {
        if(!damageByRun.TryGetValue(recordId,out var result))
            damageByRun[recordId]=result=((IAdventureEvidenceApi)records).ReadDamageEvidence(recordId);
        return result;
    }
    private void RefreshLive(ScopeRef scope)
    {
        interactionKey=null;summaries.Clear();damageByRun.Clear();
        var book=records.StartRecording(scope,scopes.LocalPlayer);
        if(book.IsSuccess){run=book.Value;mapNotice="";}
        else mapNotice="刷新失败，仍显示上次记录。"+book.Error.Message;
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
    {lobbyActions[id]=work;return GuiControls.Action(id,title);}
    private ViewComponent LobbyChoice(string id,string title,bool selected,Action work)
    {lobbyActions[id]=work;return GuiControls.Choice(id,title,selected);}
    private string DescribeInteraction(RecordObservation e)
    {
        string name=e.Detail switch
        {
            "Joined"=>"入场","Control"=>"控制变化","Restored"=>"恢复控制","Action"=>"行动","Skipped"=>"跳过",
            "Available"=>"生成","Claimed"=>"领取","TimedOut"=>"超时","Settling"=>"结算中","Cancelled"=>"取消",
            "Automatic"=>"自动选择","Random"=>"取消后随机","NeedsReconciliation"=>"待核对","Selected"=>"已选择","Empty"=>"无候选",_=>e.Detail.StartsWith("Exit/",StringComparison.Ordinal)?"离场":"已记录"
        };
        if(e.Kind==RecordObservationKind.CompanionChange)
            return "伙伴　"+name+"　归属 "+InteractionMember(e.OriginalOwner)+"　控制 "+InteractionMember(e.Controller)+
                (string.IsNullOrEmpty(e.Executor)?"":"　执行 "+MemberName(e.Executor!));
        if(e.Kind==RecordObservationKind.ShieldClaim)
            return "限时护盾　"+name+(string.IsNullOrEmpty(e.Executor)?"":"　领取 "+MemberName(e.Executor!))+"　护盾 "+e.ShieldAfter;
        string selection=e.Target;
        if(string.IsNullOrWhiteSpace(selection)||selection==e.SelectedDefinitions)
        {
            var ids=(e.SelectedDefinitions??"").Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);
            selection=room.HasValue?string.Join("、",ids.Select(id=>Lookup(ContentKind.Card,id,room.Value,"未记录卡名"))):"";
        }
        return SafeText(e.Source,"选牌")+"　"+name+(selection.Length==0?"":"　"+selection);
    }
}
