using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Networking.Consistency;
using Witch.UI.Window;

namespace Aura.Core.Presentation;

internal sealed partial class RoomConsistencyPanel
{
    private GuiRegistration? statusRoute;
    private ConsistencyService? native;
    private bool inline;
    private string mode="RoomComparison",syncQuery="",entryMode="";
    private void RegisterRoomTools(IGuiApi gui,ConsistencyService local,ISettingsApi settings)
    {
        native=local;
        Result<Unit> Start(ScopeRef lobby,string id,ViewRegistration target,bool inSettings)
        {
            if(!scopes.HasLocalPlayer)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"请先选择玩家。");
            if(shown.HasValue&&!inline)
            {
                var closed=floating.CloseDetail(mode=="LobbyStatus"?statusRoute!:tool,shown.Value);
                if(!closed.IsSuccess&&shown.HasValue)Close();
            }
            else if(shown.HasValue)Close();
            if(!jobRoom.Equals(lobby)||!SamePlayer){job=packageJob=null;jobRoom=lobby;jobPlayer=scopes.LocalPlayer;}
            shown=lobby;panel=target;mode=entryMode=id;syncQuery="";inline=inSettings;resources=management=false;
            return Compare(lobby);
        }

        foreach(var (id,title) in new[]{("ModSync","MOD 配置同步"),("LobbyStatus","大厅状态面板"),("RoomComparison","版本与资源一致性检查")})
        {
            var target=views.RegisterView(new ViewDefinition(id,"1",ScopeKind.Lobby,
                new MountSpec(ViewSurface.SettingsDetail,ViewRect.Fill),GuiControls.SettingsTheme,GuiWindowKind.Native),
                ctx=>inline&&entryMode==id?Render(ctx):new ViewComponent("Hidden",ComponentKind.Hidden),Click).Value;
            var entry=gui.Register(new GuiEntry(id,title,GuiArea.Settings,_=>Close(),true,ScopeKind.Lobby,40,"联机工具",id),
                ctx=>Start(ctx.Scope,id,target,true));
            if(!entry.IsSuccess)throw new InvalidOperationException(entry.Error.Message);
        }
        var lobbyView=views.RegisterView(new ViewDefinition("LobbyStatusPanel","1",ScopeKind.Lobby,
            new MountSpec(ViewSurface.FloatingDetail,ViewRect.Fill)),
            ctx=>!inline&&mode=="LobbyStatus"?Render(ctx):new ViewComponent("Hidden",ComponentKind.Hidden),Click).Value;
        statusRoute=gui.Register(new GuiEntry("LobbyOverview","大厅状态",2,"People","LobbyStatusPanel",Close).WithWideDetail(),
            ctx=>Start(ctx.Scope,"LobbyStatus",lobbyView,false),ctx=>{
                if(local.LobbyStatusSetting is not {} key)return false;
                var choice=settings.GetEffectiveSetting(key,ctx.Scope);
                return choice.IsSuccess&&choice.Value.EffectiveJson=="true";}).Value;
    }

    private ViewComponent RoomTabs()=>GuiControls.Segments("RoomTabs",
        GuiControls.Choice("ToLobby","成员状态",mode=="LobbyStatus"),
        GuiControls.Choice("ToSwitches","模组启停",mode=="ModSync"),
        GuiControls.Choice("Packages","版本与安装",mode=="RoomComparison"&&!resources),
        GuiControls.Choice("Resources","受管资源",mode=="RoomComparison"&&resources));

    private ViewComponent RenderTools()
    {
        bool sync=mode=="ModSync",filtered=syncQuery.Length>0;
        var rows=new List<ViewComponent>();
        var buttons=new List<ViewComponent>();
        if(preview!=null&&packages!=null)
        {
            var room=preview.Room;
            if(sync)
            {
                bool localHost=room.Local==room.Host;
                var changes=preview.Packages.Where(ConsistencyService.IsLocalSwitch).ToArray();
                bool ready=packages.HostReady&&packages.LocalReady&&!localHost;
                rows.Add(GuiControls.ResultPanel("Scope",!ready&&!localHost?"等待清单":localHost?"房主清单":changes.Length+" 项启停差异",localHost?"本机是房主，其他成员可以参照你的模组清单。":
                    !ready?"正在等待成员清单，请稍后重新核对。":changes.Length==0?"本机没有需要切换的已安装模组。":"确认后修改本机模组的启用状态，重新启动游戏后生效。"));
                var differences=packages.Entries.Where(e=>e.Differences.Any(d=>ConsistencyService.IsLocalSwitch(d)||
                    d.Kind is PackageDifferenceKind.Missing or PackageDifferenceKind.Content or PackageDifferenceKind.Version)).ToArray();
                var visible=GuiDirectory.Filter(differences,syncQuery,e=>packages.PackageDisplayName(e));
                if(!confirm&&(differences.Length>6||filtered))
                    rows.Add(GuiControls.TableRow("SyncFilter",GuiControls.Search("SyncSearch",syncQuery,"搜索模组名称"),
                        GuiControls.Label("SyncCount",visible.Length+" / "+differences.Length)));
                if(filtered&&visible.Length==0)rows.Add(GuiControls.Label("SyncEmpty","没有匹配的模组。"));
                foreach(var entry in visible)
                {
                    var item=entry.Differences.FirstOrDefault(ConsistencyService.IsLocalSwitch);
                    bool other=entry.Differences.Any(d=>d.Kind is PackageDifferenceKind.Missing or PackageDifferenceKind.Content or PackageDifferenceKind.Version);
                    if(item==null&&!other)continue;
                    string state=item==null?"":item.Kind==PackageDifferenceKind.EnableLocally?"启用":"停用";
                    rows.Add(GuiControls.TableRow("Change/"+entry.Key,GuiControls.Label("Name/"+entry.Key,packages.PackageDisplayName(entry)),
                        GuiControls.Label("State/"+entry.Key,state+(other?"　请在「版本与安装」核对":""))));
                }
                if(filtered)buttons.Add(GuiControls.Action("SyncClear","清空筛选，核对全部变更"));
                else if(ready&&changes.Length>0)
                    buttons.Add(GuiControls.Primary(confirm?"ApplySelection":"ReviewSelection",confirm?"确认修改 "+changes.Length+" 项":"核对启停变更"));
                if(confirm)buttons.Add(GuiControls.Action("CancelSelection","取消修改"));
            }
            else
            {
                var window=Witch.UI.UIManager.Instance?.GetUI<GameEntryUI>("GameEntryUI");
                var people=room.Members.OrderBy(id=>seats.TryGetValue(id,out var seat)?seat.Slot:99);
                rows.Add(GuiControls.ResultPanel("Members","已收到清单    "+room.Members.Count(p=>room.Received.Any(m=>m.Member==p))+" / "+room.Members.Count(),
                    "本机启停差异 "+preview.Packages.Count(ConsistencyService.IsLocalSwitch)+" 项    ·    待核实 "+preview.Unverified.Count()+" 项"));
                int i=0;
                foreach(var person in people)
                {
                    string key="Member/"+(++i);
                    bool known=seats.TryGetValue(person,out var seat);
                    string name=known?seat.Slot+"P "+seat.Name:"成员 "+i;
                    var data=room.Received.FirstOrDefault(m=>m.Member==person);
                    string ready=known&&window!=null?window.transform.Find("Content/"+seat.Slot+"P/Bottom/Done/text")?.GetComponent<TMPro.TMP_Text>()?.text??"":"";
                    RoleTable? role=null;
                    if(person==room.Local)role=RoleTable.Instance;
                    else if(Mirror.NetworkServer.active)GameServer.Instance?.RoleTables?.TryGetValue(person,out role);
                    string title=role?.Career?.data?.TryGetValue("Name",out var career)==true?career:"";
                    rows.Add(GuiControls.Section(key,name+(person==room.Host?" · 房主":"")+(person==room.Local?" · 本机":"")));
                    rows.Add(GuiControls.Label(key+"/Status",string.Join("　",new[]{title,ready,
                        data==null?"等待清单":"Core "+data.RunningCore+"　已启用 "+data.Packages.Count(m=>m.Enabled)+" 个模组"}.Where(v=>v.Length>0))));
                }
            }
        }
        if(status.Length>0)rows.Add(preview==null?GuiControls.ResultPanel("Notice","暂时无法核对",status):GuiControls.Label("Notice",status));
        if(!confirm)buttons.Add(GuiControls.Action("Recheck","重新核对"));
        var heading=GuiControls.DetailHeader("RoomToolsHeader",GuiControls.Heading("Heading",inline?"联机检查":"成员状态"),
            GuiControls.Action("Close","关闭"));
        var bar=inline&&!confirm?GuiControls.DetailBlock("RoomNavigation","detail.header",heading,RoomTabs()):heading;
        return GuiControls.Detail("RoomTools",sync?GuiDetailLayout.Comparison:GuiDetailLayout.Records,bar,
            GuiControls.List("Entries",rows),buttons.Count==1?GuiControls.ContextBar("Commands",GuiControls.Label("ActionContext",""),buttons[0]):GuiControls.Row("Commands",buttons.ToArray()),filtered?"SyncClear":sync&&confirm?"CancelSelection":"Close");
    }
    private Result<Unit> ToolInput(ScopeRef lobby,string action,string? value)
    {
        if(action=="Recheck")return Compare(lobby);
        if(mode=="ModSync"&&preview!=null)
        {
            if(action is "SyncSearch" or "SyncClear")
            {syncQuery=action=="SyncClear"?"":value??"";confirm=false;return views.Refresh(panel);}
            if(syncQuery.Length!=0)return views.Refresh(panel);
            if(action=="ApplySelection"&&confirm)
            {
                confirm=false;
                var accepted=native!.ApplyLocalSelection(preview,true);
                return Compare(lobby,accepted.IsSuccess?"已修改 "+accepted.Value+" 项，重启游戏后生效。":accepted.Error.Message);
            }
            confirm=action=="ReviewSelection";
        }
        return views.Refresh(panel);
    }
}
