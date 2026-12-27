using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class RoleTurnFact
    {
        public string Room="",Key="",Token="",Native="",Writer="",Play="",Step="";
        public long Members;
        public int Batch;
    }
    internal sealed class RoleTurnWindow
    {
        internal ScopeRef Scope;
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal Partner Body=null!;
        internal IStatusManager Status=null!;
        internal string Room="",Token="",Native="",Writer="",Play="",Step="";
        internal long Members;
        internal int Batch;
        internal TimeSpan Until;
    }
    private readonly Dictionary<(ScopeRef Scope,string Key),RoleTurnFact> roleCompletions=new();
    private static string RoleTurnKey(string roomId,long members,string token,string source,int batch)=>
        Hash(roomId,Invariant(members),token,source,Invariant(batch));
    internal RoleTurnWindow? ObserveRoleSeat(Partner body)
    {
        if(Battle is not ScopeRef scope||!LiveNativeRole(body)||FightManager.Instance is not FightManager fight||
            fight.IsFake||FightUI.IsReset||!actors.TryGetValue((scope,body.InstanceId),out var actor))return null;
        var d=actor.Data;
        var member=network!.CurrentMembership;
        int batch=BatchOf(fight);
        if(!member.Connected||d.RoleWriter!=member.HostMember||batch<=0)return null;
        return new RoleTurnWindow{Scope=scope,Room=member.RoomId,Members=member.Generation,Fight=fight,Epoch=fight.TempVarsMap,
            Body=body,Status=body.Status,Token=d.Token,Native=d.Native,Writer=d.RoleWriter,Play=d.Play,Step=d.Step,Batch=batch,Until=RuntimeClock.AfterSeconds(12)};
    }
    private bool IsOriginalSeat(RoleTurnWindow w)
    {
        var members=network?.CurrentMembership;
        return members!=null&&members.Connected&&members.RoomId==w.Room&&members.Generation==w.Members&&members.HostMember==w.Writer&&
            scopes.IsLive(w.Scope)&&!FightUI.IsReset&&ReferenceEquals(FightManager.Instance,w.Fight)&&ReferenceEquals(w.Fight.TempVarsMap,w.Epoch)&&
            BatchOf(w.Fight)==w.Batch&&actors.TryGetValue((w.Scope,w.Native),out var actor)&&actor.Data.Token==w.Token&&actor.Data.Step==w.Step&&
            ReferenceEquals(actor.Model,w.Body)&&ReferenceEquals(w.Body.Status,w.Status);
    }
    internal void FinishHostSeat(RoleTurnWindow w)
    {
        if(!scopes.IsAuthority||!IsOriginalSeat(w)||authority?.LocalPlayer.Id!=w.Writer)return;
        string key=RoleTurnKey(w.Room,w.Members,w.Token,w.Step,w.Batch);
        if(roleCompletions.ContainsKey((w.Scope,key)))return;
        roleCompletions.Add((w.Scope,key),new RoleTurnFact{Key=key,Room=w.Room,Members=w.Members,Token=w.Token,Native=w.Native,Writer=w.Writer,Play=w.Play,Step=w.Step,Batch=w.Batch});
        network!.ProjectionsChanged();
    }
    private void ReadRoleCompletion(ScopeRef scope,string key,string? json)
    {
        if(json==null)return;
        var fact=JsonConvert.DeserializeObject<RoleTurnFact>(json);
        if(fact==null||fact.Room!=room||fact.Members!=roomGeneration||fact.Writer!=network?.CurrentMembership.HostMember||
            fact.Batch<=0||fact.Key!=key||key!=RoleTurnKey(room,roomGeneration,fact.Token,fact.Step,fact.Batch))return;
        roleCompletions[(scope,key)]=fact;
    }
    internal bool WaitForHostSeat(RoleTurnWindow w)
    {
        if(scopes.IsAuthority||!IsOriginalSeat(w))return false;
        string key=RoleTurnKey(w.Room,w.Members,w.Token,w.Step,w.Batch);
        if(roleCompletions.TryGetValue((w.Scope,key),out var fact)&&fact.Native==w.Native&&fact.Play==w.Play&&fact.Writer==w.Writer)return false;
        if(RuntimeClock.Elapsed<w.Until)return true;
        Diag.For(log, "companion.role-completion-unconfirmed")?.Write(("token", w.Token), ("batch", w.Batch), ("original", w.Native));
        return false;
    }
    private static bool NativeCanRoute(IStatusManager unit)
    {
        if(NativeCompanions.IsRoleWriter(unit))return true;
        var map=TempDataManager.Instance?.RoleStatusMap;
        if(FightManager.Instance?.isServer!=true||map==null||GameServer.Instance?.LobbyInfo?.AddedPlayers==null)return false;
        var owners=GameServer.Instance.LobbyInfo.AddedPlayers.Where(p=>p.Id==unit.InstanceId||
            map.TryGetValue(p.Id,out var units)&&units!=null&&units.Contains(unit.InstanceId)).Select(p=>p.Id).Distinct().Take(2).ToArray();
        return owners.Length==1;
    }
}
