using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Combat.Effects;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;
using Aura.Core.State.Random;
using Aura.Core.State.Transactions;

namespace Aura.Stage06.Tests
{
    public static partial class CombatEffectsContractChecks
    {
        private sealed class Unit
        {
            internal readonly string Id;internal readonly OwnerRef? Owner;internal int Hp=15,Max=18,Shield,Cap=int.MaxValue;
            internal bool Revive,Immune;internal readonly Dictionary<string,int> Buffs=new Dictionary<string,int>();
            internal Unit(string id,string? owner){Id=id;if(owner!=null)Owner=new OwnerRef(OwnerKind.Player,owner);}
            internal CombatHostUnit Read()=>new CombatHostUnit(this,Id,Id,Owner,Owner.HasValue?CombatTeam.Players:CombatTeam.Enemies,Hp,Max,Shield,
                Hp<=0,new Dictionary<string,int>(Buffs));
        }
        private sealed class TestHost:ICombatEffectHost
        {
            internal readonly Unit Hero=new Unit("hero","A"),Partner=new Unit("partner","A"),Other=new Unit("other","B"),Enemy=new Unit("enemy",null);
            internal int Mutations,SourceCalculations;
            internal Action<CombatEffectRequest,CombatCapture>? DeliverOwnerBuff;
            public IReadOnlyList<CombatHostUnit> Units()=>new[]{Hero.Read(),Partner.Read(),Other.Read(),Enemy.Read()};
            public CombatDamageType? DamageType(string id)=>new[]{"Normal","Magic","Dot","True","Heal"}.Contains(id)
                ?new CombatDamageType(id,id=="True"||id=="Dot",id=="Normal"||id=="Magic","Configs/DamageType/"+id):null;
            public bool HasBuff(string id)=>id=="buff_test";
            public void Execute(CombatEffectRequest r,CombatCapture c)
            {
                var target=(Unit)c.Before.Identity;
                if(target==Other&&r.Kind==CombatEffectKind.AddBuff&&DeliverOwnerBuff!=null){DeliverOwnerBuff(r,c);return;}
                Mutations++;
                void Health(int wanted){int prior=target.Hp;target.Hp=Math.Min(target.Max,wanted);c.Direct(CombatField.Health,prior,target.Hp,wanted);}
                void Shield(int amount){int before=target.Shield;target.Shield=Math.Max(0,amount);c.Direct(CombatField.Shield,before,target.Shield,amount);}
                switch(r.Kind)
                {
                    case CombatEffectKind.Damage:
                        var kind=r.Type;int input=r.Amount;if(kind!="Dot")SourceCalculations++;c.Input(ref input,ref kind);
                        if(target.Immune){c.Result.Filtered=0;return;}
                        int application=input;c.Application(ref application,input/2,target.Revive);
                        if(target.Revive){Health(target.Hp+application);break;}
                        int absorbed=DamageType(kind)!.IgnoresShield?0:Math.Min(target.Shield,application);
                        Shield(target.Shield-absorbed);
                        if(absorbed<application)Health(target.Hp-Math.Min(target.Cap,application-absorbed));
                        break;
                    case CombatEffectKind.Heal:
                        c.HealAmount(r.Amount);int incoming=target.Hp+r.Amount;
                        if(incoming>target.Max)Shield(target.Shield+(incoming-target.Max)/2);
                        Health(incoming);break;
                    case CombatEffectKind.AddBuff:target.Buffs[r.Type]=Math.Min(5,target.Buffs.GetValueOrDefault(r.Type)+r.Amount);break;
                    case CombatEffectKind.RemoveBuff:target.Buffs[r.Type]=r.All?0:Math.Max(0,target.Buffs.GetValueOrDefault(r.Type)-r.Amount);break;
                }
            }
        }
        private static T Take<T>(Result<T> value)=>value.IsSuccess?value.Value:throw new Exception(value.Error.Code+" "+value.Error.Message);
        private static void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        public static void Run(string root)
        {
            var scopes=new ScopeCatalog("combat-effects",1,Console.WriteLine){LocalPlayer=new OwnerRef(OwnerKind.Player,"A")};
            var a=new SessionAccess(scopes,"AtlasA","Effects",Console.WriteLine);var b=new SessionAccess(scopes,"AtlasB","Effects",Console.WriteLine);
            var ops=new OperationCoordinator(root,Console.WriteLine);var random=new RandomStreams(ops,Console.WriteLine);
            var registry=new RegistrationRegistry(scopes.Contains,Console.WriteLine,CombatEffectPoints.DamageInput,CombatEffectPoints.DamageApplication,
                CombatEffectPoints.DamageSettled,CombatEffectPoints.HealSettled,CombatEffectPoints.BuffSettled,CombatEffectPoints.ActionSettled,CombatEffectPoints.UnitRetired);
            var host=new TestHost();var service=new CombatEffectsService(scopes,ops,registry,random,Console.WriteLine,host);
            var aa=service.Bind(a);var bb=service.Bind(b);var battle=scopes.Open(ScopeKind.Battle,scopes.Root,OwnerRef.System,"fight");
            var units=Take(aa.GetCombatSnapshot(battle)).Units.ToDictionary(u=>u.InstanceId,u=>u.Unit);
            CombatEffectRequest R(CombatEffectKind kind,int amount,string type,string actor="hero",string source="card",bool all=false)=>
                new CombatEffectRequest(kind,units[actor],units["enemy"],source,amount,type,"play/root",all);
            CombatSettlement One(string id,CombatEffectRequest req)=>Take(aa.Submit(battle,id,new[]{req})).Segments.Single();
            var observed=new List<CombatSettlement>();var sub=Take(bb.SubscribeEvents(battle,observed.Add));
            OwnerStackDeliveryChecks(host,service,aa,battle,units);
            host.Enemy.Shield=4;host.Enemy.Cap=2;
            var first=One("limited",R(CombatEffectKind.Damage,10,"Normal","partner"));Check(first.HitInput==10&&first.Filtered==5&&first.Applied==10&&
                first.ShieldAbsorbed==4&&first.HealthLost==2&&first.Limited==4&&first.Source.Owner?.Id=="A"&&first.Source.Executor?.InstanceId=="partner","Limited damage or partner attribution.");
            int previous=host.Mutations;var replay=One("limited",R(CombatEffectKind.Damage,10,"Normal","partner"));
            Check(host.Mutations==previous&&replay.Step.Equals(first.Step)&&Take(bb.GetSettlement(battle,first.Operation,first.Step)).Step.Equals(first.Step),"Original effect repeated.");
            Check(!aa.Submit(battle,"limited",new[]{R(CombatEffectKind.Damage,11,"Normal","partner")}).IsSuccess,"Different intent payload reused.");
            host.Enemy.Shield=20;host.Enemy.Cap=int.MaxValue;
            var full=One("full",R(CombatEffectKind.Damage,10,"Magic"));Check(full.HitConfirmed&&full.ShieldAbsorbed==10&&full.HealthLost==0,"Full shield no hit.");
            host.Enemy.Hp=4;
            var over=One("overkill",R(CombatEffectKind.Damage,10,"True"));Check(over.HealthAfter==-6&&over.HealthLost==4&&over.Overkill==6&&over.ShieldAbsorbed==0,"Overkill counted as effective damage.");
            host.Enemy.Hp=16;host.Enemy.Shield=0;
            var heal=One("heal",R(CombatEffectKind.Heal,10,"Heal"));Check(heal.EffectiveHeal==2&&heal.Overheal==8&&heal.ShieldGained==4,"Overheal conversion.");
            host.Enemy.Hp=0;host.Enemy.Revive=true;
            var resurrection=One("tomb",R(CombatEffectKind.Damage,8,"Normal"));
            Check(resurrection.Outcome==CombatOutcome.ReviveHeal&&resurrection.HealthLost==0&&resurrection.EffectiveHeal==8,"Revive treatment was credited as damage.");
            host.Enemy.Revive=false;host.Enemy.Immune=true;var immune=One("immune",R(CombatEffectKind.Damage,5,"Magic"));
            Check(!immune.HitConfirmed&&immune.Outcome==CombatOutcome.Immune&&immune.HealthLost==0,"Immune input produced a hit.");host.Enemy.Immune=false;
            var action=Take(aa.Submit(battle,"stack-queue",new[]{R(CombatEffectKind.AddBuff,3,"buff_test","hero","A"),R(CombatEffectKind.AddBuff,4,"buff_test","other","B")}));
            var buff=Take(bb.GetCombatSnapshot(battle)).Units.Single(u=>u.InstanceId=="enemy").Buffs.Single();
            Check(action.Complete&&action.Segments.Select(x=>x.BuffDelta).SequenceEqual(new[]{3,2})&&buff.Level==5&&
                buff.Contributions.Select(s=>s.Source?.Owner?.Id).SequenceEqual(new[]{"A","B"}),"Stack cap or order ownership.");
            One("remove",R(CombatEffectKind.RemoveBuff,1,"buff_test"));
            var reduced=Take(bb.GetCombatSnapshot(battle)).Units.Single(u=>u.InstanceId=="enemy").Buffs.Single();
            Check(reduced.Level==4&&reduced.Unassigned==1,"Unattributed aggregate removal was falsely assigned to one player.");
            var clear=One("clear",R(CombatEffectKind.RemoveBuff,0,"buff_test",all:true));Check(clear.BuffAfter==0&&
                Take(bb.GetCombatSnapshot(battle)).Units.Single(u=>u.InstanceId=="enemy").Buffs.Single().Level==0,"Native zero-level semantics lost.");
            var ar=registry.Bind(a);var br=registry.Bind(b);
            Take(ar.RegisterHook(new HookDeclaration("Input",scopes.Root,"Input","1",new[]{"custom"}),CombatEffectPoints.DamageInput,
                _=>Result<DamageEdit>.Success(new DamageEdit(7,"True"))));
            Take(br.RegisterHook(new HookDeclaration("Application",scopes.Root,"Apply","1",new[]{"custom"}),CombatEffectPoints.DamageApplication,
                _=>Result<DamageEdit>.Success(new DamageEdit(3))));
            host.Enemy.Shield=12;host.Enemy.Hp=10;int calculations=host.SourceCalculations;
            var changed=One("transform",R(CombatEffectKind.Damage,25,"Normal",source:"custom"));
            Check(changed.Requested==25&&changed.RequestedType=="Normal"&&changed.ActualType=="True"&&changed.HitInput==7&&changed.Applied==3&&
                changed.HealthLost==3&&changed.ShieldAbsorbed==0&&host.SourceCalculations==calculations+1,"Two native write windows recomputed source or ignored type.");
            int childRejected=0,actionNotices=0;
            Take(br.RegisterHandler(new HandlerSpec<string>("follow",battle,"1"),ctx=>{
                var staged=bb.DealDamage(ctx.Staging,new CombatEffectRequest(CombatEffectKind.Damage,units["hero"],units[ctx.Args],"follow",1,"Dot","multi"));
                if(!staged.IsSuccess)childRejected++;
                return staged.IsSuccess?Result<Aura.Core.Api.Operations.Unit>.Success(Aura.Core.Api.Operations.Unit.Value):Result<Aura.Core.Api.Operations.Unit>.Failure(staged.Error);
            }));
            Take(br.RegisterHook(new HookDeclaration("follow-plan",battle,"follow-plan","1"),CombatEffectPoints.DamageSettled,ctx=>
                Result<StepPlan>.Success(ctx.Fact.Source.OriginalTrigger=="multi"?new StepPlan(PlannedStep.Create("follow",new HandlerRef("follow","1"),ctx.Fact.Target.InstanceId)):StepPlan.Empty)));
            Take(ar.RegisterHook(new HookDeclaration("completion",battle,"completion","1"),CombatEffectPoints.ActionSettled,ctx=>{
                if(ctx.Fact.Segments.Count==2&&ctx.Fact.Segments.All(s=>s.Source.DefinitionId=="multi"))actionNotices++;
                return Result<StepPlan>.Success(StepPlan.Empty);
            }));
            var sequence=new[]{"enemy","partner"}.Select(id=>new CombatEffectRequest(CombatEffectKind.Damage,units["hero"],units[id],"multi",1,"Dot","multi")).ToArray();
            var multi=Take(aa.Submit(battle,"multi",sequence));
            var children=Take(bb.GetSettlements(battle)).Where(s=>s.Source.DefinitionId=="follow").ToArray();
            Check(multi.Complete&&multi.Segments.Count==2&&children.Length==2&&childRejected==2&&actionNotices==1&&
                children.Select(s=>s.ParentStep).SequenceEqual(multi.Segments.Select(s=>(StepId?)s.Step)),"Cross-target continuations, rule re-entry limits or action completion failed.");
            Take(aa.Submit(battle,"multi",sequence));Check(actionNotices==1&&Take(bb.GetActionReceipt(battle,multi.Operation)).Segments.Count==2,"Replay duplicated the multi-target action.");
            var stream=Take(random.Bind(a).OpenStream(battle,a.LocalPlayer,"test",100,3));var pool=Take(random.Bind(a).SetPool(stream,new Revision(0),new[]{new RandomCandidate("a")}));
            var request=new RandomDrawRequest(stream,pool,2,false);var failed=Take(aa.DrawCounted(request,"too-many"));var again=Take(aa.DrawCounted(request,"too-many"));
            Check(failed.Failure!=null&&failed.ChargedUses==1&&again.Operation.Equals(failed.Operation)&&Take(random.Bind(a).Read(stream)).Remaining==2,"Invalid accepted draw did not consume its single use.");
            Check(observed.Count==Take(aa.GetSettlements(battle)).Count&&observed.Count>10,"Observer missed or duplicated target segments.");
            sub.Dispose();int last=observed.Count;One("no-listener",R(CombatEffectKind.Heal,1,"Heal"));Check(observed.Count==last,"Released observer called.");
            scopes.Authority=()=>false;int before=host.Mutations;Check(!aa.Submit(battle,"guest",new[]{R(CombatEffectKind.Damage,1,"Dot")}).IsSuccess&&host.Mutations==before,"Guest changed authoritative unit.");
            scopes.Close(battle);Check(!aa.GetCombatSnapshot(battle).IsSuccess&&!bb.GetSettlement(battle,first.Operation,first.Step).IsSuccess,"Closed battle leaked state.");
            service.Close();a.Close();b.Close();
        }
    }
}
