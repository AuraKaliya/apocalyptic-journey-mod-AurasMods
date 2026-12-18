#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat.Careers;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    // Only the active face owns the running cooldowns and receives career events.
    private sealed class SeatFace
    {
        public bool Initialized;
        public Dictionary<string,int> Values=new(StringComparer.Ordinal);
        public Dictionary<string,string> Text=new(StringComparer.Ordinal);
        public Dictionary<string,int> Clock=new(StringComparer.Ordinal);
        public RolePhysical? Guide;
    }
    private sealed class SeatForms
    {
        internal readonly HashSet<string> Allowed=new(StringComparer.Ordinal);
        internal readonly HashSet<string> Managed=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,SeatFace> Faces=new(StringComparer.Ordinal);
        internal readonly HashSet<string> Linked=new(StringComparer.Ordinal);
        internal string Original="",Carrier="",SkillCareer="";
        internal int SkillRound=-1;
        internal IBuffItem? Marker;
    }

    private bool EnterSeatForm(RoleProgramFrame frame,CareerRule form,string career)
    {
        var deck=frame.Deck;
        var forms=deck.Forms;
        var actor=LiveControllerSeat(frame.Battle,frame.Actor.InstanceId);
        if(actor==null||actor.Data.Token!=deck.Token||!forms.Allowed.Contains(career)||
            CareerScriptBridge.Current?.SeatFormCareer(career) is not {} rule||
            frame.Actor is not StatusManager body||form.FormCarrier is not {} carrier||
            forms.Carrier.Length!=0&&forms.Carrier!=carrier)return false;
        var face=ReadRoleFace(new DataConfig(career,DataType.Career));
        if(body.GetBuff(carrier)==null)body.AddBuff(carrier,1);
        var marker=body.GetBuff(carrier);
        if(marker==null||!frame.Live())return false;
        if(forms.Original.Length==0)forms.Original=deck.Career;
        forms.Carrier=carrier;
        forms.Marker=marker;
        if(deck.Career!=career)SwitchSeatFace(actor,frame,face,rule);
        return true;
    }

    private void RefreshSeatForm(Actor actor,RoleDeck deck,Func<RoleProgramFrame> create)
    {
        var forms=deck.Forms;
        if(forms.Marker==null||actor.Seat?.Status is not {} body||
            ReferenceEquals(body.GetBuff(forms.Carrier),forms.Marker))return;
        string original=forms.Original;
        forms.Marker=null;
        forms.Carrier=forms.Original="";
        if(original.Length==0||deck.Career==original)return;
        var frame=create();
        if(frame.Live())SwitchSeatFace(actor,frame,ReadRoleFace(new DataConfig(original,DataType.Career)),null);
    }

    private void SwitchSeatFace(Actor actor,RoleProgramFrame frame,RoleFace face,CareerRule? rule)
    {
        var deck=frame.Deck;
        var forms=deck.Forms;
        string id=face.Career;
        bool first=!forms.Faces.TryGetValue(id,out var next)||!next.Initialized;
        if(first&&rule==null)throw new InvalidOperationException("无法恢复该队友的原职业记录。");
        SeatMoment(frame,CareerMoment.FormSuspended,deck.Career);
        if(!frame.Live())return;
        foreach(var key in forms.Linked)
            if(deck.SkillTime.GetValueOrDefault(key)==1)deck.SkillTime[key]=0;
        forms.Linked.Clear();
        forms.Faces[deck.Career]=new SeatFace{Initialized=true,Values=deck.State.Values,Text=deck.State.Text,Guide=deck.State.Guide,
            Clock=new Dictionary<string,int>(deck.SkillTime,StringComparer.Ordinal)};
        next??=new SeatFace();
        forms.Faces.Remove(id);
        deck.Career=id;
        deck.State.Values=next.Values;
        deck.State.Text=next.Text;
        deck.State.Guide=next.Guide;
        deck.SkillTime.Clear();
        foreach(var pair in next.Clock)deck.SkillTime[pair.Key]=pair.Value;
        if(rule!=null)
            foreach(var skill in rule.Skills)deck.SkillTime.TryAdd(skill,0);
        actor.Data.RoleCareer=id;
        actor.Data.RoleSource=face.Source;
        actor.Data.RoleName=face.Name;
        actor.Data.RoleModel=face.Model;
        deck.Revision++;
        try
        {
            if(first)SeatMoment(frame,CareerMoment.Initialized,id);
            if(rule!=null&&forms.SkillRound==deck.Round&&forms.SkillCareer!=id)
                foreach(var skill in rule.Skills)
                    if(deck.SkillTime.TryGetValue(skill,out int remaining)&&remaining==0)
                    {
                        deck.SkillTime[skill]=1;
                        forms.Linked.Add(skill);
                    }
            SeatMoment(frame,first?CareerMoment.FormFirstEntered:CareerMoment.FormResumed,id);
        }
        finally
        {
            if(!actor.Data.Retired)
            {
                actor.Data.RoleSkillClock=new SortedDictionary<string,int>(deck.SkillTime,StringComparer.Ordinal);
                actor.Data.Sequence++;
                dirty=true;
                network?.ProjectionsChanged();
                RefreshSeatAppearance(actor);
            }
        }
    }

    private void RefreshSeatAppearance(Actor actor)
    {
        if(actor.Data.Retired||actor.Seat?.Status is not StatusManager body||
            !ReferenceEquals(body,RoleBody(actor.Data.Native)))return;
        var row=FightManager.Instance.roleQueue.FirstOrDefault(r=>r.InstanceId==actor.Data.Native);
        if(row==null||row.career?.data.GetValueOrDefault("Id","")==actor.Data.RoleCareer||
            GameConfigManager.Instance.AllowedRow(DataType.Career,actor.Data.RoleCareer)==null)return;
        try
        {
            row.career=new DataConfig(actor.Data.RoleCareer,DataType.Career);
            body.ResetAnimator(false);
        }
        catch(Exception error)
        {
            Diag.For(log,"companion.seat-form-display")?.Write(("actor",actor.Data.Native),
                ("career",actor.Data.RoleCareer),("reason",error.GetBaseException()));
        }
    }
}
