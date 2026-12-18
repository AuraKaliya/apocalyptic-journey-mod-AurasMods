#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;

namespace Aura.Core.Adventure.Modes
{
    internal sealed class PreparedStart
    {
        internal readonly ModePlan Plan;
        internal readonly OwnerRef Player;
        internal readonly Dictionary<StartSlot,StartOption> Fields;
        internal readonly string Identity;
        internal PreparedStart(ModePlan p,OwnerRef player,Dictionary<StartSlot,StartOption> fields,string identity)
        { Plan=p;Player=player;Fields=fields;Identity=identity; }
    }
    internal sealed partial class AdventureModeService
    {
        private readonly Dictionary<(string,string),PreparedStart> prepared=new Dictionary<(string,string),PreparedStart>();
        internal Result<PreparedStart> Prepare(OwnerRef player,bool final,bool initial=false,bool freeze=true)
        {
            string save=Save;
            if(string.IsNullOrWhiteSpace(save))return Result<PreparedStart>.Failure(CoreErrorCode.SourceUnavailable,"The original save or room token is unavailable.");
            var scope=ActiveScope;var mode=Plan(host,scope);if(!mode.IsSuccess)return Result<PreparedStart>.Failure(mode.Error);
            if(mode.Value.IsExternal)return Result<PreparedStart>.Failure(CoreErrorCode.SourceUnavailable,"当前模式使用外部开局流程。");
            if(prepared.TryGetValue((save,player.Id),out var approved))return Result<PreparedStart>.Success(approved);
            var p=WithOrdinaryOrder(mode.Value,player);var state=State(player);
            string identity=AtomicFileStore.Key(save+"\n"+p.ModeId+"\n"+player.Id);
            var selected=new Dictionary<StartSlot,string>(state.Choices);
            if(final && p.Provider!="Game")
            {
                var frame=registry.Capture(scope,new OperationId(identity),p.Revision,"Mode.Start");
                var edits=new Dictionary<StartSlot,List<string>>();
                var snap=new StartOptionSnapshot(scope,player,p,new Revision(state.Revision),selected,state.Locked);
                var result=frame.Transform(AdventureModePoints.Prepare,()=>snap,
                    (provider,error)=>Diag.For(Log, "mode.start-hook-rejected")?.Write(("provider", provider), ("reason", error.Message)),(provider,changes)=>
                    {
                        if(changes==null || changes.Choices.Any(entry=>!p.Spec.StartFields.Any(f=>f.Slot==entry.Key &&
                            (f.PlayerMayChoose||provider.Value==p.Provider) && f.Options.Any(o=>o.Id==entry.Value))))return;
                        foreach(var entry in changes.Choices)
                        {if(!edits.TryGetValue(entry.Key,out var values))edits.Add(entry.Key,values=new List<string>());values.Add(entry.Value);}
                    });
                if(!result.IsSuccess)return Result<PreparedStart>.Failure(result.Error);
                foreach(var entry in edits)if(entry.Value.Distinct(StringComparer.Ordinal).Count()==1)selected[entry.Key]=entry.Value[0];
                    else Diag.For(Log, "mode.start-field-conflict")?.Write(("player", player.Id), ("slot", entry.Key));
            }
            var fields=new Dictionary<StartSlot,StartOption>();
            foreach(var f in p.Spec.StartFields)
            {
                string? choice=selected.TryGetValue(f.Slot,out var actual)?actual:f.DefaultOption;
                if(choice==null && f.DrawIfUnselected)
                {
                    var weighted=f.Options.Where(o=>o.Weight>0 && o.Definitions.All(d=>IsDefinition?.Invoke(f.Slot,d)!=false)).ToArray();
                    long total=weighted.Sum(o=>(long)o.Weight);
                    if(total>0)
                    {
                        long pick=Convert.ToInt64(AtomicFileStore.Key(identity+"/"+f.Slot).Substring(0,15),16)%total;
                        foreach(var o in weighted){if(pick<o.Weight){choice=o.Id;break;}pick-=o.Weight;}
                    }
                }
                var chosen=f.Options.FirstOrDefault(o=>o.Id==choice);
                if(chosen!=null&&!initial&&player.Equals(host.LocalPlayer)&&!LocalPack(Theme(p,f.Slot,chosen.Id)?.RequiredPack))
                    return Result<PreparedStart>.Failure(CoreErrorCode.SourceUnavailable,"请在战备卡包页启用当前起始主题，或重新选择主题。");
                if(chosen==null)
                {
                    if(f.Required && !initial)return Result<PreparedStart>.Failure(CoreErrorCode.InvalidInput,"Select a valid "+f.Slot+" before starting.");
                    continue;
                }
                if(Theme(p,f.Slot,chosen.Id)?.RequiredPack is string pack&&
                    (player.Equals(host.LocalPlayer)?!LocalPack(pack):!state.Choices.TryGetValue(f.Slot,out var own)||own!=chosen.Id))
                    return Result<PreparedStart>.Failure(CoreErrorCode.SourceUnavailable,"原玩家未选择可用的主题牌包。");
                bool peerRandom=host.IsAuthority&&host.HasLocalPlayer&&player.Id!=host.LocalPlayer.Id&&
                    f.Slot is StartSlot.Career or StartSlot.Familiar&&OwnsOrdinary(p,player.Id)&&
                    OrdinaryFor(player.Id)?.Source?.Profile==RandomProfile;
                if(chosen.Definitions.Any(id=>peerRandom?!OrdinaryStartCatalog.PeerChoiceExists(f.Slot,id):IsDefinition?.Invoke(f.Slot,id)==false))
                    return Result<PreparedStart>.Failure(CoreErrorCode.SourceUnavailable,"Missing native definition for "+f.Slot+"/"+chosen.Id);
                fields[f.Slot]=chosen;
            }
            var outcome=new PreparedStart(p,player,fields,identity);
            if(final&&freeze){Freeze(outcome);transport?.ProjectionsChanged();}
            return Result<PreparedStart>.Success(outcome);
        }
        private void Freeze(PreparedStart row)
        {
            var key=(Save,row.Player.Id);if(prepared.ContainsKey(key))return;
            var state=State(row.Player);foreach(var field in row.Fields)state.Choices[field.Key]=field.Value.Id;
            prepared[key]=row;state.Locked=true;state.Revision++;
            if(row.Plan.Provider!="Game")frozen[(Save,row.Plan.ModeId)]=row.Plan;
        }
        internal Result<Unit> AuthorizeStart(IEnumerable<OwnerRef> newPlayers)
        {
            var approved=new List<PreparedStart>();
            foreach(var member in newPlayers.Distinct())
            {
                var decision=Prepare(member,true,false,false);
                if(!decision.IsSuccess)return No(decision.Error.Code,member.Id+": "+decision.Error.Message);
                approved.Add(decision.Value);
            }
            foreach(var row in approved)Freeze(row);
            transport?.ProjectionsChanged();return Ok();
        }
        internal void Actual(StartResult result)
        {
            var state=State(result.Player);
            if(state.Result?.ActionId==result.ActionId)return;
            state.Result=result;state.Locked=true;state.Revision++;
            results[(ActiveScope,result.Player.Id)]=result;
            Diag.For(Log, "mode.start-committed")?.Write(
                ("scope", ActiveScope.InstanceId), ("mode", result.ModeId), ("player", result.Player.Id),
                ("action", result.ActionId), ("reused", result.ReusedSave), ("career", result.Career),
                ("familiar", result.Familiar), ("cards", string.Join(",",result.Cards)), ("relics", string.Join(",",result.Relics)));
            transport?.ProjectionsChanged();
            var scope=ActiveScope;if(!host.IsAuthority)return;
            var started=commands.BeginOperation(new OperationRequest(scope,"mode-start/"+result.ActionId,OwnerRef.System,AdventureModePoints.Started.Id));
            if(!started.IsSuccess || started.Value.Transaction==null)return;
            var frame=registry.Capture(scope,started.Value.Operation,new Revision(state.Revision),"Mode.Start");
            var receipt=commands.Commit(started.Value.Transaction);
            if(receipt.IsSuccess && receipt.Value.Status==OperationStatus.Committed)frame.Append(AdventureModePoints.Started,()=>result,receipt.Value,operations.RunChild);
        }
    }
}
