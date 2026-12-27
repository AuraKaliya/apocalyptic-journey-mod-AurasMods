using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class ElementReaction
    {
        internal ElementBody Victim=null!;internal Attachment? Used,Incoming;internal Reaction? Rule;internal int Count;internal BattleFieldSnapshot? Field;
        internal bool Moon=>Field!=null;
    }
    private readonly Dictionary<(ScopeRef Scope,string Token,string Rules,string Counter),int> elementCounters=new();
    private static int Scaled(int baseValue,int multiplier,int denominator=1)=>(int)Math.Min(int.MaxValue,Math.Max(0L,(long)baseValue*multiplier)/Math.Max(1,denominator));
    private ElementReaction EvaluateReaction(ElementRun g,ElementBody victim,ElementResult before,string incoming)
    {
        var plan=new ElementReaction{Victim=victim,Incoming=g.Rules.Attachments.FirstOrDefault(a=>a.Incoming&&a.Id==incoming)};
        foreach(var a in g.Rules.Attachments)
        {
            if(!before.Levels.TryGetValue(a.Id,out int count)||count<1||!g.Rules.Pairs.TryGetValue((a.Id,incoming),out var r))continue;
            plan.Rule=r;plan.Used=a;plan.Count=count;
            if(g.Rules.Field.Length>0&&r.FieldEffect.Length>0)
            {
                var field=g.Career?.Field??CompoundElementBridge?.CompanionElementField(g.Scope);
                if(field?.Field==g.Rules.Field)plan.Field=field;
            }
            break;
        }
        return plan;
    }
    private IEnumerable<ElementMove> ResolveElementAction(ElementRun g)
    {
        var plan=g.Intent;
        for(int step=0;step<plan.Effects.Length;step++)
        {
            var portion=plan.Effects[step];
            if(portion.Kind is "magic.recover" or "numeric.prepare" or "heal.delayed")continue;
            for(int i=0;i<portion.Targets.Length;i++)
            {
                var target=g.Plan.Bodies.Single(v=>v.Id==portion.Targets[i]&&v.Stamp==portion.Generations[i]&&v.Writer==portion.Owners[i]);
                for(int n=0;n<Math.Max(1,portion.Hits);n++)
                {
                    if(portion.Kind.StartsWith("damage.",StringComparison.Ordinal))
                    {
                        var read=Move("Read",target);yield return read;if(!read.Result.Alive)break;
                        var resolution=EvaluateReaction(g,target,read.Result,g.Plan.Element);
                        foreach(var effect in ResolveHit(g,resolution,portion.Value))yield return effect;
                    }
                    else
                    {
                        string method=portion.Kind.StartsWith("heal.",StringComparison.Ordinal)?"Heal":
                            portion.Kind.StartsWith("block.",StringComparison.Ordinal)?"Block":portion.Kind=="buff.apply"?"Add":"";
                        if(method.Length==0)throw new InvalidOperationException("原意图包含不支持的实际操作 "+portion.Kind);
                        yield return Move(method,target,method=="Add"?portion.Layers:portion.Value,portion.Buff);
                    }
                }
            }
        }
    }
    private static ElementBody[] SameSide(ElementRun g,ElementBody victim)=>g.Plan.Bodies.Where(x=>x.Side==victim.Side)
        .OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray();
    private IEnumerable<ElementMove> Hit(ElementRun g,ElementBody target,int value,string type="Normal")
    {
        if(value<=0)yield break;
        if(target.Writer==g.Executor)
        {
            yield return Move("OriginalHit",target,value,type:type);
            yield break;
        }
        var quoted=Move("Quote",target,value,type:type,writer:g.Executor);yield return quoted;
        if(quoted.Result.Alive)yield return Move("Hit",target,quoted.Result.Value,type:quoted.Result.Type);
    }
    private IEnumerable<ElementMove> ResolveHit(ElementRun g,ElementReaction choice,int damage)
    {
        var rule=choice.Rule;var victim=choice.Victim;
        if(rule!=null)yield return Move("Consume",victim,buff:choice.Used!.Buff,expected:choice.Count);
        int adjusted=Scaled(damage,rule?.HitMultiplier??1);
        foreach(var unit in rule?.HitSide==true&&!g.WholeSide?SameSide(g,victim):new[]{victim})
            foreach(var part in Hit(g,unit,adjusted))yield return part;
        if(rule==null)
        {
            if(choice.Incoming!=null)yield return Move("Attach",victim,1,choice.Incoming.Buff,limit:choice.Incoming.Maximum);
            yield break;
        }
        foreach(var part in Generated(g,choice))yield return part;
        foreach(var part in Post(g,choice))yield return part;
    }
    private IEnumerable<ElementMove> Generated(ElementRun g,ElementReaction choice)
    {
        var r=choice.Rule;
        if(r==null||r.MagicDenominator<=0)yield break;
        var source=g.Plan.Bodies.Single(t=>t.Id==g.SourceBody);
        var magic=Move("Source",source);yield return magic;
        int value=Scaled(magic.Result.Power,choice.Count,r.MagicDenominator);
        foreach(var t in r.GeneratedSide?SameSide(g,choice.Victim):new[]{choice.Victim})
            foreach(var part in Hit(g,t,value))yield return part;
    }
    private IEnumerable<ElementMove> Post(ElementRun g,ElementReaction choice)
    {
        var r=choice.Rule;if(r==null)yield break;
        var victim=choice.Victim;var side=SameSide(g,victim);
        if(r.Stacks>0)foreach(var t in r.StatusSide?side:new[]{victim})yield return Move("Add",t,r.Stacks,r.Status);
        if(r.Spread&&choice.Used is Attachment a)
        {
            var all=new List<ElementReaction>();
            foreach(var t in side.Where(t=>t.Id!=victim.Id))
            {
                var read=Move("Read",t);yield return read;
                if(read.Result.Alive)all.Add(EvaluateReaction(g,t,read.Result,a.Id));
            }
            foreach(var sibling in all)
            {
                if(sibling.Rule!=null)yield return Move("Consume",sibling.Victim,buff:sibling.Used!.Buff,expected:sibling.Count);
                else if(sibling.Incoming!=null)yield return Move("Attach",sibling.Victim,1,sibling.Incoming.Buff,limit:sibling.Incoming.Maximum);
            }
            foreach(var sibling in all)foreach(var part in Generated(g,sibling))yield return part;
            foreach(var sibling in all)
            {
                if(sibling.Rule?.Spread==true)throw new InvalidOperationException("原扩散配方形成递归。");
                foreach(var part in Post(g,sibling))yield return part;
            }
        }
        if(r.ClaimSeconds>0)
        {
            var original=Move("CrystalTarget",victim);yield return original;
            if(original.Result.Alive)
            {
                if(g.Claim!=null)g.Claim(victim,r.ClaimPercent,r.ClaimSeconds,r.ClaimLimit);
                else OpenCrystal(g,victim,r.ClaimPercent,r.ClaimSeconds,r.ClaimLimit);
            }
        }
        void Confirm()=>CompoundElementBridge?.ConfirmElementField(g.Scope,choice.Field,r.FieldEffect);
        if(g.Reacted!=null)
        {
            g.Reacted(victim,r.FieldEffect,choice.Moon);
            if(choice.Moon)Confirm();
            yield break;
        }
        if(!choice.Moon)yield break;
        var self=g.Plan.Bodies.Single(t=>t.Id==g.SourceBody);
        // The old bonus checks the acting body's own career. A collected companion is not its owner's player body.
        if(r.FieldEffect=="bloom")
        {
            if(r.Status.Length>0)yield return Move("Add",victim,1,r.Status);
        }
        else if(r.FieldEffect=="charged"||r.FieldEffect=="crystal")
        {
            var key=(g.Scope,g.Intent.Token,g.Rules.Source,r.FieldEffect);elementCounters.TryGetValue(key,out int previous);
            int count=previous==int.MaxValue?int.MaxValue:previous+1;
            elementCounters[key]=r.FieldEffect=="crystal"?count%3:count;
            int value;
            if(r.FieldEffect=="crystal")
            {
                if(count<3){Confirm();yield break;}
                var observation=Move("Source",self);yield return observation;value=observation.Result.Shield;
            }
            else value=Scaled(count,2);
            foreach(var t in g.Plan.Bodies.Where(t=>t.Side!=self.Side))
                foreach(var part in Hit(g,t,value,r.FieldEffect=="charged"?"True":"Normal"))yield return part;
        }
        Confirm();
    }
    private void OpenCrystal(ElementRun origin,ElementBody victim,int percent,int seconds,int limit)
    {
        var physical=RememberElementBody(origin.Actor,origin.Intent.Key,victim);
        if(physical==null||!Alive(physical)||OriginalTargetStamp(origin.Actor,physical)!=victim.Stamp)return;
        var state=snapshot(origin.Scope);
        var current=state.IsSuccess?state.Value.Units.FirstOrDefault(u=>u.InstanceId==victim.Id&&!u.Dead&&u.CurHp>0):null;
        if(current==null||!ReferenceEquals(RoleBody(victim.Id),physical))return;
        string key=Hash("crystal",origin.Key,Invariant(origin.Number),victim.Stamp);
        CompoundElementBridge!.OpenElementCrystal(origin.Scope,key,origin.Rules.ClaimChannel,current.Unit,percent,seconds,limit,(target,amount,finish)=>
        {
            var selected=origin.Plan.Bodies.FirstOrDefault(t=>t.Id==target.InstanceId);var actual=snapshot(origin.Scope);
            if(selected==null||!actual.IsSuccess||actual.Value.Units.All(u=>u.InstanceId!=target.InstanceId||u.Dead||u.Unit.Generation!=target.Generation)||
                RememberElementBody(origin.Actor,origin.Intent.Key,selected)==null){finish(false,0);return;}
            var movement=Move("CrystalShield",selected,amount);
            var separate=new ElementRun{Scope=origin.Scope,Actor=origin.Actor,Fact=origin.Fact,Intent=origin.Intent,Plan=origin.Plan,Rules=origin.Rules,Key=key,
                Slot=origin.Slot,Sequence=++elementOrder,Crystal=true,Until=DateTime.UtcNow.AddSeconds(20).Ticks,Steps=((IEnumerable<ElementMove>)new[]{movement}).GetEnumerator()};
            separate.Done=(ok,_)=>finish(ok,movement.Result==null?0:Math.Max(0,movement.Result.After-movement.Result.Before));
            elementRuns.Add((origin.Scope,key),separate);dirty=true;
        });
    }
}
