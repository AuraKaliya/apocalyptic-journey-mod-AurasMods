using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class SchoolQuery
    {
        public string Id="",Room="",Member="",Actor="",Token="",Term="",Target="",Stamp="",Field="";
        public int Batch;public long Generation;
        internal string Key()=>Hash("training-vitals",Room,Invariant(Generation),Invariant(Batch),Actor,Token,Term,Target,Stamp,Member,Field);
    }
    private sealed class SchoolVital
    {
        public string Id="",State="";
        public int Health,Maximum,Shield;public bool Afflicted;
        [JsonIgnore] internal int Life=>(int)Math.Min(100,100L*Health/Math.Max(1,Maximum));
    }
    private sealed class SchoolBatch
    {
        internal int Number;
        internal object? NativeEpoch;
        internal readonly Dictionary<string,SchoolQuery> Questions=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,SchoolVital> Answers=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,SchoolVital> Local=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,NetworkTicket> Tickets=new(StringComparer.Ordinal);
        internal bool Sealed;
    }
    private readonly Dictionary<ScopeRef,SchoolBatch> schoolBatches=new();
    private static readonly string[] SchoolAfflictions={"buff_weak","buff_vulnerability","buff_toxin","buff_burn"};
    private static string SchoolField(string? handler)=>handler switch
    {
        "desperate-echo" or "species.low-health-drive"=>"health","species.shielded-drive"=>"shield",
        "exploit-opening" or "species.debuff-hunter"=>"affliction",_=>""
    };
    private string SchoolStamp(Actor actor,StatusManager subject)=>
        ReferenceEquals(actor.Model?.Status,subject)?actor.Data.Token:OriginalTargetStamp(actor,subject);

    // The authoritative planner asks the original writer of each required field before the native batch is published.
    internal IEnumerator SurveySchoolBodies(FightManager fight)
    {
        if(!scopes.IsAuthority||fight==null||fight.IsFake||FightUI.IsReset||!ReferenceEquals(fight,FightManager.Instance)||
            Battle is not ScopeRef scope||network==null||EnemyManager.enemyCount<=0)yield break;
        int number=checked((int)IntentRevision.GetValue(fight)+1);
        var batch=new SchoolBatch{Number=number,NativeEpoch=fight.TempVarsMap};schoolBatches[scope]=batch;
        foreach(var actor in actors.Values.Where(a=>a.Unit.Battle.Equals(scope)&&!a.Data.Retired&&!a.LocalRetired&&a.Model is Partner).ToArray())
        {
            var partner=(Partner)actor.Model!;
            if(!fight.ActionQueue.Contains(partner)||!Alive(partner.Status as StatusManager)||partner.MaxActionCount<=0||
                !plannerDecks.TryGetValue(partner,out var deck)||deck.Passive==null)continue;
            string field=SchoolField(deck.Passive.Handler);if(field.Length==0)continue;
            var subjects=field=="affliction"?fight.statuses.Values.Where(Alive).Distinct().ToArray():new[]{(StatusManager)partner.Status};
            foreach(var subject in subjects)
            {
                if(subject==null)continue;
                string holder=NativeIntentOwner(subject),stamp=SchoolStamp(actor,subject);
                if(stamp.Length==0||!network.CurrentMembership.Members.Contains(holder))
                {Diag.For(log, "companion.training-vitals-unavailable")?.Write(
                    ("actor", actor.Unit.InstanceId), ("target", subject.InstanceId), ("batch", number),
                    ("reason", "OriginalHolder"));continue;}
                var request=new SchoolQuery{Room=room,Generation=roomGeneration,Member=holder,Actor=actor.Unit.InstanceId,Token=actor.Data.Token,
                    Term=deck.School.Term,Target=subject.InstanceId,Stamp=stamp,Batch=number,Field=field};
                request.Id=request.Key();batch.Questions[request.Id]=request;
            }
        }
        if(batch.Questions.Count==0){batch.Sealed=true;yield break;}
        network.ProjectionsChanged();long until=RuntimeClock.AfterSeconds(4).Ticks;
        while(!FightUI.IsReset&&ReferenceEquals(fight,FightManager.Instance)&&ReferenceEquals(fight.TempVarsMap,batch.NativeEpoch)&&
            scopes.IsLive(scope)&&RuntimeClock.Elapsed.Ticks<until)
        {
            TickSchoolSurvey(scope);
            if(batch.Questions.Values.All(q=>batch.Answers.ContainsKey(q.Id)||q.Room!=room||q.Generation!=roomGeneration))break;
            yield return null;
        }
        batch.Sealed=true;network.ProjectionsChanged();
        foreach(var q in batch.Questions.Values.Where(q=>!batch.Answers.TryGetValue(q.Id,out var v)||v.State!="Observed"))
            Diag.For(log, "companion.training-vitals-unavailable")?.Write(
                ("actor", q.Actor), ("target", q.Target), ("field", q.Field),
                ("order", q.Id), ("batch", number));
    }
    private SchoolVital? OriginalSchoolVital(Actor actor,StatusManager original)
    {
        var fight=FightManager.Instance;
        if(!scopes.IsAuthority||fight==null||!schoolBatches.TryGetValue(actor.Unit.Battle,out var b)||!b.Sealed||
            !ReferenceEquals(b.NativeEpoch,fight.TempVarsMap)||b.Number!=(int)IntentRevision.GetValue(fight))return null;
        string stamp=SchoolStamp(actor,original);
        var entry=b.Questions.Values.FirstOrDefault(q=>q.Token==actor.Data.Token&&q.Target==original.InstanceId&&q.Stamp==stamp&&
            q.Room==room&&q.Generation==roomGeneration&&q.Member==NativeIntentOwner(original));
        return entry!=null&&b.Answers.TryGetValue(entry.Id,out var v)&&v.State=="Observed"?v:null;
    }
    private void WriteSchoolSurvey(ScopeRef scope,string member,Dictionary<string,string> rows)
    {
        if(!schoolBatches.TryGetValue(scope,out var b)||b.Sealed)return;
        foreach(var q in b.Questions.Values.Where(q=>q.Member==member&&!b.Answers.ContainsKey(q.Id)))rows["training-scan/"+q.Id]=JsonConvert.SerializeObject(q);
    }
    private void ReadSchoolSurvey(ScopeRef scope,string id,string? text)
    {
        if(scopes.IsAuthority||network==null||!Digest(id))return;
        if(text==null)
        {if(schoolBatches.TryGetValue(scope,out var old)){old.Questions.Remove(id);old.Tickets.Remove(id);old.Local.Remove(id);}return;}
        var q=JsonConvert.DeserializeObject<SchoolQuery>(text);
        if(q==null||q.Id!=id||q.Id!=q.Key()||q.Member!=network.CurrentMembership.LocalMember||q.Generation!=roomGeneration||q.Room!=room||
            q.Field is not ("health" or "shield" or "affliction")||q.Batch<=0)return;
        if(schoolBatches.TryGetValue(scope,out var b)&&b.Number>q.Batch)return;
        if(b==null||b.Number<q.Batch)b=schoolBatches[scope]=new SchoolBatch{Number=q.Batch,NativeEpoch=FightManager.Instance?.TempVarsMap};
        b.Questions[q.Id]=q;
    }
    private SchoolVital? ReadOriginalVital(ScopeRef scope,SchoolQuery q)
    {
        if(FightManager.Instance is not FightManager fight||fight.IsFake||FightUI.IsReset||OwnerBatchPublished(fight,q.Batch)||
            room!=q.Room||roomGeneration!=q.Generation)return new SchoolVital{Id=q.Id,State="Expired"};
        if(!actors.TryGetValue((scope,q.Actor),out var actor)||actor.Data.Retired||actor.Model is not Partner partner||
            !plannerDecks.TryGetValue(partner,out var deck)||!SameSchool(actor,deck,q.Token,q.Term)||deck.Passive==null||
            SchoolField(deck.Passive.Handler)!=q.Field||RoleBody(q.Target) is not StatusManager original||
            !Alive(original)||SchoolStamp(actor,original)!=q.Stamp||NativeIntentOwner(original)!=q.Member||
            !NativeCompanions.IsRoleWriter(original)||original.IsApplyingAuthoritativeStatus)return null;
        var result=new SchoolVital{Id=q.Id,State="Observed"};
        if(q.Field=="health"){result.Health=original.CurHp;result.Maximum=original.MaxHp;}
        else if(q.Field=="shield")result.Shield=original.Defend;
        else result.Afflicted=SchoolAfflictions.Any(id=>(original.GetBuff(id)?.buffConfig.Level??0)>0);
        return result;
    }
    private void TickSchoolSurvey(ScopeRef scope)
    {
        if(network==null||!schoolBatches.TryGetValue(scope,out var b)||b.Sealed)return;
        foreach(var q in b.Questions.Values.Where(q=>q.Member==network.CurrentMembership.LocalMember&&!b.Answers.ContainsKey(q.Id)).ToArray())
        {
            if(!b.Local.TryGetValue(q.Id,out var value))
            {
                try{value=ReadOriginalVital(scope,q);}catch(Exception e){value=new SchoolVital{Id=q.Id,State="Unavailable"};GearIssue("原个体状态采样",e);}
                if(value==null)continue;b.Local[q.Id]=value;
            }
            if(scopes.IsAuthority){b.Answers[q.Id]=value;continue;}
            if(sender==null)continue;
            if(b.Tickets.TryGetValue(q.Id,out var old))
            {
                var result=sender.GetNetworkResult(old);
                if(result.IsSuccess&&result.Value.Status!=OperationStatus.Accepted){b.Answers[q.Id]=value;b.Tickets.Remove(q.Id);}
                continue;
            }
            var sent=sender.SubmitNetworkAction(new NetworkActionRequest<SchoolVital>(commandPrefix+"SchoolVitals",1,scope,"school-vitals/"+q.Id,value));
            if(sent.IsSuccess)b.Tickets[q.Id]=sent.Value;
        }
    }
    private void RegisterSchoolSurvey()
    {
        Result<Unit> Validate(NetworkActionContext<SchoolVital> c)
        {
            var v=c.Payload;
            if(v==null||!Digest(v.Id)||!schoolBatches.TryGetValue(c.Scope,out var b)||b.Sealed||!b.Questions.TryGetValue(v.Id,out var q)||
                q.Room!=room||q.Generation!=roomGeneration||q.Member!=c.Player.Id||v.State is not ("Observed" or "Expired" or "Unavailable")||
                v.State=="Observed"&&q.Field=="health"&&(v.Health<0||v.Maximum<1)||
                v.State=="Observed"&&(q.Field!="health"&&(v.Health!=0||v.Maximum!=0)||q.Field!="shield"&&v.Shield!=0||q.Field!="affliction"&&v.Afflicted))
                return Fail<Unit>(CoreErrorCode.NotAuthorized,"战斗代次、原身体或持有者与本批所问字段不符。");
            return Ok();
        }
        RegisterCommand<SchoolVital>("SchoolVitals",Validate,(stage,c)=>
        {
            var v=c.Payload;
            var saved=operations.StageMemory(authority!,stage,"training-vitals/"+v.Id,()=>Validate(c),()=>schoolBatches[c.Scope].Answers.TryAdd(v.Id,v));
            return saved.IsSuccess?NetworkCommandWire.TextReceipt(v.Id):Result<string>.Failure(saved.Error);
        });
    }
    private void CloseSchoolSurvey(ScopeRef scope)=>schoolBatches.Remove(scope);
}
