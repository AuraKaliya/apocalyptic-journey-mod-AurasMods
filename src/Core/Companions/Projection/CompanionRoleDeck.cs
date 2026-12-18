using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Data.Save;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        private enum RoleTarget { Self, Enemy, Enemies }
        private sealed class RoleEffect
        {
            internal RoleTarget Target;
            internal string Method="",Argument="",Extra="";
        }
        private sealed class RoleDeckCard
        {
            internal string Id="",Source="",Attachment="",AttachmentSource="";
            internal int Price;
            internal bool Retain,Burn,Ouroboros,Recycle,Passive;
            internal bool NativeProgram,Prepared,Unavailable,Combo,UsesClock;
            internal string? CareerProgramVersion;
            internal long InitializedAt=-1;
            internal bool Held,EmptySummon,Restored,FrozenTags;
            internal int? FixedCost;
            internal string[] InstanceTags=Array.Empty<string>();
            internal int ReconsiderAfter;
            internal string HeldPhase="",VirtualId="";
            internal int OwnerWaits;
            internal readonly HashSet<string> Tags=new(StringComparer.Ordinal);
            internal readonly HashSet<string> OnceTags=new(StringComparer.Ordinal);
            internal DataConfig? Config,Enchantment;
            internal List<RoleEffect> Use=new(),Draw=new(),Drop=new();
        }
        private sealed class RoleDeck
        {
            internal string Owner="",Fingerprint="",Token="";
            internal readonly HashSet<string> Members=new(StringComparer.Ordinal);
            internal readonly List<RoleDeckCard> Draw=new(),Hand=new(),Discard=new();
            internal readonly List<RoleDeckCard> Unresolved=new();
            internal int MaxEnergy,Energy,Shuffle,Round;
            internal readonly Dictionary<string,int> SkillTime=new(StringComparer.Ordinal);
            internal object? LastClockBatch;
            internal bool Playing;
            internal long Revision;
            internal RoleDeckCard? LastPlayed;
            internal FightObject? Body;
            internal RoleBattleSnapshot State=null!;
            internal string Career="";
            internal readonly HashSet<string> SummonCards=new(StringComparer.Ordinal);
            internal long Attempts;
            internal int Batch=int.MinValue,StopBatch=int.MinValue,CompletedBatch=int.MinValue;
            internal int Budget;
            internal readonly SeatForms Forms=new();
            internal readonly Aura.Core.Combat.Cards.CostLedger Prices=new("","");
            internal int EarnedTruth;
            internal readonly Aura.Core.Combat.AutoTurnMemory Decisions=new();
        }
        private readonly Dictionary<(ScopeRef Scope,string Token),RoleDeck> roleDecks=new();
        private static IStatusManager? RoleBody(string player)=>FightManager.Instance?.statuses.TryGetValue(player,out var s)==true&&s!=null&&s.CurHp>0&&s.state!=IStatusManager.State.Dead?s:null;
        private static readonly Regex RoleCall=new(@"^(?:self(?:\.|:))?(?<name>[A-Za-z]+)\s*\(\s*[""'](?<a>[^'""\r\n]+)[""'](?:\s*,\s*[""'](?<b>[^'""\r\n]+)[""'])?\s*\)$",RegexOptions.CultureInvariant);
        private static readonly Regex RolePresentation=new(@"^(?:(?:self[:.])?(?:AddDescription|SetStatus)\s*\(\s*[""'][\w ,+%/.-]+[""'](?:\s*,\s*[""'][\w ,+%/.-]+[""'])*\s*\)|Vars\[\s*[""'](?:BaseScript|CanSelf|CanEnemy|Usable|DesVal[0-9]+)[""']\s*\]\s*=\s*[""'][\w.-]+[""']|self\.Vars:set_Item\(\s*[""'](?:BaseScript|CanSelf|CanEnemy|Usable|DesVal[0-9]+)[""']\s*,\s*[""'][\w.-]+[""']\s*\))$",RegexOptions.CultureInvariant);
        private static bool ParseRoleProgram(string? script,List<RoleEffect> effects)
        {
            var target=RoleTarget.Self;
            foreach(var part in (script??"").Split(';').Select(x=>x.Trim()).Where(x=>x.Length!=0))
            {
                var m=RoleCall.Match(part);if(!m.Success)return false;
                string method=m.Groups["name"].Value,a=m.Groups["a"].Value,b=m.Groups["b"].Value;
                if(method=="SetStatus")
                {
                    if(b!="")return false;
                    switch(a){case "Self":target=RoleTarget.Self;break;case "Target":target=RoleTarget.Enemy;break;case "AllTarget":target=RoleTarget.Enemies;break;default:return false;}
                    continue;
                }
                if(method=="AddBuff")
                {
                    if(!Named(a)||!int.TryParse(b,NumberStyles.Integer,CultureInfo.InvariantCulture,out int amount)||Math.Abs((long)amount)>100000||
                        GameConfigManager.Instance.GetOne(DataType.Buff,a)==null)return false;
                }
                else if(method=="RemoveBuff"){if(b.Length!=0||!Named(a)||GameConfigManager.Instance.GetOne(DataType.Buff,a)==null)return false;}
                else if(method=="Damage"||method=="ChangeDefence"||method=="Heal"||method=="ChangeHp"||method=="DrawCount"||method=="ChangePower")
                {
                    if(!int.TryParse(a,NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)||Math.Abs((long)n)>100000)return false;
                    if(method=="Damage"?b!=""&&b!="Normal"&&b!="True"&&b!="Dot":b!="")return false;
                    if((method=="DrawCount"||method=="ChangePower")&&(target!=RoleTarget.Self||n<0||n>64))return false;
                }
                else return false;
                effects.Add(new RoleEffect{Method=method,Target=target,Argument=a,Extra=b});
                if(effects.Count>64)return false;
            }
            return true;
        }
        private static RoleDeckCard? ReadDeckCard(string id,string attach,string? clockCard=null)
        {
            var gm=GameConfigManager.Instance;var row=gm.AllowedRow(DataType.Card,id);
            if(row==null)return null;
            bool verifiedClock=id==clockCard && UsesOriginalRoundClock(id,row);
            string? originalCost=row.GetValueOrDefault("Expend");
            if(!int.TryParse(originalCost,NumberStyles.Integer,CultureInfo.InvariantCulture,out int fee))
            {
                if(!verifiedClock||!string.IsNullOrEmpty(originalCost))return null;
                fee=0;
            }
            if(fee<0)return null;
            var card=new RoleDeckCard{Id=id,Source=InstalledCard(id),Attachment=attach,Price=fee};
            var tags=(row.GetValueOrDefault("Tag")??"").Split(',','|','，','；',';').Select(s=>s.Trim()).ToHashSet(StringComparer.Ordinal);
            bool Read(IDictionary<string,string> fields)
            {
                foreach(var field in fields)
                {
                    if(!field.Key.EndsWith("Script",StringComparison.Ordinal)||string.IsNullOrWhiteSpace(field.Value))continue;
                    if(field.Key=="InitScript")
                    {if(field.Value.Split(';').Select(x=>x.Trim()).Any(x=>x!=""&&!RolePresentation.IsMatch(x)))return false;continue;}
                    var dst=field.Key switch{"UseScript"=>card.Use,"DrawScript"=>card.Draw,"DropScript"=>card.Drop,_=>null};
                    if(dst==null||!ParseRoleProgram(field.Value,dst))return false;
                }
                return true;
            }
            bool simple=Read(row),safe=ActorRow(row);
            if(verifiedClock)safe=card.UsesClock=true;
            if(!safe&&OwnedActorRow(row))
            {
                card.CareerProgramVersion=Aura.Core.Combat.Careers.CareerScriptBridge.Current?.CaptureActorCard(id)?.Signature;
                safe=card.CareerProgramVersion!=null;
            }
            if(!simple&&!safe)return null;
            if(attach.Length!=0)
            {
                var ench=gm.AllowedRow(DataType.EnchTag,attach);
                if(ench==null||!gm.DataConfigCache.TryGetValue(attach,out var proto)||proto.isCompiling||
                    RowHash(ench)!=RowHash(proto.data))return null;
                simple=Read(ench)&&simple;safe=ActorRow(ench)&&safe;
                if(!simple&&!safe)return null;
                card.AttachmentSource=RowHash(ench);
                foreach(var s in (ench.GetValueOrDefault("Tag")??"").Split(','))tags.Add(s.Trim());
            }
            card.Retain=tags.Contains("Retain")||tags.Contains("Retained")||tags.Contains("Froze");card.Burn=tags.Contains("Burnout")||tags.Contains("Fragmented")||tags.Contains("Annihilation");
            card.Ouroboros=tags.Contains("Ouroboros");card.Recycle=tags.Contains("Recycle");
            card.NativeProgram=safe;
            card.Passive=!safe&&card.Use.Count==0||string.IsNullOrWhiteSpace(row.GetValueOrDefault("UseScript"))&&
                (attach.Length==0||string.IsNullOrWhiteSpace(gm.AllowedRow(DataType.EnchTag,attach)?.GetValueOrDefault("UseScript")));
            return card;
        }
        private static RoleDeckCard MaterializeSeatCard(RoleDeck deck,RolePhysical item,string? clockCard,bool snapshot=false)
        {
            var card=ReadDeckCard(item.Definition,item.Attachment,clockCard);
            bool empty=deck.SummonCards.Contains(item.Definition);
            // Unsupported scripts stay attached to their own independent physical card.
            card??=new RoleDeckCard{Id=item.Definition,Source=InstalledCard(item.Definition),Passive=true,
                Attachment=item.Attachment,AttachmentSource=item.Attachment==""?"":RowHash(GameConfigManager.Instance.AllowedRow(DataType.EnchTag,item.Attachment)??throw new InvalidOperationException("原附魔不可用。"))};
            card.VirtualId=Hash(deck.Token,item.Id);
            card.Price=item.BaseCost;card.FixedCost=item.FixedCost;card.Config=new DataConfig(item.Definition,DataType.Card);
            foreach(var v in item.Values)card.Config.Vars[v.Key]=v.Value;
            RestoreSeatTitle(card);
            if(empty){card.EmptySummon=true;card.Passive=false;card.NativeProgram=false;card.Use.Clear();}
            card.Restored=card.Prepared=true;card.OnceTags.UnionWith(item.Once);
            card.InstanceTags=item.Tags.Except(item.Once).ToArray();
            card.FrozenTags=snapshot;
            if(snapshot)card.Config.Vars=Combat.Cards.PhysicalTagView.ForDisplay(card.Config.Vars,card.InstanceTags);
            RoleTags(card);
            return card;
        }
        private RoleDeck FreezeRoleDeck(RoleTable role,RoleInput original,string token)
        {
            var state=original.State??throw new InvalidOperationException("缺少本次战斗的快照。");
            var deck=new RoleDeck{Owner=role.Id,Career=original.Career,Token=token,Energy=state.Energy,MaxEnergy=state.Maximum,State=state};
            deck.SummonCards.UnionWith(cardRules.Where(p=>p.Value.Spec.Kind==CompanionCardEffectKind.ProjectRole).Select(p=>p.Key));
            deck.Forms.Allowed.UnionWith(original.UnlockedForms);
            foreach(var pair in state.OtherCareers)
                if(pair.Key!=deck.Career)deck.Forms.Faces.Add(pair.Key,pair.Value);
            foreach(var rule in state.Prices)
                deck.Prices.Change(rule.Provider,rule.LocalId,new CostModifierSpec(rule.LocalId,CostLifetime.Battle,
                    CostTarget.Both,CostSelector.Definition,rule.Definition,add:rule.Add),null,new Aura.Core.Combat.Cards.CardBoard());
            foreach(var time in state.Cooldowns)deck.SkillTime[time.Key]=time.Value;
            foreach(var item in state.Cards.OrderBy(x=>x.Zone).ThenBy(x=>x.Position))
            {
                var card=MaterializeSeatCard(deck,item,original.ClockCard,snapshot:true);
                deck.Members.Add(card.VirtualId);
                (item.Zone==CardZone.Hand?deck.Hand:item.Zone==CardZone.DrawPile?deck.Draw:deck.Discard).Add(card);
            }
            deck.Fingerprint=Hash(deck.Hand.Concat(deck.Draw).Concat(deck.Discard).Select(c=>Hash(c.VirtualId,c.Id,c.Source,c.Attachment,c.AttachmentSource,c.CareerProgramVersion??"")).ToArray());
            return deck;
        }
        private static void ShuffleRole(RoleDeck deck)
        {
            string seed=Hash(deck.Token,deck.Fingerprint,Invariant(++deck.Shuffle));
            var ordered=deck.Draw.Select((card,i)=>(card,key:Hash(seed,Invariant(i)))).OrderBy(x=>x.key,StringComparer.Ordinal).Select(x=>x.card).ToArray();
            deck.Draw.Clear();deck.Draw.AddRange(ordered);
        }
        private void SpawnRoleBody(ScopeRef scope,OperationId op,OwnerRef member,RoleTable role,RoleFace face,RoleInput original,CompanionCardEffect spec,string play,string step)
        {
            var deck=FreezeRoleDeck(role,original,op.Value);
            var body=RoleBody(member.Id)??throw new InvalidOperationException("召唤者已离场。");
            var membership=network!.CurrentMembership;
            if(!membership.Connected||!membership.IsHost||membership.HostMember!=authority!.LocalPlayer.Id||FightManager.Instance?.isServer!=true)
                throw new InvalidOperationException("原房主的投影执行席已经离场。");
            var row=new WireUnit{Owner=member.Id,Controller=member.Id,RoleWriter=membership.HostMember,Team=CombatTeam.Players,Side=CombatTeam.Players,
                Definition=spec.PartnerDefinition!,RoleCareer=face.Career,RoleSource=face.Source,RoleModel=face.Model,RoleName=face.Name,RoleDeck=deck.Fingerprint,RoleSkillClock=new SortedDictionary<string,int>(deck.SkillTime,StringComparer.Ordinal),
                SourceCard=spec.CardDefinition,Play=play,Step=step,Health=member.Id==membership.HostMember?deck.State.Health:body.CurHp,
                RoleMaximum=member.Id==membership.HostMember?deck.State.MaxHealth:body.MaxHp,
                Defense=member.Id==membership.HostMember?deck.State.Defense:body.Defend,RoleState=body.state};
            roleDecks[(scope,op.Value)]=deck;
            try
            {
                row.Token=op.Value;row.Native="projection-"+Hash(op.Value,member.Id).Substring(0,24);row.Sequence=1;
                deck.Body=InstallSeat(scope,row,deck.State);
                var unit=actors[(scope,row.Native)];
                if(unit.Seat?.Status is StatusManager status)
                {
                    Aura.Core.Combat.Careers.CareerScriptBridge.Current?.CaptureSeatRanks(scope,member.Id,status);
                    SeatStatus(status,Aura.Core.Api.Combat.Careers.CareerMoment.SeatRestored,deck.Career);
                }
                created[(scope,op)]=known[(scope,row.Native,unit.Unit.Generation)]=Projection(unit);
                dirty=true;network?.ProjectionsChanged();
            }
            catch{roleDecks.Remove((scope,op.Value));throw;}
        }
    }
}
