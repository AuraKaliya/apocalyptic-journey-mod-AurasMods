using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Content;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private ElementRules PublishedElements(SessionAccess session,PublishedResourceRef program)
    {
        var key=program.ToString();
        if(retainedElements.TryGetValue(key,out var known))return known;
        var table=trainingTables.Values.FirstOrDefault(t=>t.Holders.Contains(session)&&t.Reactions?.Source==key);
        if(table?.Reactions is {} found)return retainedElements[key]=found;
        var api=EquipmentResources?.Invoke(session)??throw new InvalidOperationException("原元素资源未开放。");
        var file=Require(api.ResolveResource(program,session.Runtime));
        var bytes=Require(api.ReadPublished(program,session.Runtime));
        if(file.Descriptor.Kind!=ResourceKind.Text||bytes.Length>4*1024*1024)throw new InvalidDataException("反应表类型或大小无效。");
        var data=JObject.Parse(AtomicFileStore.ReadUtf8(bytes));
        if((int?)data["schemaVersion"]!=1)throw new InvalidDataException("反应表结构版本不支持。");
        return retainedElements[key]=ReadElementRules(program,data);
    }

    // 精灵意图按原写入者收发步骤。职业命中在主机已受理的动作内同步执行同一组步骤。
    internal int ResolveElement(ICareerAuthorityTurn turn,SessionAccess session,PublishedResourceRef program,
        CombatUnitRef target,string incoming,int damage,bool wholeSide,string step,Action<CombatUnitRef,string,bool,string> reacted)
    {
        var rules=PublishedElements(session,program);
        if(!rules.Elements.Contains(incoming))throw new ArgumentException("元素未在原表中声明。");
        var actor=turn.Actor;
        var enemies=turn.Enemies();
        var subjects=enemies.Append(actor).ToDictionary(u=>u.InstanceId,u=>u.Unit,StringComparer.Ordinal);
        if(!subjects.TryGetValue(target.InstanceId,out var original)||original.Generation!=target.Generation||
            !original.Battle.Equals(target.Battle)||target.InstanceId==actor.InstanceId)return 0;
        var bodies=subjects.Keys.Select(id=>new ElementBody{Id=id,Side=id==actor.InstanceId?"actor":"enemy"}).ToArray();
        var victim=bodies.Single(b=>b.Id==target.InstanceId);
        int sequence=0;
        var run=new ElementRun{Rules=rules,Scope=target.Battle,Career=turn,WholeSide=wholeSide,
            Plan=new ElementPlan{Bodies=bodies,Element=incoming},
            Claim=(body,percent,seconds,limit)=>((IBoundedShieldClaimTurn)turn).OpenShieldClaim(
                subjects[body.Id],percent,seconds,step+".Claim."+(++sequence),limit),
            Reacted=(body,effect,moon)=>reacted(subjects[body.Id],effect,moon,step+".Reaction."+(++sequence))};
        ElementResult Observe(ElementBody body)
        {
            var value=new ElementResult();
            var live=turn.Read(subjects[body.Id]);
            if(live==null||live.Dead||live.CurHp<1)return value;
            value.Alive=true;
            foreach(var attachment in rules.Attachments)
                value.Levels[attachment.Id]=live.Buffs.FirstOrDefault(b=>b.Id==attachment.Buff)?.Level??0;
            return value;
        }
        var before=Observe(victim);
        if(!before.Alive)return 0;
        var choice=EvaluateReaction(run,victim,before,incoming);
        foreach(var move in ResolveHit(run,choice,damage))
        {
            move.Result=Observe(move.Target);
            if(!move.Result.Alive)continue;
            var unit=subjects[move.Target.Id];
            switch(move.Kind)
            {
                case "Read":case "CrystalTarget":break;
                case "Source":move.Result.Power=turn.Magic;break;
                case "OriginalHit":turn.Damage(unit,move.Amount,move.Type);break;
                case "Consume":turn.RemoveBuff(unit,move.Buff,move.Expected,true);break;
                case "Add":turn.AddBuff(unit,move.Buff,move.Amount);break;
                case "Attach":
                    if(move.Result.Levels[rules.Attachments.Single(a=>a.Buff==move.Buff).Id]<move.Limit)
                        turn.AddBuff(unit,move.Buff,move.Amount);
                    break;
                default:throw new InvalidOperationException("未声明的元素步骤 "+move.Kind);
            }
        }
        return Scaled(damage,choice.Rule?.HitMultiplier??1);
    }
}
