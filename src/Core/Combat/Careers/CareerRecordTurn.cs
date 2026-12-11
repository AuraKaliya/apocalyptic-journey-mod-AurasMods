using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Adventure.Modes;
using Aura.Core.Combat.Cards;
using Aura.Foundation.Storage;
using Data.Save;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private void ObserveRecordReady(Active actor)
    {
        if(actor.RecordReady||!actor.Battle.HasValue||!NativeCareerStatusImage.CanAct(actor.Unit)||!Live(actor))return;
        var scope=actor.Battle.Value;var room=network.CurrentMembership;
        var id=IsFieldAuthority?RecordAdventureId(GameSaveManager.GetNowSave()):
            fieldSlots.TryGetValue(scope,out var slot)&&slot.Room==room.RoomId&&slot.Membership==room.Generation?slot.AdventureId:"";
        if(string.IsNullOrEmpty(id))return;
        actor.RecordReady=true;Send(actor,CareerMoment.PersonalRecordReady,actor.Rule.Spec.Career);
    }
    private static string RecordAdventureId(SaveInfo? save)
    {
        if(save?.GameVars==null||string.IsNullOrWhiteSpace(save.Name)||string.IsNullOrWhiteSpace(save.CreatedTime))return "";
        if(save.GameVars.TryGetValue("Aura.Shared.Network.AdventureId",out string value)&&Guid.TryParseExact(value,"N",out _))return value;
        return AtomicFileStore.Key(save.Name+"\n"+save.CreatedTime);
    }
    private sealed partial class Turn:ICareerRecordTurn
    {
        private string PreviewRecordIdentity(out RoleTable? role)
        {
            CheckRead();
            role=null;
            if(!source.HasLocalPlayer||RoleTable.Instance is not RoleTable local||local.Id!=Player.Id||
                !ReferenceEquals(executor.Self,active.Unit)||executor.Self.InstanceId!=local.Id)return "";
            var adventures=host.scopes.OfKind(ScopeKind.Adventure);
            if(adventures.Count!=1)return "";
            role=local;
            return host.PersonalAdventureId(adventures[0]);
        }
        private RoleTable OriginalRecordRole()
        {
            CheckRead();
            if(!host.scopes.IsLive(Battle)||!NativeCareerStatusImage.CanAct(executor.Self)||!Player.Id.Equals(executor.Self.InstanceId,StringComparison.Ordinal))
                throw new InvalidOperationException("The original live combatant and personal role are required.");
            return RoleTable.Instance;
        }
        private string ValidateRecordField(string key)
        {
            if(!ValidId(key)||!active.Rule.Spec.PersonalRecordFields.Contains(key)||!key.StartsWith(active.Rule.Provider+".",StringComparison.Ordinal))
                throw new ArgumentException("The provider does not own this personal record.");
            return key;
        }
        public string AdventureIdentity
        {
            get
            {
                if(AdventureCardPreview)return PreviewRecordIdentity(out _);
                OriginalRecordRole();
                var id=host.IsFieldAuthority?RecordAdventureId(GameSaveManager.GetNowSave()):
                    host.fieldSlots.TryGetValue(Battle,out var original)&&original.Room==host.network.CurrentMembership.RoomId&&
                    original.Membership==host.network.CurrentMembership.Generation?original.AdventureId:"";
                if(string.IsNullOrEmpty(id))throw new InvalidOperationException("The original adventure has not been identified.");
                return id;
            }
        }
        public string? ReadRoleRecord(string field)
        {
            CheckRead();ValidateRecordField(field);
            if(AdventureCardPreview)
            {
                var id=PreviewRecordIdentity(out var role);
                return role==null||string.IsNullOrWhiteSpace(id)?null:host.ReadPersonalRecord(role,id,field,reconcile:false);
            }
            return host.ReadPersonalRecord(OriginalRecordRole(),AdventureIdentity,field,reconcile:Moment!=CareerMoment.CardPrepared);
        }
        public CareerRecordReceipt GetRoleRecordReceipt(string field)
        {
            var role=OriginalRecordRole();var j=host.PersonalJournal(AdventureIdentity,role.Id,ValidateRecordField(field));
            string reason=j.Pending.Any(p=>p.Phase=="Applying")?"原身体效果待核":j.LastReason;
            return new CareerRecordReceipt(j.Head,j.Pending.Count,reason);
        }
        public void WriteRoleRecord(string field,string? expected,string value)
        {
            SubmitRoleRecord(RecordAction,field,expected,value,null,CareerStatusFields.None,Array.Empty<string>());
        }
        private string? recordAction;
        public string RecordAction
        {
            get{CheckRead();return recordAction??=AtomicFileStore.Key(Battle.InstanceId+"\n"+Player.Id+"\n"+Moment+"\n"+Definition+"\n"+
                (CombatCardService.CurrentEffectStep??PlayId??Guid.NewGuid().ToString("N")));}
        }
        public bool SubmitRoleRecord(string originalAction,string field,string? expected,string value,CareerStatusImage? nextStatus,
            CareerStatusFields fields,IReadOnlyCollection<string> excludedBuffs,string? replaceBattleCards=null)
        {
            Check();var role=OriginalRecordRole();ValidateRecordField(field);
            if(!Aura.Core.Adventure.Wallets.WalletNative.Digest(originalAction)||value==null||value.Length>524288||
                (nextStatus==null)!=(fields==CareerStatusFields.None))throw new ArgumentException("The original action or record is invalid.");
            return host.ChangePersonalRecord(role,AdventureIdentity,active.Rule.Spec.Career,active.Rule.Provider,originalAction,field,expected,value,
                fields,()=>nextStatus==null||RestoreStatus(nextStatus,fields,excludedBuffs,replaceBattleCards),
                ()=>RecordHash(CaptureStatus(excludedBuffs)));
        }
        private static Func<string,string,bool> Filters(IReadOnlyCollection<string> excluded)
        {
            if(excluded==null||excluded.Count>256)throw new ArgumentException("Invalid status exclusions.");
            var set=new HashSet<string>(excluded,StringComparer.Ordinal);
            return (id,kind)=>!string.IsNullOrWhiteSpace(id)&&!set.Contains(id)&&(kind=="正面"||kind=="负面");
        }
        public void RestoreDeclaredCardTagsOnce(string migration,IReadOnlyCollection<string> tags)
        {
            CheckRead();
            if(Moment!=CareerMoment.CardPrepared||!active.Rule.Spec.Cards.Contains(Definition)||!ValidId(migration)||
                !migration.StartsWith(source.Provider.Value,StringComparison.Ordinal)||tags==null||tags.Count>64||tags.Any(t=>!ValidId(t))||
                executor.dataConfig is not DataConfig config)throw new InvalidOperationException("Tag migration requires the original provider's card initialization.");
            if(config.Vars.TryGetValue(migration,out var done)&&done=="1")return;
            var separators=new[]{'|',',','，',' ',';','；'};
            var declared=config.data.TryGetValue("Tag",out var original)?original.Split(separators,StringSplitOptions.RemoveEmptyEntries):Array.Empty<string>();
            var held=config.Vars.TryGetValue("Tag",out var before)?before.Split(separators,StringSplitOptions.RemoveEmptyEntries).ToList():new List<string>();
            var missing=tags.Where(t=>declared.Contains(t)&&!held.Contains(t)).Distinct().ToArray();
            if(missing.Length>0)
            {
                config.Vars["Tag"]=string.Join("|",held.Concat(missing));
                if(FightCardManager.Instance?.CardTags?.TryGetValue(config,out var live)==true)foreach(string tag in missing)live.Add(tag);
            }
            config.Vars[migration]="1";
        }
        public CareerStatusImage CaptureStatus(IReadOnlyCollection<string> excludedBuffs)
        {
            CheckRead();var supported=Filters(excludedBuffs);
            if(AdventureCardPreview)
            {
                PreviewRecordIdentity(out var role);
                // Only the adventure's own health is present. No hand, shield, energy or combat buffs exist yet.
                return new CareerStatusImage(health:role?.San);
            }
            OriginalRecordRole();return NativeCareerStatusImage.Capture(executor.Self,supported);
        }
        public bool RestoreStatus(CareerStatusImage image,CareerStatusFields fields,IReadOnlyCollection<string> excludedBuffs,string? replaceCurrentBattleCards=null)
        {
            Check();OriginalRecordRole();
            if(replaceCurrentBattleCards!=null&&!active.Rule.Spec.Cards.Contains(replaceCurrentBattleCards))throw new ArgumentException("The replacement card is undeclared.");
            return NativeCareerStatusImage.TryApply(executor.Self,image,fields,Filters(excludedBuffs),replaceCurrentBattleCards==null?null:
                ()=> {
                    if(host.cards.Source is not NativeCombatCards deck)return false;
                    if(active.RecordDeck==null){active.RecordDeck=new CareerPileReplacement();host.replacementDecks.Add(active.RecordDeck);}
                    return active.RecordDeck.ReplaceBattleCards(deck,Player,executor,replaceCurrentBattleCards);
                });
        }
        public int AvailableHandSlots
        {
            get{OriginalRecordRole();var ui=Witch.UI.UIManager.Instance?.GetUI<FightUI>("FightUI");
                return ui==null?0:Math.Max(0,ui.CardTopCount-(FightUI.cardItemList?.Count??0)-(ui.createCardQueue?.Count??0));}
        }
        public void Strike(int amount){if(amount<0)throw new ArgumentOutOfRangeException(nameof(amount));Act(CareerTargets.Selected,()=>executor.Damage(N(amount)));}
    }
}
