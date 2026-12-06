using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Rewards;

namespace Terrias.Companions;

internal static class SpiritProgression
{
    private const string Collection="Terrias/Spirits",Deployment="Terrias/SpiritForm",Partner="FightPartner_10001";

    internal static Result<Unit> Register(ICoreSession session)
    {
        var dev=session.GetService<ICompanionDevelopmentApi>();var combat=session.GetService<ICompanionBattleApi>();
        var content=session.GetService<IContentApi>();var views=session.GetService<IViewApi>();var owners=session.GetService<ICompanionCollectionApi>();
        var projections=session.GetService<ICompanionProjectionApi>();var scope=session.GetService<IScopeLifecycle>();var choices=session.GetService<IChoiceApi>();
        var runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System);
        if(!dev.IsSuccess)return Result<Unit>.Failure(dev.Error);
        if(!combat.IsSuccess)return Result<Unit>.Failure(combat.Error);
        if(!content.IsSuccess)return Result<Unit>.Failure(content.Error);
        if(!views.IsSuccess)return Result<Unit>.Failure(views.Error);
        if(!owners.IsSuccess)return Result<Unit>.Failure(owners.Error);
        if(!projections.IsSuccess)return Result<Unit>.Failure(projections.Error);
        if(!scope.IsSuccess)return Result<Unit>.Failure(scope.Error);
        if(!choices.IsSuccess)return Result<Unit>.Failure(choices.Error);
        if(!runtime.IsSuccess)return Result<Unit>.Failure(runtime.Error);
        var intents=SpiritIntents.Register(session,runtime.Value);if(!intents.IsSuccess)return intents;
        var rules=new[]{
            new CompanionRule("SpiritForm",Collection,"精灵出战",CompanionRuleKind.Deployment,new CompanionAttributes(),species:"*",partnerDefinition:Partner,useCapturedForm:true).WithGrowth(SpiritGrowthCatalog.Plan()),
            new CompanionRule("Vitality",Collection,"耐力训练",CompanionRuleKind.Training,new CompanionAttributes(health:2),maximumLevel:50),
            new CompanionRule("Strength",Collection,"攻击训练",CompanionRuleKind.Training,new CompanionAttributes(attack:1),maximumLevel:50),
            new CompanionRule("TenacityFlower",Collection,"勋绩之花",CompanionRuleKind.Equipment,new CompanionAttributes(health:8),maximumLevel:5,slot:"flower",set:"Terrias/Tenacity").WithEquipmentMaterial("Terrias/Essence"),
            new CompanionRule("TenacityPlume",Collection,"昭武翎羽",CompanionRuleKind.Equipment,new CompanionAttributes(attack:2),maximumLevel:5,slot:"plume",set:"Terrias/Tenacity").WithEquipmentMaterial("Terrias/Essence"),
            new CompanionRule("TenacityPair",Collection,"千岩牢固 · 两件",CompanionRuleKind.EquipmentSet,new CompanionAttributes(health:10),set:"Terrias/Tenacity",pieces:2)};
        foreach(var rule in rules){var registered=dev.Value.RegisterRule(rule);if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);}
        var gear=session.GetService<ICompanionEquipmentApi>();
        if(!gear.IsSuccess)return Result<Unit>.Failure(gear.Error);
        foreach(var rule in rules.Where(r=>r.Kind==CompanionRuleKind.Equipment))
        {
            var economy=gear.Value.RegisterEconomy(new EquipmentEconomy("Terrias/"+rule.LocalId,"Terrias/Essence",1,
                new Dictionary<int,int>{{1,1},{2,3},{3,8}},new[]{10,20,30,40},70));
            if(!economy.IsSuccess)return Result<Unit>.Failure(economy.Error);
        }
        var wishes=SpiritArtifactWishes.Register(session,dev.Value,gear.Value);if(!wishes.IsSuccess)return Result<Unit>.Failure(wishes.Error);
        var carry=session.GetService<ICompanionCarryApi>();if(!carry.IsSuccess)return Result<Unit>.Failure(carry.Error);
        var growth=session.GetService<ICompanionGrowthApi>();if(!growth.IsSuccess)return Result<Unit>.Failure(growth.Error);
        var startup=session.GetService<ICompanionRosterBootstrapApi>();if(!startup.IsSuccess)return Result<Unit>.Failure(startup.Error);
        var training=session.GetService<ICompanionTrainingApi>();if(!training.IsSuccess)return Result<Unit>.Failure(training.Error);
        var list=startup.Value.Register(new CompanionRosterBootstrap(Collection,Deployment,1,58,"GrantAllSpiritsOnFirstLoad","SpiritCollection.v13",
            "SpiritCollectionProfiles","Terrias/ArtifactWishes","Terrias_SpiritArtifactTruthDebitTokens",(enemy,variant)=>training.Value.GetBirthProfile(Collection,enemy,variant),
            Storage.LegacyCollections.DecodeRoster));
        if(!list.IsSuccess)return list;
        var school=new SpiritSchool(dev.Value,owners.Value,combat.Value,projections.Value,scope.Value,choices.Value,views.Value,runtime.Value,gear.Value,carry.Value,growth.Value,wishes.Value,startup.Value);
        var controls=school.Register();if(!controls.IsSuccess)return controls;
        var ids=new List<string>();
        foreach(string row in new[]{"Summon","Recall","Heart","Mimic"})
        {
            var registered=content.Value.RegisterContent(new ContentDefinition("SpiritArts."+row,ContentKind.Card,packageRow:new NativeTableRow("SpiritArts",row)));
            if(!registered.IsSuccess)
            {
                var table=content.Value.GetCardTable(new ContentQuery(runtime.Value,ContentKind.Card));
                if(registered.Error.Code==CoreErrorCode.SourceUnavailable&&table.IsSuccess&&table.Value.Rows.Count==0)return Result<Unit>.Success(Unit.Value);
                return Result<Unit>.Failure(registered.Error);
            }
            var resolved=content.Value.ResolveContent(new DefinitionId(session.Provider,ContentKind.Card,"SpiritArts."+row),runtime.Value);
            if(!resolved.IsSuccess)return Result<Unit>.Failure(resolved.Error);
            string? id=resolved.Value.NativeId;if(string.IsNullOrEmpty(id))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"无法定位精灵术原生卡 "+row);
            var effect=row switch{
                "Summon"=>new CompanionCardEffect(id!,CompanionCardEffectKind.Summon,Partner),
                "Recall"=>new CompanionCardEffect(id!,CompanionCardEffectKind.Summon,Partner,returnRule:new CompanionReturnRule(id!,new[]{CompanionExit.Withdrawn})),
                "Heart"=>new CompanionCardEffect(id!,CompanionCardEffectKind.ControlTarget,targetPolicy:CompanionTargetPolicy.Reselect),
                _=>new CompanionCardEffect(id!,CompanionCardEffectKind.BorrowTarget)};
            var installed=combat.Value.RegisterCardEffect(effect);if(!installed.IsSuccess)return Result<Unit>.Failure(installed.Error);
            ids.Add(id!);
        }
        var rewards=session.GetService<IRewardApi>();var hooks=session.GetService<IRegistrationApi>();
        if(!rewards.IsSuccess)return Result<Unit>.Failure(rewards.Error);if(!hooks.IsSuccess)return Result<Unit>.Failure(hooks.Error);
        var pool=rewards.Value.RegisterRewardPool(runtime.Value,new RewardPoolSpec("SpiritArts",ids.Select(id=>new WeightedRewardCard(id,1))));
        if(!pool.IsSuccess)return Result<Unit>.Failure(pool.Error);
        var handler=hooks.Value.RegisterHandler(new HandlerSpec<string>("OfferSpiritArt",runtime.Value,"1"),ctx=>
        {
            var added=rewards.Value.AppendReward(ctx.Staging,"SpiritArts",new RewardEntrySpec(RewardEntryKind.CardChoice,poolId:"SpiritArts",label:"精灵术 · Terrias"));
            return added.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(added.Error);
        });
        if(!handler.IsSuccess)return Result<Unit>.Failure(handler.Error);
        var grant=hooks.Value.RegisterHook(new HookDeclaration("VictorySpiritArts",runtime.Value,"OfferSpiritArt","1",new[]{RewardOrigin.Victory.ToString()}),BattleRewardPoints.EntriesReady,
            ctx=>Result<StepPlan>.Success(ctx.Fact.Origin==RewardOrigin.Victory?new StepPlan(PlannedStep.Create("SpiritArts",new HandlerRef("OfferSpiritArt","1"),"SpiritArts")):StepPlan.Empty));
        return grant.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(grant.Error);
    }

    private sealed class SpiritSchool
    {
        private readonly ICompanionDevelopmentApi dev;private readonly ICompanionCollectionApi collections;
        private readonly ICompanionBattleApi battle;private readonly ICompanionProjectionApi projections;private readonly IScopeLifecycle scopes;
        private readonly IChoiceApi choices;private readonly IViewApi views;private readonly ScopeRef runtime;
        private readonly Dictionary<string,Func<Result<Unit>>> buttons=new Dictionary<string,Func<Result<Unit>>>();
        private string? selected;private ScopeRef? visible,inCombat;private string message="";
        private ViewRegistration? window,battleWindow;private NetworkTicket? ticket;private CombatUnitRef? recalled;
        private readonly Dictionary<string,CombatUnitRef> withdrawals=new Dictionary<string,CombatUnitRef>(StringComparer.Ordinal);
        private readonly ArtifactInventoryPanel artifacts;
        private readonly ICompanionCarryApi carry;
        private readonly ICompanionGrowthApi growth;
        private readonly ICompanionRosterBootstrapApi startup;
        private bool editDefault;
        internal SpiritSchool(ICompanionDevelopmentApi dev,ICompanionCollectionApi collections,ICompanionBattleApi battle,ICompanionProjectionApi projections,
            IScopeLifecycle scopes,IChoiceApi choices,IViewApi views,ScopeRef runtime,ICompanionEquipmentApi gear,ICompanionCarryApi carry,ICompanionGrowthApi growth,SpiritArtifactWishes wishes,ICompanionRosterBootstrapApi startup)
        {this.dev=dev;this.collections=collections;this.battle=battle;this.projections=projections;this.scopes=scopes;this.choices=choices;this.views=views;this.runtime=runtime;
         this.carry=carry;this.growth=growth;this.startup=startup;artifacts=new ArtifactInventoryPanel(gear,dev,Collection,wishes);}
        internal Result<Unit> Register()
        {
            var panel=views.RegisterView(new ViewDefinition("SpiritSchool","1",ScopeKind.Adventure,new MountSpec(ViewSurface.Overlay,new ViewRect(.14f,.14f,.76f,.85f)),capturesInput:true),Render,Click);
            if(!panel.IsSuccess)return Result<Unit>.Failure(panel.Error);window=panel.Value;
            var open=views.RegisterView(new ViewDefinition("OpenSpiritSchool","1",ScopeKind.Adventure,new MountSpec(ViewSurface.Map,new ViewRect(.02f,.11f,.15f,.17f))),
                _=>new ViewComponent("Open",ComponentKind.Button,"精灵整备"),(ctx,_)=>OpenSchool(ctx.Scope));
            if(!open.IsSuccess)return Result<Unit>.Failure(open.Error);
            var onField=views.RegisterView(new ViewDefinition("SpiritCommands","1",ScopeKind.Battle,new MountSpec(ViewSurface.Overlay,new ViewRect(.22f,.16f,.77f,.82f)),capturesInput:true),BattlePanel,BattleClick);
            if(!onField.IsSuccess)return Result<Unit>.Failure(onField.Error);battleWindow=onField.Value;
            var go=views.RegisterView(new ViewDefinition("DeploySpirit","1",ScopeKind.Battle,
                new MountSpec(ViewSurface.BattleHud,new ViewRect(0,1,0,1,644,-52,708,-6)),new ViewTheme(accent:"#663B29F2")),
                _=>new ViewComponent("Open",ComponentKind.Button,"指令",accessibleName:"伙伴指令"),(ctx,_)=>
                {
                    if(choices.HasPendingInput)return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先完成当前选择。");
                    if(!inCombat.Equals(ctx.Scope)){ticket=null;recalled=null;message="";}
                    inCombat=ctx.Scope;return views.Refresh(battleWindow);
                });
            return go.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(go.Error);
        }
        private Result<Unit> OpenSchool(ScopeRef adventure)
        {
            if(choices.HasPendingInput)return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先完成当前选择。");
            if(!visible.Equals(adventure)){selected=null;message="";artifacts.Close();}visible=adventure;return views.Refresh(window!);
        }
        private ViewComponent BattlePanel(ViewContext ctx)
        {
            if(!inCombat.Equals(ctx.Scope))return new ViewComponent("Hidden",ComponentKind.Hidden);
            withdrawals.Clear();var rows=new List<ViewComponent>{new ViewComponent("School",ComponentKind.Button,"调整下次出战的训练与装备")};
            if(battle is ICompanionEntryCardApi source)
            {
                var entries=source.GetEntryCards(ctx.Scope);
                if(entries.IsSuccess)foreach(var entry in entries.Value)
                    rows.Add(new ViewComponent("Entry"+entry.Individual,ComponentKind.Text,"出战精灵 · "+entry.Stage+"　实牌 "+(entry.Zone?.ToString()??"等待签发")+
                        "　收回 "+entry.Withdrawals+" 次　再出战费用 +"+entry.ExtraCost+"　"+entry.Detail));
            }
            var deployed=battle.GetDeployments(ctx.Scope);
            if(deployed.IsSuccess)foreach(var body in deployed.Value.Where(a=>a.Collection==Collection))
                foreach(var status in body.SetStatuses)
                    rows.Add(new ViewComponent("Set"+body.Id+status.Effect.Split('/').Last(),ComponentKind.Text,
                        SpiritArtifactWishes.SetLabel(status.Effect)+"　"+status.Current+" / "+status.Maximum));
            if(deployed.IsSuccess)foreach(var unit in deployed.Value.Where(d=>d.Projection.Owner.Equals(scopes.LocalPlayer)))
                foreach(var clock in unit.RoleSkillCooldowns)
                    rows.Add(new ViewComponent("Clock"+unit.Id+clock.Key,ComponentKind.Text,"投影 "+clock.Key+"　"+(clock.Value==0?"就绪":"冷却 "+clock.Value+" 轮")));
            var cardUnits=deployed.IsSuccess?deployed.Value.Where(x=>x.Collection==Collection).Select(x=>x.Projection.Unit.InstanceId).ToHashSet():new HashSet<string>();
            var units=projections.GetUnits(ctx.Scope);
            if(units.IsSuccess)foreach(var unit in units.Value.Where(u=>u.Owner.Equals(scopes.LocalPlayer)))
            {
                if(cardUnits.Contains(unit.Unit.InstanceId))continue;
                string key="Recall"+unit.Unit.InstanceId+"."+unit.Unit.Generation;withdrawals[key]=unit.Unit;
                rows.Add(new ViewComponent(key,ComponentKind.Button,"撤回 "+unit.Definition+" · "+unit.Unit.InstanceId));
            }
            if(ticket!=null){var result=battle.GetRequestResult(ticket);if(result.IsSuccess)rows.Add(new ViewComponent("Receipt",ComponentKind.Text,result.Value.Status+" "+result.Value.Error?.Message));}
            if(recalled!=null){var exit=battle.GetRelease(recalled);if(exit.IsSuccess)rows.Add(new ViewComponent("Return",ComponentKind.Text,"退场 "+exit.Value.Reason+"　返牌 "+exit.Value.ReturnStatus+" "+exit.Value.ActualDestination+" "+exit.Value.Detail));}
            if(message.Length>0)rows.Add(new ViewComponent("Message",ComponentKind.Text,message));
            rows.Add(new ViewComponent("Refresh",ComponentKind.Button,"刷新结果"));rows.Add(new ViewComponent("Close",ComponentKind.Button,"关闭"));
            return new ViewComponent("Party",ComponentKind.Scroll,children:rows);
        }
        private Result<Unit> BattleClick(ViewContext ctx,ViewAction a)
        {
            if(a.Key=="Close"){inCombat=null;return views.Refresh(battleWindow!);}
            if(a.Key=="Refresh")return views.Refresh(battleWindow!);
            if(a.Key=="School")
            {
                var available=scopes.Find(ScopeKind.Adventure,runtime,OwnerRef.System);
                if(!available.IsSuccess||available.Value.Count!=1)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"冒险已结束。");
                inCombat=null;views.Refresh(battleWindow!);return OpenSchool(available.Value[0]);
            }
            Result<NetworkTicket> r;
            if(withdrawals.TryGetValue(a.Key,out var unit)){recalled=unit;r=battle.RequestWithdrawal(unit,Guid.NewGuid().ToString("N"));}
            else return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原伙伴已离场。");
            ticket=r.IsSuccess?r.Value:null;message=r.IsSuccess?"":r.Error.Message;return views.Refresh(battleWindow!);
        }
        private static Result<Unit> AsUnit<T>(Result<T> source)=>source.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(source.Error);
        private Result<Unit> Click(ViewContext _,ViewAction action)
        {
            if(artifacts.Visible){artifacts.Activate(action);return views.Refresh(window!);}
            if(action.Key=="Close"){visible=null;artifacts.Close();return views.Refresh(window!);}
            if(!buttons.TryGetValue(action.Key,out var run))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"重新打开精灵整备。");
            var answer=run();message=answer.IsSuccess?"已保存":answer.Error.Message;return views.Refresh(window!);
        }
        private ViewComponent Render(ViewContext ctx)
        {
            if(!visible.Equals(ctx.Scope))return new ViewComponent("Hidden",ComponentKind.Hidden);
            if(artifacts.Visible)return artifacts.Render(selected);
            buttons.Clear();var rows=new List<ViewComponent>();
            void Label(string message)=>rows.Add(new ViewComponent("Text"+rows.Count,ComponentKind.Text,message));
            void Button(string key,string label,Func<Result<Unit>> handler){buttons.Add(key,handler);rows.Add(new ViewComponent(key,ComponentKind.Button,label));}
            Button("Artifacts","圣遗物仓库、预设与分解",()=>{artifacts.Open();return Result<Unit>.Success(Unit.Value);});
            ScopeRef? rosterScope=editDefault?null:ctx.Scope;
            var roster=carry.GetRoster(Collection,rosterScope);
            Button("CarryScope",editDefault?"默认携带队 · 切换到本局":"本局携带队 · 切换到默认",()=>{editDefault=!editDefault;return Result<Unit>.Success(Unit.Value);});
            var first=startup.GetStatus(Collection);if(!first.IsSuccess)Label("初始发放或旧收藏待核　"+first.Error.Message);
            var owned=collections.GetCollection(Collection);if(!owned.IsSuccess)Label(owned.Error.Message);
            if(!roster.IsSuccess)Label(roster.Error.Message);
            if(roster.IsSuccess&&owned.IsSuccess)
            {
                var index=owned.Value.Individuals.ToDictionary(i=>i.Id,StringComparer.Ordinal);
                var slots=roster.Value.Slots;
                for(int i=0;i<slots.Count;i++)
                {
                    int slot=i;string? id=slots[i];
                    string name=id!=null&&index.TryGetValue(id,out var original)?(original.OriginalForm?.Name??original.Definition)+" · "+id.Substring(0,8):"空位";
                    Label("携带位 "+(i+1)+"　"+name);
                    if(id!=null)Button("EmptySlot"+i,"移出携带位 "+(i+1),()=>{var next=slots.ToArray();next[slot]=null;
                        return AsUnit(carry.SetRoster(Collection,rosterScope,roster.Value.Revision,next,Guid.NewGuid().ToString("N")));});
                    if(selected is string source&&source!=id&&index.TryGetValue(source,out var picked)&&picked.IsSettled)
                        Button("CarryTo"+i,"将选中精灵换入 "+(i+1),()=>{var next=slots.ToArray();int from=Array.IndexOf(next,source);if(from>=0)next[from]=id;
                            next[slot]=source;return AsUnit(carry.SetRoster(Collection,rosterScope,roster.Value.Revision,next,Guid.NewGuid().ToString("N")));});
                }
            }
            if(owned.IsSuccess)foreach(var creature in owned.Value.Individuals)
            {
                if(!creature.IsSettled){Label(creature.Definition+" · 结算中");continue;}
                string position=roster.IsSuccess&&roster.Value.Slots.Contains(creature.Id)?"携带":"仓库";
                Button("Pick"+creature.Id,position+" · "+(creature.OriginalForm?.Name??creature.Definition)+" · "+creature.Id.Substring(0,8),()=>{selected=creature.Id;return Result<Unit>.Success(Unit.Value);});
            }
            if(owned.IsSuccess&&owned.Value.Individuals.FirstOrDefault(x=>x.IsSettled&&x.Id==selected) is CapturedIndividual active)
            {
                string Id()=>Guid.NewGuid().ToString("N");
                var progress=growth.GetGrowth(Collection,active.Id,Deployment);
                if(progress.IsSuccess)
                {
                    var g=progress.Value;var o=g.Origins;
                    Label("等级 "+g.Level+"　经验 "+(g.NextLevelExperience==0?"已满":g.Experience+" / "+g.NextLevelExperience)+"　资质 "+g.Aptitude);
                    Label("魔力 "+o.Magic+"　精神 "+o.Spirit+"　幸运 "+o.Luck+"　感知 "+o.Perception);
                    Label("基础生命 "+g.Attributes.Health+"　攻击 "+g.Attributes.Attack+"　护甲 "+g.Attributes.Defense+"　意图能量 "+g.IntentEnergy);
                }
                else Label(progress.Error.Message);
                var next=dev.PreviewLoadout(Collection,active.Id,Deployment);
                if(next.IsSuccess&&next.Value.EquipmentStats is EquippedBattleStats effects)
                {
                    var loadout=next.Value;
                    Label("下次出战　生命 "+loadout.Attributes.Health+"　攻击 "+loadout.Attributes.Attack+"　护甲 "+loadout.Attributes.Defense
                        +"　意图能量 "+((loadout.Growth?.IntentEnergy??0)+effects.IntentEnergy)+"　速度 "+(100+effects.Initiative));
                    foreach(var opening in effects.OpeningStatuses)Label("开场状态 "+opening.Key+" × "+opening.Value);
                    foreach(var bonus in effects.AppliedSets)Label("已生效套装 "+bonus);
                }
                else if(!next.IsSuccess)Label(next.Error.Message);
                Button("Select","设为本局出战精灵",()=>AsUnit(dev.SelectDeployment(ctx.Scope,Collection,active.Id,Id())));
                Button("Deselect","清除本局出战选择",()=>AsUnit(dev.SelectDeployment(ctx.Scope,Collection,null,Id())));
                foreach(var r in new[]{("Vitality","耐力"),("Strength","攻击")})
                    Button(r.Item1,r.Item2+"训练 · "+(active.Training.TryGetValue("Terrias/"+r.Item1,out int level)?level:0),()=>AsUnit(dev.Train(Collection,active.Id,active.Revision,"Terrias/"+r.Item1,Id())));
                foreach(var kit in new[]{("TenacityFlower","勋绩之花"),("TenacityPlume","昭武翎羽")})
                    Button(kit.Item1,"领取"+kit.Item2,()=>AsUnit(dev.GrantEquipment(Collection,"Terrias/"+kit.Item1,"capture-kit/"+active.OriginalCapture+"/"+kit.Item1)));
                var gear=dev.GetEquipment(Collection);
                if(gear.IsSuccess)foreach(var piece in gear.Value.Where(x=>x.EquippedBy==null||x.EquippedBy==active.Id))
                {
                    string name=piece.Rule+" · "+piece.Level+"级";
                    if(piece.EquippedBy==null)Button("Wear"+piece.Id,"装备 "+name,()=>AsUnit(dev.Equip(Collection,active.Id,active.Revision,piece.Id,Id())));
                    else if(active.Equipment.FirstOrDefault(x=>x.Value==piece.Id).Key is string slot)
                        Button("Remove"+piece.Id,"卸下 "+name,()=>AsUnit(dev.Unequip(Collection,active.Id,active.Revision,slot,Id())));
                    Button("Raise"+piece.Id,"强化 "+name,()=>AsUnit(dev.Enhance(Collection,piece.Id,piece.Revision,Id())));
                }
            }
            if(message.Length>0)Label(message);
            return new ViewComponent("Window",ComponentKind.Column,children:new[]{new ViewComponent("Rows",ComponentKind.Scroll,children:rows),new ViewComponent("Close",ComponentKind.Button,"关闭")});
        }
    }
}
