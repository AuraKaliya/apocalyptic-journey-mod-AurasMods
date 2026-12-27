using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using CardHandOutcome=Aura.Core.Api.Combat.Cards.HandOutcome;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Combat.Cards;
using Aura.Core.Combat.Effects;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Core.State.Random;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Witch.Core;
using Witch.UI.Window;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private ChoiceRouter choiceRouter=null!;
        private RandomStreams streams=null!;
        private OperationCoordinator transactions=null!;
        private CombatEffectsService? boardEffects;
        private (bool Enemy,int Delta,CareerBuffPolarity Polarity) settledBuff;
        private bool applyingBonus;
        // AddDescription leaves an untargeted damage value signed. Hit rejects non-positive damage.
        // Keep the host's target colours and all other description fields intact.
        internal static void NormalizeDamagePreview(IDictionary<string,string> variables)
        {
            if(variables.TryGetValue("DesVal1",out var text)&&
                int.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int damage)&&damage<0)
                variables["DesVal1"]="0";
        }
        internal int AdjustBuff(StatusManager? sourceUnit,string id,int requested)
        {
            if(applyingBonus||requested<=0||sourceUnit==null||!ReferenceEquals(sourceUnit,FightPlayer.Instance?.Status)||
                CombatCardService.CurrentEffectStep==null||Polarity(id)==CareerBuffPolarity.Any)return requested;
            int total=requested;
            applyingBonus=true;
            try
            {
                foreach(var a in active.Values.Where(a=>a.BuffBonus.HasValue&&Live(a)&&ReferenceEquals(a.Unit,sourceUnit)).OrderBy(a=>a.Rule.Provider,StringComparer.Ordinal).ThenBy(a=>a.Rule.Spec.Career,StringComparer.Ordinal))
                {
                    var plan=a.BuffBonus!.Value;
                    if(!plan.Owner.IsActive||id==plan.Counter||plan.Excluded.Contains(id))continue;
                    var budget=sourceUnit.GetBuff(plan.Counter)?.buffConfig;
                    if(budget==null||budget.Level<plan.Cost)continue;
                    int before=budget.Level;budget.Level=before-plan.Cost;
                    if((sourceUnit.GetBuff(plan.Counter)?.buffConfig?.Level??0)==before-plan.Cost)total=(int)Math.Min(int.MaxValue,(long)total+plan.Add);
                }
            }
            catch(Exception ex){Diag.For(log, "career.buff-bonus-failed")?.Write(("id", id), ("reason", ex.GetBaseException()));}
            finally{applyingBonus=false;}
            return total;
        }
        private readonly List<Func<bool>> waitingForHand=new List<Func<bool>>();
        internal void ConfigureBoard(ChoiceRouter choices,RandomStreams random,OperationCoordinator ledger,CombatEffectsService effects)
        {choiceRouter=choices;streams=random;transactions=ledger;cards.CareerPrices=Prices;boardEffects=effects;effects.RecordOutcome+=OnSettledBuff;ConfigurePartyCards();ConfigureFields();ConfigureTargetedSkills();ConfigureTradeCommands();
            cards.CareerPhysicalTags=(id,native)=>physicalTags.Count>0&&cards.Current is ScopeRef scope&&physicalTags.TryGetValue((scope,id),out var overlay)?
                overlay.Merge(native):native;}
        internal static CareerBuffPolarity Polarity(string id)
        {
            var row=GameConfigManager.Instance.GetTable(DataType.Buff)?.GetOneById(id);
            if(row==null||!row.TryGetValue("Type",out var type))return CareerBuffPolarity.Any;
            return type=="正面"||type=="Positive"?CareerBuffPolarity.Positive:type=="负面"||type=="Negative"?CareerBuffPolarity.Negative:CareerBuffPolarity.Any;
        }
        private void OnSettledBuff(CombatSettlement fact,CombatHostUnit target)
        {
            if(fact.Kind!=CombatEffectKind.AddBuff||fact.BuffDelta<=0||fact.Outcome!=CombatOutcome.Applied)return;
            bool received=ReferenceEquals(target.Identity,FightPlayer.Instance?.Status);
            bool applied=fact.Source.Executor!=null&&fact.Source.Owner.Equals(scopes.LocalPlayer);
            if(!received&&!applied)return;
            var prior=settledBuff;settledBuff=(target.Team==CombatTeam.Enemies,fact.BuffDelta,Polarity(fact.ActualType));
            try
            {
                foreach(var a in active.Values.ToArray())
                {
                    if(!a.Battle.Equals(fact.Target.Battle)||!Live(a))continue;
                    if(applied&&a.Unit.InstanceId==fact.Source.Executor!.InstanceId)Send(a,CareerMoment.AppliedBuff,fact.ActualType);
                    if(received&&ReferenceEquals(a.Unit,target.Identity))Send(a,CareerMoment.ReceivedBuff,fact.ActualType);
                }
            }
            finally{settledBuff=prior;}
        }
        private IReadOnlyList<CardCostContribution> Prices(CardRecord card,CardCostQuote quote)=>Prices(card,quote,null);
        internal IReadOnlyList<CardCostContribution> Prices(CardRecord card,CardCostQuote quote,IStatusManager? seat)
        {
            var applicable=active.Values.Where(a=>a.Pricing!=null&&a.PricingOwner?.IsActive==true&&a.Battle.Equals(quote.Battle)&&Live(a)).ToArray();
            var result=new List<CardCostContribution>();
            if(seat==null)AddDifficultyPrices(quote,result);
            foreach(var a in applicable)
            {
                try
                {
                    var buffs=(seat??a.Unit).GetBuffs().Where(x=>x?.buffConfig!=null).GroupBy(x=>x.buffConfig.BuffId)
                        .ToDictionary(g=>g.Key,g=>g.Sum(b=>Math.Max(0,b.buffConfig.Level)),StringComparer.Ordinal);
                    using var guard=ExecutionGuard.Restrict(a.PricingOwner!,null);
                    var proposed=a.Pricing!(new CareerPriceQuery(card.Definition,Array.AsReadOnly(card.Tags),quote,buffs));
                    if(proposed.Count>8||proposed.Any(x=>x==null||!ValidId(x.LocalId)||!x.Fixed.HasValue||x.Fixed<0||
                        x.Selector!=CostSelector.BattleInstance||x.Match!=card.Id||x.Lifetime!=CostLifetime.Battle||x.NextAcceptedPlay))continue;
                    result.AddRange(proposed.Select(x=>new CardCostContribution(a.Rule.Provider,x,0)));
                }
                catch(Exception ex){Diag.For(log, "career.price-rejected")?.Write(("provider", a.Rule.Provider), ("reason", ex.GetBaseException()));}
            }
            return result;
        }
        internal bool CanUseBaseWorkshopPrices(ScopeRef scope)=>DifficultyQuoteReady(scope)&&
            (!personalDifficulties.TryGetValue(scope,out var seat)||seat.Prices.Length==0)&&
            !active.Values.Any(a=>a.Pricing!=null&&a.PricingOwner?.IsActive==true&&a.Battle.Equals(scope)&&Live(a));
        internal ICareerBoardApi BindBoard(SessionAccess access)=>new BoardReader(this,access);
        internal event Action<ScopeRef,StatusManager,string,string,string,string,string,string>? OriginalTextWritten;
        private void NoteBoardWrite(ScopeRef scope,StatusManager body,string career,string field,string before,string after)
        {
            if(OriginalTextWritten==null||CombatCardService.CurrentPlayId is not string play||CombatCardService.CurrentEffectStep is not string step)return;
            foreach(Action<ScopeRef,StatusManager,string,string,string,string,string,string> listener in OriginalTextWritten.GetInvocationList())
                try{listener(scope,body,career,field,play,step,before,after);}
                catch(Exception e){Diag.For(log, "career.original-board-observer-failed")?.Write(("reason", e.GetBaseException()));}
        }
        internal event Action<ScopeRef>? BoardsChanged;
        internal string DisplayField(ScopeRef battle,string career,string field)
        {
            if(active.TryGetValue(career,out var state)&&state.Battle.Equals(battle)&&Live(state)&&
                ReferenceEquals(state.Unit,FightPlayer.Instance?.Status)&&state.Text.TryGetValue(field,out var text))return text;
            return "";
        }
        private readonly HashSet<ScopeRef> dirtyBoards=new HashSet<ScopeRef>();
        private sealed class BoardReader:ICareerBoardApi,ILocalCareerApi
        {
            private readonly CareerRuleService service;private readonly SessionAccess access;
            internal BoardReader(CareerRuleService service,SessionAccess access){this.service=service;this.access=access;}
            public Result<bool> HasCareer(ScopeRef battle,string career)
            {
                var check=access.CheckRead(battle);if(!check.IsSuccess)return Result<bool>.Failure(check.Error);
                return Result<bool>.Success(battle.Kind==ScopeKind.Battle&&access.HasLocalPlayer&&
                    service.active.TryGetValue(career,out var state)&&state.OwnCareer&&state.Battle.Equals(battle)&&service.Live(state)&&
                    ReferenceEquals(state.Unit,FightPlayer.Instance?.Status));
            }
            public Result<IDisposable> ObserveBoards(Action<ScopeRef> changed)
            {
                var health=access.CheckControl();if(!health.IsSuccess)return Result<IDisposable>.Failure(health.Error);
                if(changed==null)return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"Missing board observer.");
                void OnBoard(ScopeRef scope){if(access.CheckRead(scope).IsSuccess)using(ExecutionGuard.Restrict(access))changed(scope);}
                var lease=new BoardListener(access,()=>service.BoardsChanged-=OnBoard);
                service.BoardsChanged+=OnBoard;access.OnClose(lease.Dispose);return Result<IDisposable>.Success(lease);
            }
            public Result<Unit> RegisterPartyCards(string career,string version,IReadOnlyList<string> definitions,Func<CareerPartyCard,CareerPartyResult> resolve,string? resetOnBuffRemoved=null)
                =>service.RegisterPartyCards(access,career,version,definitions,resolve,resetOnBuffRemoved);
            public Result<IReadOnlyList<CareerDrawReceipt>> GetPartyDraws(ScopeRef battle,OwnerRef player)
            {
                var check=access.CheckRead(battle);if(!check.IsSuccess)return Result<IReadOnlyList<CareerDrawReceipt>>.Failure(check.Error);
                if(battle.Kind!=ScopeKind.Battle||!access.HasLocalPlayer||!access.LocalPlayer.Equals(player))
                    return Result<IReadOnlyList<CareerDrawReceipt>>.Failure(CoreErrorCode.NotAuthorized,"Draw receipts belong to the original battle recipient.");
                var rows=service.localOrders.Concat(service.terminalOrders).Where(p=>p.Key.Scope.Equals(battle)&&p.Value.Receiver==player.Id)
                    .OrderBy(k=>k.Key.Id,StringComparer.Ordinal).Select(k=>k.Value.Receipt()).ToArray();
                return Result<IReadOnlyList<CareerDrawReceipt>>.Success(rows);
            }
            public Result<IReadOnlyDictionary<string,string>> GetBoard(ScopeRef battle,OwnerRef player,string career)
            {
                var check=access.CheckRead(battle);if(!check.IsSuccess)return Result<IReadOnlyDictionary<string,string>>.Failure(check.Error);
                if(!player.Equals(access.LocalPlayer))return Result<IReadOnlyDictionary<string,string>>.Failure(CoreErrorCode.NotAuthorized,"Private career board belongs to another combatant.");
                if(!service.active.TryGetValue(career,out var current)||!service.Live(current)||!current.Battle.Equals(battle))
                    return Result<IReadOnlyDictionary<string,string>>.Failure(CoreErrorCode.SourceUnavailable,"The requested battle board is unavailable.");
                return Result<IReadOnlyDictionary<string,string>>.Success(new Dictionary<string,string>(current.Text,StringComparer.Ordinal));
            }
        }
        private sealed partial class Turn
        {
            private int randomCall;
            public ScopeRef Battle { get {CheckRead();return active.Battle??host.cards.Current??throw new InvalidOperationException("The original battle has ended.");} }
            public OwnerRef Player { get {CheckRead();return ActorFrame!=null?new OwnerRef(OwnerKind.Player,ActorFrame.Actor.InstanceId):source.LocalPlayer;} }
            public int Health { get {CheckRead();return executor.Self.CurHp;} }
            public bool SettledOnEnemy { get {CheckRead();return Moment==CareerMoment.AppliedBuff&&host.settledBuff.Enemy;} }
            public int SettledBuffDelta { get {CheckRead();return Moment==CareerMoment.AppliedBuff||Moment==CareerMoment.ReceivedBuff?host.settledBuff.Delta:0;} }
            public CareerBuffPolarity SettledPolarity { get {CheckRead();return Moment==CareerMoment.AppliedBuff||Moment==CareerMoment.ReceivedBuff?host.settledBuff.Polarity:CareerBuffPolarity.Any;} }
            internal CardCostQuote? PreludeQuote;
            public string? PlayId { get {CheckRead();return ActorFrame!=null?ActorFrame.Action:frozenTradeAction??host.cards.DispatchPlay??CombatCardService.CurrentPlayId;} }
            public IReadOnlyList<CostModifierSpec> AppliedPrices
            {
                get
                {
                    CheckRead();var quote=ActorFrame!=null?ActorFrame.Price:PreludeQuote??host.cards.DispatchQuote;if(quote==null)return Array.Empty<CostModifierSpec>();
                    bool Won(CostModifierSpec rule,CostTarget column,int final)
                    {
                        return (rule.Target==CostTarget.Both||rule.Target==column)&&rule.Fixed==final&&
                            !quote.Conflicts.Any(s=>s.StartsWith(column+":",StringComparison.Ordinal))&&
                            !quote.Contributions.Any(x=>x.Spec.Fixed.HasValue&&(x.Spec.Target==column||x.Spec.Target==CostTarget.Both)&&x.Spec.Priority>rule.Priority);
                    }
                    return quote.Contributions.Where(x=>x.Provider==source.Provider.Value&&x.Revision.Value==0&&
                        (Won(x.Spec,CostTarget.Threshold,quote.Threshold)||Won(x.Spec,CostTarget.Debit,quote.Debit))).Select(x=>x.Spec).ToArray();
                }
            }
            public void SetPricing(Func<CareerPriceQuery,IReadOnlyList<CostModifierSpec>> evaluate)
            {Check();active.Pricing=evaluate??throw new ArgumentNullException(nameof(evaluate));active.PricingOwner=source;host.cards.Source?.RefreshCosts();}
            public string ReadText(string key){CheckRead();return active.Text.TryGetValue(key,out var value)?value:"";}
            public void WriteText(string key,string value){Check();if(!ValidId(key)||value==null)throw new ArgumentException("Invalid career field.");
                if(!active.Text.TryGetValue(key,out var prior)||prior!=value)
                {
                    active.Text[key]=value;host.dirtyBoards.Add(Battle);
                    if(ActorFrame==null&&active.Unit is StatusManager body&&ReferenceEquals(body,FightPlayer.Instance?.Status))
                        host.NoteBoardWrite(Battle,body,active.Rule.Spec.Career,key,prior??"",value);
                }}
            // Native card faces run InitScript during adventure loading, before Fight_Start owns any zones.
            private bool AdventureCardPreview=>Moment==CareerMoment.CardPrepared&&ActorFrame==null&&
                !active.Battle.HasValue&&host.scopes.OfKind(ScopeKind.Battle).Count==0;
            public IReadOnlyList<CombatCardView> Cards()
            {
                CheckRead();
                if(AdventureCardPreview)return Array.Empty<CombatCardView>();
                return ActorFrame?.Cards()??host.cards.Bind(source).GetCardZones(Battle,Player).Value.Cards;
            }
            private static string Field(IDictionary<string,string> row,string key,string fallback="")=>row.TryGetValue(key,out var value)?value:fallback;
            private static CareerCardDefinition DefinitionRow(string id,Dictionary<string,string> row,bool enabled)
            {
                var tags=Field(row,"Tag").Split(new[]{',','、',';','|',' '},StringSplitOptions.RemoveEmptyEntries);
                int.TryParse(Field(row,"Rarity","1"),out var tier);
                string name=row.Localize("Name");
                var names=row.Where(x=>x.Key=="CNName"||x.Key.StartsWith("Name",StringComparison.Ordinal)).Select(x=>x.Value).Distinct().ToArray();
                return new CareerCardDefinition(id,string.IsNullOrEmpty(name)?id:name,tier,Array.AsReadOnly(tags),Array.AsReadOnly(names),enabled);
            }
            public CareerCardDefinition? CardInfo(string definition)
            {
                CheckRead();var game=GameConfigManager.Instance;
                var row=game.AllowedRow(DataType.Card,definition);
                if(row==null)return null;
                bool enabled=Singleton<GameRuntimeData>.Instance?.UseCardPack!=null&&game.CardPackCheck(new List<Dictionary<string,string>>{row}).Count!=0;
                return DefinitionRow(definition,row,enabled);
            }
            public IReadOnlyList<CareerCardDefinition> Definitions(string? tag=null)
            {
                CheckRead();var table=GameConfigManager.Instance.GetTable(DataType.Card);
                if(table?.dataDic==null)return Array.Empty<CareerCardDefinition>();
                var rows=GameConfigManager.Instance.AllowedRows(DataType.Card);
                var enabled=Singleton<GameRuntimeData>.Instance?.UseCardPack==null?new HashSet<Dictionary<string,string>>():
                    GameConfigManager.Instance.CardPackCheck(rows.ToList()).ToHashSet();
                return rows.Select(x=>DefinitionRow(x["Id"],x,enabled.Contains(x))).Where(x=>tag==null||x.Tags.Contains(tag)).OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray();
            }
            public void Give(string definition,CardZone zone=CardZone.Hand,string? tag=null)
            {
                Check();if(ActorFrame!=null){ActorFrame.Give!(definition,zone,tag);return;}
                var deck=host.cards.Source;if(deck==null||!deck.CanGenerate(definition))throw new InvalidOperationException("Unknown native card "+definition);
                GiveNative(deck.Generate(definition),zone,tag);
            }
            public void GivePrepared(string definition,IReadOnlyList<string> tags,int? fixedBattleCost=null)
            {
                Check();
                if(ActorFrame!=null){ActorFrame.Grant(definition,null,tags,fixedBattleCost,null);return;}
                var deck=host.cards.Source;if(deck==null||!deck.CanGenerate(definition)||tags==null||tags.Any(t=>!ValidId(t))||fixedBattleCost<0)
                    throw new InvalidOperationException("Invalid prepared card or physical contributions.");
                string instance=deck.Generate(definition);foreach(var tag in tags.Distinct(StringComparer.Ordinal))host.StagePhysicalTag(Battle,instance,tag,active.Rule.Provider);
                GiveNative(instance,CardZone.Hand,null);
                if(fixedBattleCost.HasValue)ModifyCost(new CostModifierSpec("Prepared."+instance,CostLifetime.Battle,CostTarget.Both,CostSelector.BattleInstance,instance,fixedValue:fixedBattleCost));
            }
            private bool OriginalBoard(ScopeRef battle,OwnerRef player,string room)
            {
                var fight=FightManager.Instance;
                return source.IsActive&&source.LocalPlayer.Equals(player)&&host.scopes.IsLive(battle)&&host.cards.Current.Equals(battle)&&
                    host.network.CurrentMembership.RoomId==room&&fight!=null&&fight.fightType!=FightType.Win&&fight.fightType!=FightType.Loss&&fight.fightType!=FightType.Escape&&
                    ReferenceEquals(RoleTable.Instance?.Career,active.Executor.dataConfig)&&ReferenceEquals(active.Unit,FightPlayer.Instance?.Status)&&ReferenceEquals(active.Unit,executor.Self);
            }
            private void GiveNative(string instance,CardZone zone,string? tag)
            {
                var deck=host.cards.Source??throw new InvalidOperationException("No native battle deck.");
                if(tag!=null)host.StagePhysicalTag(Battle,instance,tag,active.Rule.Provider);
                if(zone==CardZone.Hand)deck.Queue(instance);
                else if(zone==CardZone.DrawPile||zone==CardZone.Discard)deck.Move(instance,zone,PilePosition.Top);
                else throw new ArgumentOutOfRangeException(nameof(zone));
            }
            private string? selectedForBurn;
            public bool Burn(string instance)
            {
                Check();if(ActorFrame!=null)return ActorFrame.Move(instance,true);
                var card=Cards().FirstOrDefault(c=>c.InstanceId==instance&&(c.Zone==CardZone.Hand||c.Zone==CardZone.DrawPile||c.Zone==CardZone.Discard));
                if(card==null)return false;
                if(host.cards.Source is NativeCombatCards native)
                {
                    if(card.Zone==CardZone.Hand)return native.BurnEncounterCard(instance,card.Zone,instance==selectedForBurn);
                    native.BurnPileCard(instance,executor.Self.InstanceId);
                }
                else host.cards.Source!.Move(instance,CardZone.Removed,PilePosition.Top);
                return Cards().Any(c=>c.InstanceId==instance&&c.Zone==CardZone.Removed);
            }
            public void MarkCard(string instance,string tag)
            {
                Check();
                if(ActorFrame!=null)
                {
                    if(Cards().Any(c=>c.InstanceId==instance&&c.Zone==CardZone.Hand))ActorFrame.Mark(instance,tag);
                    return;
                }
                if(Cards().Any(x=>x.InstanceId==instance&&x.Zone!=CardZone.Removed))host.StagePhysicalTag(Battle,instance,tag,active.Rule.Provider);
            }
            public CardCostQuote GetPrice(string instance)
            {
                CheckRead();
                if(ActorFrame!=null)return ActorFrame.Quote?.Invoke(instance)??throw new InvalidOperationException("投影缺少当前手牌的实际费用。");
                return host.cards.Bind(source).GetCardCostQuote(Battle,Player,instance).Value;
            }
            public void DrawMarked(int count,string tag,Action<ICareerBoardTurn> settled)
            {
                Check();
                if(ActorFrame!=null)
                {
                    var prior=new HashSet<string>(Cards().Where(c=>c.Zone==CardZone.Hand).Select(c=>c.InstanceId));
                    ActorFrame.Draw(count);
                    foreach(var row in Cards().Where(c=>c.Zone==CardZone.Hand&&!prior.Contains(c.InstanceId)))ActorFrame.Mark(row.InstanceId,tag);
                    settled(this);return;
                }
                var battle=Battle;var player=Player;var room=host.network.CurrentMembership.RoomId;var api=host.cards.Bind(source);
                var request=new HandEntryRequest(HandEntryKind.Draw,count:count);
                var preview=api.PreviewHandEntry(battle,player,request,new OverflowPolicy()).Value;
                var operation=InOperation("career.draw.hand",tx=>{_ =api.RequestHandEntry(tx,player,preview.Zones.Revision,request,new OverflowPolicy()).Value;return tx.Operation;});
                bool Resume()
                {
                    if(!OriginalBoard(battle,player,room)){Diag.For(host.log, "career.draw-abandoned")?.Write(("operation", operation.Value), ("reason", "original-player-or-battle-ended"));return true;}
                    var got=api.GetHandEntry(battle,player,operation);if(!got.IsSuccess){Diag.For(host.log, "career.draw-receipt-unavailable")?.Write(("operation", operation.Value), ("reason", got.Error.Message));return true;}
                    foreach(var line in got.Value.Lines.Where(l=>l.InstanceId!=null&&(l.Outcome==CardHandOutcome.Queued||l.Outcome==CardHandOutcome.Entered)))
                        host.StagePhysicalTag(battle,line.InstanceId!,tag,active.Rule.Provider);
                    if(got.Value.Lines.Any(l=>l.Outcome==CardHandOutcome.Queued))return false;
                    var next=new Turn(host,active,executor,Moment,Definition,Debit,CardTags,source,()=>OriginalBoard(battle,player,room));
                    try{settled(next);}finally{next.Closed=true;}return true;
                }
                if(!Resume())host.waitingForHand.Add(Resume);
            }
            private T InOperation<T>(string tag,Func<IWriteTransaction,T> perform)
            {
                Check();var api=host.transactions.Bind(source);
                var begin=api.BeginOperation(new OperationRequest(Battle,Guid.NewGuid().ToString("N"),Player,tag)).Value;
                var tx=begin.Transaction??throw new InvalidOperationException("The native career invocation already has a receipt.");
                try
                {
                    var output=perform(tx);var committed=api.Commit(tx).Value;
                    if(committed.Status!=OperationStatus.Committed)throw new InvalidOperationException(committed.Reason);return output;
                }
                catch{api.Cancel(tx,CancelReason.PrerequisiteLost);throw;}
            }
            public void ModifyCost(CostModifierSpec spec)
            {
                if(ActorFrame!=null)
                {
                    Check();
                    if(ActorFrame.ModifyPrice!=null&&CostLedger.IsBattleDefinitionAdd(spec))
                    {
                        ActorFrame.ModifyPrice(source.Provider.Value,spec);
                        return;
                    }
                    if(spec.Selector!=CostSelector.BattleInstance||spec.Match==null||spec.Fixed==null||spec.Target!=CostTarget.Both||spec.Lifetime!=CostLifetime.Battle)
                        throw new InvalidOperationException("投影暂不支持此费用修改。");
                    ActorFrame.Cost(spec.Match,spec.Fixed.Value);return;
                }
                Check();var api=host.cards.Bind(source);var old=api.GetCostModifiers(Battle,Player).Value.FirstOrDefault(m=>m.Provider==source.Provider.Value&&m.Spec.LocalId==spec.LocalId);
                InOperation("career.cost",tx=>old==null?api.ApplyCardCostModifier(tx,Player,spec).Value:api.UpdateCardCostModifier(tx,Player,old.Revision,spec).Value);
            }
            public void ForgetCost(string localId)
            {
                if(ActorFrame!=null)throw new InvalidOperationException("投影不能移除真人玩家的费用规则。");
                Check();var api=host.cards.Bind(source);var old=api.GetCostModifiers(Battle,Player).Value.FirstOrDefault(m=>m.Provider==source.Provider.Value&&m.Spec.LocalId==localId);
                if(old!=null)InOperation("career.cost.remove",tx=>api.RemoveCardCostModifier(tx,Player,localId,old.Revision).Value);
            }
            public string DrawRandom(string pool,IReadOnlyList<RandomCandidate> candidates)
            {
                Check();if(ActorFrame?.Roll is {} seatRoll)return seatRoll(candidates);
                var api=host.streams.Bind(source);
                string identity=active.Rule.Spec.Career+"/"+pool;
                if(ActorFrame!=null)identity="projection/"+ActorFrame.Deployment+"/"+identity;
                string sourceSeed=Battle.InstanceId+"/"+Player.Id+"/"+identity;
                ulong seed=ulong.Parse(AtomicFileStore.Key(sourceSeed).Substring(0,16),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
                var stream=api.OpenStream(Battle,Player,identity,seed,null).Value;
                string? origin=frozenTradeAction??(ActorFrame!=null?ActorFrame.Action+"/"+ActorFrame.Step:Moment==CareerMoment.FieldResolved?OriginalAction:CombatCardService.CurrentEffectStep??host.cards.DispatchPlay);
                string intent=origin==null?Guid.NewGuid().ToString("N"):AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{active.Rule.Spec.Career,
                    Definition,Moment.ToString(),origin,pool,(++randomCall).ToString(CultureInfo.InvariantCulture)}));
                var operations=host.transactions.Bind(source);var start=operations.BeginOperation(new OperationRequest(Battle,"career/rng/"+intent,Player,"career.draw",
                    JsonConvert.SerializeObject(candidates.Select(c=>new{c.Id,c.Weight})))).Value;
                DrawReceipt roll;
                if(start.Transaction is IWriteTransaction tx)
                {
                    try
                    {
                        var revision=api.SetPool(stream,api.Read(stream).Value.PoolRevision,candidates).Value;
                        roll=api.Draw(tx,new RandomDrawRequest(stream,revision,1,true)).Value;
                        var committed=operations.Commit(tx).Value;if(committed.Status!=OperationStatus.Committed)throw new InvalidOperationException(committed.Reason);
                    }
                    catch{operations.Cancel(tx,CancelReason.PrerequisiteLost);throw;}
                }
                else roll=api.GetReceipt(stream,start.Operation).Value;
                if(roll.Failure!=null)throw new InvalidOperationException(roll.Failure.Message);
                return roll.Candidates.Single();
            }
            public void Choose(string title,IReadOnlyList<ChoiceOption> options,bool canCancel,Action<ICareerBoardTurn,string?> finish,bool requireOriginalTarget=false)
            {
                Check();
                if(ActorFrame!=null)
                {
                    if(options.Count==0&&!canCancel)throw new InvalidOperationException("投影没有合法选择。");
                    var ids=options.Select(x=>x.Id).ToArray();
                    var picked=ActorFrame.PickOption?.Invoke(ids,canCancel);
                    if(!ActorFrame.Live()||requireOriginalTarget&&(ActorFrame.Target is not { CurHp:>0 } unit||
                        !FightManager.Instance.statuses.TryGetValue(unit.InstanceId,out var present)||!ReferenceEquals(present,unit)))return;
                    finish(this,picked!=null&&ids.Contains(picked)?picked:canCancel?null:ids[0]);return;
                }
                var originalBattle=Battle;var originalPlayer=Player;var originalTarget=executor.Target;var room=host.network.CurrentMembership.RoomId;
                var request=new ChoiceRequest(Guid.NewGuid().ToString("N"),originalBattle,title,options,canCancel,false,true);
                string? originalPlay=CombatCardService.CurrentPlayId,originalStep=CombatCardService.CurrentEffectStep;
                void ReportForm(Exception error)=>Diag.For(host.log,"career.form-payment")?.Write(
                    ("scope",originalBattle.InstanceId),("play",originalPlay),("step",originalStep),("choice",request.Id),("reason",error.GetBaseException()));
                bool finished=false;
                Result<Unit> Complete(string? selected)
                {
                    if(finished)return Result<Unit>.Success(Unit.Value);
                    if(!OriginalBoard(originalBattle,originalPlayer,room))
                        return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The original career selection no longer exists.");
                    if(requireOriginalTarget&&(originalTarget==null||originalTarget.CurHp<=0||!FightManager.Instance.statuses.TryGetValue(originalTarget.InstanceId,out var live)||!ReferenceEquals(live,originalTarget)))
                        return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The originally selected combat target has retired.");
                    var previous=executor.Target;executor.Target=originalTarget;
                    var next=new Turn(host,active,executor,Moment,Definition,Debit,CardTags,source,()=>OriginalBoard(originalBattle,originalPlayer,room));
                    try{finish(next,selected);finished=true;return Result<Unit>.Success(Unit.Value);}
                    catch(ChoiceRouter.RetrySelection retry){ReportForm(retry);throw;}
                    catch(Exception ex) when(active.Rule.Spec.FormSource==Definition)
                    {
                        ReportForm(ex);
                        return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"化身牌的发放结果未确认，请先查看手牌和弃牌堆。");
                    }
                    finally{next.Closed=true;executor.Target=previous;}
                }
                var opened=host.choiceRouter.Bind(source).Request(request,selection=>Complete(selection),s=>{
                    if(s.Status==ChoiceStatus.Cancelled)host.waitingForHand.Add(()=>
                    {
                        var result=Complete(null);if(!result.IsSuccess)Diag.For(host.log, "career.choice-cancelled")?.Write(("reason", result.Error.Message));
                        return true;
                    });
                });
                if(!opened.IsSuccess)throw new InvalidOperationException(opened.Error.Message);
            }
            public void ChangeHealth(int delta){if(delta!=0)Act(CareerTargets.Self,()=>executor.ChangeHp(N(delta)));}
            private static bool Matches(IBuffItemConfig buff,CareerBuffPolarity polarity)=>polarity==CareerBuffPolarity.Any||
                (polarity==CareerBuffPolarity.Positive?(buff.Type=="正面"||buff.Type=="Positive"):(buff.Type=="负面"||buff.Type=="Negative"));
            public int BuffKinds(CareerTargets target,CareerBuffPolarity polarity=CareerBuffPolarity.Any)
            {
                int count=0;Act(target,()=>{CheckActorResults(executor.Object);count=executor.Object.Sum(x=>x.GetBuffs().Count(b=>b?.buffConfig!=null&&b.buffConfig.Level>0&&Matches(b.buffConfig,polarity)));},readOnly:true);return count;
            }
            public void AdjustBuffs(CareerTargets target,CareerBuffPolarity polarity,int add,bool doubleCurrent=false)
            {
                Act(target,()=>{
                    foreach(var status in executor.Object.ToArray())
                    foreach(var b in status.GetBuffs().Where(x=>x?.buffConfig!=null&&Matches(x.buffConfig,polarity)).ToArray())
                    {
                        executor.Object.Clear();executor.Object.Add(status);executor.status=status;
                        int change=doubleCurrent?b.buffConfig.Level:add;
                        if(change!=0)executor.AddBuff(b.buffConfig.BuffId,N(change));
                    }
                });
            }
            public void DoubleShields(CareerTargets target)=>Act(target,()=>{foreach(var status in executor.Object.ToArray())if(status.Defend>0)status.Defend=(int)Math.Min(int.MaxValue,(long)status.Defend*2);});
            public bool OwnsBlessing(string id){CheckRead();return ActorFrame?.OwnBlessing(id)??RoleTable.Instance.blessingConfigs.Any(c=>c!=null&&Field(c.data,"Id")==id);}
            public bool OwnsRelic(string id){CheckRead();return ActorFrame?.OwnRelic(id)??RoleTable.Instance.relicList.Any(c=>c!=null&&Field(c.data,"Id")==id);}
            public bool GiveBlessing(string id)
            {
                Check();if(ActorFrame!=null)return active.Rule.Spec.Equipment.Contains(id)&&ActorFrame.GrantBlessing(id);
                var role=RoleTable.Instance;string? step=CombatCardService.CurrentEffectStep;
                if(step==null||role==null||role.Id!=Player.Id||!active.Rule.Spec.Equipment.Contains(id)||GameConfigManager.Instance.AllowedRow(DataType.Bless,id)==null)return false;
                string key="Aura.Career.Bless/"+AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{Player.Id,source.Provider.Value,active.Rule.Spec.Career,step}));
                if(role.SpecialVarMap.TryGetValue(key,out var stored))
                {
                    var proof=JsonConvert.DeserializeObject<GiftProof>(stored);
                    if(proof==null||proof.Player!=Player.Id||proof.Step!=step||proof.Definition!=id)return false;
                    if(proof.Completed)return true;
                    if(!role.blessingConfigs.Any(c=>c!=null&&c.InstanceID==proof.Instance&&Field(c.data,"Id")==id))return false;
                    proof.Completed=true;role.SpecialVarMap[key]=JsonConvert.SerializeObject(proof);return true;
                }
                if(OwnsBlessing(id))return false;
                var entry=new DataConfig(id,DataType.Bless);
                var mark=new GiftProof{Player=Player.Id,Step=step,Definition=id,Instance=entry.InstanceID};
                role.SpecialVarMap[key]=JsonConvert.SerializeObject(mark);role.blessingConfigs.Add(entry);mark.Completed=true;role.SpecialVarMap[key]=JsonConvert.SerializeObject(mark);
                var script=entry.scriptExecutor;script.Self=executor.Self;script.Object.Clear();script.Object.Add(executor.Self);script.RunScript("FightScript");
                if(Mirror.NetworkClient.active&&PlayerManager.Instance!=null)PlayerManager.Instance.CmdSyncRoleTable(RoleTable.Instance);
                return OwnsBlessing(id);
            }
            private sealed class GiftProof {public string Player="",Step="",Definition="",Instance="";public bool Completed;}
            public void SetUsable(bool usable){CheckRead();executor.Vars["Usable"]=usable?"1":"0";}
            public void SetDamageDisplay(int amount)
            {
                CheckRead();
                executor.AddDescription("1","Damage",N(amount));
                NormalizeDamagePreview(executor.Vars);
            }
            public void GrantRandomPositiveBuff(int count){if(count>0)Act(CareerTargets.Self,()=>executor.RandomAddGoodBuff(N(count)));}
            public bool HasBuff(string definition){CheckRead();return executor.Self.GetBuff(definition)?.buffConfig!=null;}
            public void SetBuffLevel(string definition,int level,bool keepZero=false)
            {
                Check();if(level<0)throw new ArgumentOutOfRangeException(nameof(level));var b=executor.Self.GetBuff(definition)?.buffConfig;
                if(b==null){if(level>0)AddBuff(definition,level);return;}
                if(level==0&&!keepZero){executor.Self.RemoveBuff(definition);return;}
                b.Level=level;
            }
            public void SetBuffBonus(string counter,int cost,int add,IReadOnlyList<string> excluded)
            {
                Check();if(!ValidId(counter)||cost<1||add<1||excluded==null||excluded.Any(s=>!ValidId(s)))throw new ArgumentException("An incoming buff contribution needs a positive cost and amount.");
                active.BuffBonus=(counter,cost,add,new HashSet<string>(excluded,StringComparer.Ordinal),source);
            }
        }
        private void StagePhysicalTag(ScopeRef scope,string physical,string tag,string provider)
        {
            if(!ValidId(tag))throw new ArgumentOutOfRangeException(nameof(tag));
            ApplyPhysicalTags(scope,physical,provider+"/"+tag,new Marked{Provider=provider,Tags=new[]{tag}});
        }
    }
}
