#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Careers;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    internal Func<string,bool>? RequiresCaptureOwner;
    private const string SeatFormKey="Aura.Companion.FormCareer";
    private const string SeatRoleKey="Aura.Companion.ProjectionCareer";

    // Lives only for this action. The caller verifies the declaration again before payment.
    private sealed class SeatCardPlan
    {
        internal CompanionProjectionService Host=null!;
        internal CompanionCardEffect? Effect;
        internal CareerRule? Form;
        internal string? Career;
    }

    private bool SeatCardAllowed(RoleDeckCard card,RoleProgramFrame frame)
    {
        var careers=CareerScriptBridge.Current;
        if(RequiresCaptureOwner?.Invoke(card.Id)==true||careers?.RequiresProgressionOwner(card.Id)==true)return false;
        var effect=cardRules.GetValueOrDefault(card.Id)?.Spec;
        var form=careers?.SeatFormRule(card.Id);
        if(frame.SeatCard is {} previous&&(!ReferenceEquals(previous.Effect,effect)||!ReferenceEquals(previous.Form,form)))return false;
        var deck=frame.Deck;
        if(effect==null&&form==null)return !card.EmptySummon&&!deck.Forms.Managed.Contains(card.VirtualId);
        if(!frame.Live()||!scopes.IsAuthority||card.Held||card.Unavailable||
            LiveControllerSeat(frame.Battle,frame.Actor.InstanceId)?.Data.Token!=deck.Token)return false;
        var config=card.Config??=new DataConfig(card.Id,DataType.Card);
        if(!SupportsSeatDefinition(config.data,effect?.Kind,form!=null))return false;
        if(card.Attachment.Length>0)
        {
            var enchant=GameConfigManager.Instance.GetOne(DataType.EnchTag,card.Attachment);
            if(enchant==null||!ActorRow(enchant))return false;
        }
        var plan=frame.SeatCard??=new SeatCardPlan{Host=this,Effect=effect,Form=form};
        if(effect?.Kind==CompanionCardEffectKind.ControlTarget)
        {
            var targets=SeatCardTargets(card,frame);
            if(targets.Length==0)return false; // The common target check rejects only a lost target, not the whole card.
            config.Vars["BaseScript"]="AttackCardItem";
            config.Vars["CanSelf"]="False";
        }
        if(effect?.Kind==CompanionCardEffectKind.GrantRoleCard&&
            (!cardRules.TryGetValue(effect.RoleCardTemplate!,out var template)||template.Spec.Kind!=CompanionCardEffectKind.ProjectRole))return false;
        if(form!=null)
        {
            if(form.FormTemplate==card.Id)
            {
                if(!config.Vars.TryGetValue(SeatFormKey,out var career)||!deck.Forms.Allowed.Contains(career)||
                    careers?.SeatFormCareer(career)==null||plan.Career!=null&&plan.Career!=career)return false;
                plan.Career=career;
                // The original holder's UseChecker was bound to a different physical card.
                config.Vars["Usable"]="True";
            }
            else if(!FormOptions(deck).Any())return false;
        }
        deck.Forms.Managed.Add(card.VirtualId);
        card.NativeProgram=true;
        card.Passive=false;
        if(form!=null)card.Restored=card.Prepared=true;
        return true;
    }

    internal static bool SupportsSeatDefinition(IDictionary<string,string> row,CompanionCardEffectKind? effect,bool form)
    {
        // A copied instance carries neither a personal deployment nor a recall entitlement.
        if(form)return effect==null&&OwnedActorRow(row);
        return (effect is CompanionCardEffectKind.ControlTarget or CompanionCardEffectKind.GrantRoleCard or
            CompanionCardEffectKind.ProjectRole)&&ActorRow(row);
    }

    private static IStatusManager[] SeatCardTargets(RoleDeckCard card,RoleProgramFrame frame)
    {
        if(frame.SeatCard is not {Effect:{Kind:CompanionCardEffectKind.ControlTarget} spec} plan||
            spec.CardDefinition!=card.Id)return frame.Opponents;
        bool Available(IStatusManager unit)=>unit is StatusManager {fatherObject:Enemy} body&&
            ReferenceEquals(RoleBody(body.InstanceId),body)&&
            (spec.ControlStatus==null||body.GetBuff(spec.ControlStatus)==null)&&
            (!plan.Host.actors.TryGetValue((frame.Battle,body.InstanceId),out var actor)||
                !ReferenceEquals(actor.Model?.Status,body)||actor.Data.ControlSlots==0);
        var targets=frame.Opponents.Where(Available).ToArray();
        return targets.Length>=spec.MinimumUncontrolledEnemies?targets:Array.Empty<IStatusManager>();
    }

    // Called inside the ordinary paid effect loop. Enhancements, extra effects, hand-use
    // responses and the final pile destination still belong to the original card.
    private static bool RunSeatCardEffect(RoleDeckCard card,RoleProgramFrame frame)
    {
        if(frame.SeatCard is not {} plan)return false;
        if(!frame.Live())return true;
        bool applied=plan.Effect?.Kind switch
        {
            CompanionCardEffectKind.ControlTarget=>plan.Host.ApplySeatControl(frame,plan.Effect),
            CompanionCardEffectKind.GrantRoleCard=>GiveSeatTemplate(frame,plan.Effect.RoleCardTemplate!,frame.Deck.Career,plan.Effect),
            CompanionCardEffectKind.ProjectRole=>false,
            _ when plan.Form!=null&&card.Id==plan.Form.FormSource=>ChooseSeatForm(frame,plan.Form),
            _ when plan.Form!=null&&card.Id==plan.Form.FormTemplate&&plan.Career!=null=>
                plan.Host.EnterSeatForm(frame,plan.Form,plan.Career),
            _=>false
        };
        if(!applied)frame.SkippedStep=plan.Effect?.Kind==CompanionCardEffectKind.ProjectRole?
            "NestedSummon":"EffectUnavailable";
        return true;
    }

    private static IEnumerable<string> FormOptions(RoleDeck deck)=>deck.Forms.Allowed
        .Where(id=>CareerScriptBridge.Current?.SeatFormCareer(id)!=null)
        .OrderBy(id=>id,StringComparer.Ordinal);

    private static bool ChooseSeatForm(RoleProgramFrame frame,CareerRule rule)
    {
        var choice=frame.Decide(FormOptions(frame.Deck).Select(id=>new AutoCandidate(id,AutoActionKind.FormChoice,id)));
        return choice!=null&&frame.Live()&&FormOptions(frame.Deck).Contains(choice.Id)&&
            GiveSeatTemplate(frame,rule.FormTemplate!,choice.Id,null);
    }

    private static bool GiveSeatTemplate(RoleProgramFrame frame,string template,string career,CompanionCardEffect? summon)
    {
        var deck=frame.Deck;
        var row=GameConfigManager.Instance.GetOne(DataType.Card,template);
        if(row==null||GameConfigManager.Instance.GetOne(DataType.Career,career)==null)return false;
        var item=new RolePhysical{Definition=template,Id=Hash(deck.Token,frame.Action,Invariant(frame.EffectStep),template),
            BaseCost=RoleInteger(row,"Expend")};
        item.Values[summon==null?SeatFormKey:SeatRoleKey]=career;
        var generated=MaterializeSeatCard(deck,item,null);
        PrepareSeatTitle(generated,career,summon);
        bool hand=deck.Hand.Count<deck.State.HandLimit;
        (hand?deck.Hand:summon==null?deck.Discard:deck.Draw).Add(generated);
        deck.Revision++;
        if(hand)frame.Entered(generated);else frame.Obtained(generated);
        return true;
    }

    private static readonly string[] SeatLabels={"Name","Name_zh-Hant","Name_en","Name_ja","Icon"};
    private const string SeatLabelPrefix="Aura.Companion.TemplateLabel.";
    private static void RestoreSeatTitle(RoleDeckCard card)
    {
        if(card.Config is not {} config||!config.Vars.ContainsKey(SeatFormKey)&&!config.Vars.ContainsKey(SeatRoleKey))return;
        var fields=new Dictionary<string,string>(config.data,StringComparer.Ordinal);
        foreach(string label in SeatLabels)
            if(config.Vars.TryGetValue(SeatLabelPrefix+label,out var text))fields[label]=text;
        config.data=fields;
    }
    private static bool SeatRowMatches(DataConfig card,IDictionary<string,string> raw,string digest)
    {
        if(RowHash(card.data)==digest)return true;
        if(!card.Vars.ContainsKey(SeatFormKey)&&!card.Vars.ContainsKey(SeatRoleKey))return false;
        var copy=new Dictionary<string,string>(card.data,StringComparer.Ordinal);
        foreach(string key in SeatLabels)
        {
            if(raw.TryGetValue(key,out var original))copy[key]=original;
            else copy.Remove(key);
        }
        return RowHash(copy)==digest;
    }

    private static void PrepareSeatTitle(RoleDeckCard card,string career,CompanionCardEffect? summon)
    {
        var role=GameConfigManager.Instance.GetOne(DataType.Career,career);
        if(role==null||card.Config is not {} config)return;
        var fields=new Dictionary<string,string>(config.data,StringComparer.Ordinal);
        foreach(string suffix in new[]{"","_zh-Hant","_en","_ja"})
        {
            var name=role.GetValueOrDefault("Name"+suffix)??role.GetValueOrDefault("Name")??career;
            fields["Name"+suffix]=summon?.RoleTitles?.TryGetValue(suffix,out var pattern)==true
                ?pattern.Replace("{role}",name):name;
        }
        var image=new[]{"CareerImage","Character","Avatar","ChoiceIcon"}.Select(key=>role.GetValueOrDefault(key))
            .FirstOrDefault(v=>!string.IsNullOrEmpty(v));
        if(image!=null)fields["Icon"]=image;
        config.data=fields;
        foreach(string label in SeatLabels)
            if(fields.TryGetValue(label,out var text))config.Vars[SeatLabelPrefix+label]=text;
    }
}
