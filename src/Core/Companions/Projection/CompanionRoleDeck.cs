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
            internal bool Held;
            internal int ReconsiderAfter;
            internal string HeldPhase="",VirtualId="";
            internal int OwnerWaits;
            internal readonly HashSet<string> Tags=new(StringComparer.Ordinal);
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
            internal Partner? Body;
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
            var gm=GameConfigManager.Instance;var row=gm.GetOne(DataType.Card,id);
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
                var ench=gm.GetOne(DataType.EnchTag,attach);
                if(ench==null||!gm.DataConfigCache.TryGetValue(attach,out var proto)||proto.isCompiling||
                    RowHash(ench)!=RowHash(proto.data))return null;
                simple=Read(ench)&&simple;safe=ActorRow(ench)&&safe;
                if(!simple&&!safe)return null;
                card.AttachmentSource=RowHash(ench);
                foreach(var s in (ench.GetValueOrDefault("Tag")??"").Split(','))tags.Add(s.Trim());
            }
            card.Retain=tags.Contains("Retain")||tags.Contains("Retained")||tags.Contains("Froze");card.Burn=tags.Contains("Burnout");
            card.Ouroboros=tags.Contains("Ouroboros");card.Recycle=tags.Contains("Recycle");
            card.NativeProgram=safe;
            card.Passive=!safe&&card.Use.Count==0||string.IsNullOrWhiteSpace(row.GetValueOrDefault("UseScript"))&&
                (attach.Length==0||string.IsNullOrWhiteSpace(gm.GetOne(DataType.EnchTag,attach)?.GetValueOrDefault("UseScript")));
            return card;
        }
        private RoleDeck FreezeRoleDeck(RoleTable role,RoleInput original,string fallback,string token)
        {
            if(role.cardList==null||role.cardList.Count>512)throw new InvalidOperationException("原玩家的冒险牌组为空引用或超出宿主支持的 512 个实体。");
            var deck=new RoleDeck{Owner=role.Id,Token=token};
            foreach(var item in role.cardList)
            {
                if(item?.data==null||!item.data.TryGetValue("Id",out var id))continue;
                string attachment="";
                if(!string.IsNullOrEmpty(item.InstanceID)&&role.enchasedDict?.TryGetValue(item.InstanceID,out var ench)==true&&
                    ench?.data.TryGetValue("Id",out attachment)!=true)continue;
                RoleDeckCard? card;try{card=ReadDeckCard(id,attachment??"",original.ClockCard);}catch{card=null;}
                if(card?.UsesClock==true && original.Remaining.HasValue)deck.SkillTime[id]=original.Remaining.Value;
                if(card!=null){card.VirtualId=Hash(token,item.InstanceID??"",Invariant(deck.Draw.Count));deck.Draw.Add(card);}
                else Diag.For(log, "companion.role-deck-excluded")?.Write(("card", id), ("original", item.InstanceID), ("attachment", attachment));
            }
            if(deck.Draw.All(c=>c.Passive))deck.Draw.Add(ReadDeckCard(fallback,"")??throw new InvalidOperationException("没有可独立执行的原牌，基础行动原件也不可用。"));
            foreach(var card in deck.Draw.Where(c=>c.VirtualId.Length==0))card.VirtualId=Hash(token,"fallback",card.Id);
            deck.Members.UnionWith(deck.Draw.Select(c=>c.VirtualId));
            deck.Fingerprint=Hash(deck.Draw.Select(c=>Hash(c.Id,c.Source,c.Attachment,c.AttachmentSource,c.CareerProgramVersion??"")).ToArray());
            ShuffleRole(deck);return deck;
        }
        private static void ShuffleRole(RoleDeck deck)
        {
            string seed=Hash(deck.Token,deck.Fingerprint,Invariant(++deck.Shuffle));
            var ordered=deck.Draw.Select((card,i)=>(card,key:Hash(seed,Invariant(i)))).OrderBy(x=>x.key,StringComparer.Ordinal).Select(x=>x.card).ToArray();
            deck.Draw.Clear();deck.Draw.AddRange(ordered);
        }
        private void SpawnRoleBody(ScopeRef scope,OperationId op,OwnerRef member,RoleTable role,RoleFace face,RoleInput original,CompanionCardEffect spec,string play,string step)
        {
            var deck=FreezeRoleDeck(role,original,spec.BasicRoleAction!,op.Value);
            int Stat(string field)=>role.VarsMap?.TryGetValue(field,out var n)==true?Math.Max(0,n):0;
            int magic=Stat("Strength"),spirit=Stat("Lucky"),luck=Stat("Wisdom"),perception=Stat("Perceive");
            double mult=1+Math.Min(1.2,Math.Max(0,GameSaveManager.GetEXHard())*.04+(GameSaveManager.GetHardTags()?.Count??0)*.02);
            int Scale(double v)=>(int)Math.Clamp(Math.Round(v*mult,MidpointRounding.AwayFromZero),1,int.MaxValue);
            deck.MaxEnergy=Scale(3+magic*.2+perception*.16);
            var membership=network!.CurrentMembership;
            if(!membership.Connected||!membership.IsHost||membership.HostMember!=authority!.LocalPlayer.Id||FightManager.Instance?.isServer!=true)
                throw new InvalidOperationException("原房主的投影执行席已经离场。");
            var row=new WireUnit{Owner=member.Id,Controller=member.Id,RoleWriter=membership.HostMember,Team=CombatTeam.Players,Side=CombatTeam.Players,
                Definition=spec.PartnerDefinition!,RoleCareer=face.Career,RoleSource=face.Source,RoleModel=face.Model,RoleName=face.Name,RoleDeck=deck.Fingerprint,RoleSkillClock=new SortedDictionary<string,int>(deck.SkillTime,StringComparer.Ordinal),
                SourceCard=spec.CardDefinition,Play=play,Step=step,Health=Scale(28+spirit*3d+luck*2d),Attack=Scale(5+magic*1.2),Defense=Scale(4+spirit*.7+perception*.8)};
            roleDecks[(scope,op.Value)]=deck;
            try
            {
                Spawn(scope,op,member,row);
                if(!actors.TryGetValue((scope,row.Native),out var a)||a.Model is not Partner p)throw new InvalidOperationException("原伙伴席上没有已核准的职业投影。");
                deck.Body=p;
            }
            catch{roleDecks.Remove((scope,op.Value));throw;}
        }
    }
}
