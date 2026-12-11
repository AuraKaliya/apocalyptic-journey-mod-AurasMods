using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Roles;

internal sealed partial class LoneerMorning
{
    private const string Notes="SUTC";
    private static string NoteCard(char note)=>Row+Overtures[Notes.IndexOf(note)];
    private static CareerPartyResult PartyScore(CareerPartyCard action)
    {
        var old=action.Previous.Split('|');string notes=old[0];int last=-1,total=0,draw=0;
        if(old.Length==3){int.TryParse(old[1],out last);int.TryParse(old[2],out total);}
        string id=Short(action.Definition);int ix=Array.IndexOf(Overtures,id);
        if(ix>=0)
        {
            notes+=Notes[ix];if(notes.Length==3){last=draw=PartyDrawCount(notes);total=checked(total+draw);notes=Notes[ix].ToString();}
        }
        else switch(id)
        {
            case "blank_star_score":case "star_orbit_transpose":case "rest_mark":notes="";break;
            case "meter_rewrite":if(notes.Length>0)notes=notes.Substring(0,notes.Length-1)+Notes[(Notes.IndexOf(notes[notes.Length-1])+1)%4];break;
            case "witch_star_score":draw=total;break;
            case "star_score_echo":draw=Math.Max(0,last);break;
        }
        return new CareerPartyResult(notes+"|"+last+"|"+total,draw);
    }
    private static string ClearNotes(ICareerBoardTurn t)
    {
        string notes=t.ReadText("星谱");t.WriteText("星谱","");t.SetBuffLevel(Score,0,true);return notes;
    }
    private void Play(ICareerBoardTurn t)
    {
        string id=Short(t.Definition);int note=Array.IndexOf(Overtures,id);
        if(note>=0)
        {
            switch(note)
            {
                case 0:t.Draw(2);break;
                case 1:t.GainShield(10);t.AdjustBuffs(CareerTargets.Self,CareerBuffPolarity.Positive,1);break;
                case 2:t.AddBuff("buff_vulnerability",2,CareerTargets.Selected);break;
                case 3:t.Damage(10+t.BuffKinds(CareerTargets.Self)+t.BuffKinds(CareerTargets.Selected));break;
            }
            Record(t,Notes[note]);return;
        }
        switch(id)
        {
            case "witch_star_score":
                var history=History(t);if(history.Length==0)t.Notice("尚未完成星谱。");
                foreach(var pattern in history)Cadence(t,pattern);
                break;
            case "star_map":
                t.DrawMarked(3,Seal,next=>SelectCards(next,"星图 · 选择焚毁的手牌",c=>c.Zone==CardZone.Hand,3,false,
                    (turn,chosen)=>{foreach(var c in chosen)turn.Burn(c.InstanceId);}));
                break;
            case "blank_star_score":ClearNotes(t);t.AddBuff(Bless,1);t.Draw(1);break;
            case "meter_rewrite":
                string current=t.ReadText("星谱");
                if(current.Length>0)t.WriteText("星谱",current.Substring(0,current.Length-1)+Notes[(Notes.IndexOf(current[current.Length-1])+1)%Notes.Length]);
                break;
            case "prewritten_measure":
                var pending=new HashSet<char>(t.ReadText("伏谱")){'U'};
                if(t.ReadBattleValue("OneCost")>=2)pending.Add('T');
                t.WriteText("伏谱",new string(Notes.Where(pending.Contains).ToArray()));break;
            case "star_orbit_transpose":foreach(char c in ClearNotes(t))t.Give(NoteCard(c));break;
            case "rest_mark":
                int count=ClearNotes(t).Length;if(count>0){t.AddBuff(Resonance,count);t.Draw(count);}break;
            case "morning_star_stage":t.AddBuff(Stage,1);break;
            case "star_score_echo":
                var completed=History(t);
                if(completed.Length==0){foreach(char c in "SUT")t.Give(NoteCard(c));break;}
                Cadence(t,completed[completed.Length-1]);Compose(t);break;
            default:CurseCard(t,id);break;
        }
    }
    private static string[] History(ICareerBoardTurn t)=>t.ReadText("谱句").Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);
    private void Record(ICareerBoardTurn t,char note)
    {
        string pattern=t.ReadText("星谱")+note;
        int position=pattern.Length-1;
        string completed=pattern.Length==3?pattern:"";
        if(pattern.Length==3)
        {
            var history=t.ReadText("谱句");t.WriteText("谱句",history.Length==0?pattern:history+","+pattern);
            Cadence(t,pattern);CompleteFamiliarCadence(t);pattern=note.ToString();
        }
        t.WriteText("星谱",pattern);Exact(t,Score,pattern.Length);
        if(diagnostics?.IsEnabled("score.progress")==true)
            diagnostics.Emit("score.progress",new Aura.Core.Api.Diagnostics.LogContext(t.Battle),
                ("position",position),("progress",pattern.Length),("completed",completed.Length!=0),("play",t.PlayId??""));
        if(t.PlayId is string play)notation?.ReportNotation(t.Battle,Terrias.Presentation.MorningNotation.Track,play,note.ToString(),position,completed);
    }
    private static void Compose(ICareerBoardTurn t)
    {
        var candidates=t.Definitions().Where(c=>c.EnabledPack&&!c.Id.StartsWith("*",StringComparison.Ordinal)&&!IsOverture(c.Id)&&c.Id!=WitchScore&&
            c.Id!="Terrias_wuna_wuna_grave_song"&&c.Names.Concat(new[]{c.Name}).Any(n=>n.Contains("曲")&&!n.Contains("圣庭墓曲")&&!n.Contains("聖庭墓曲"))).ToArray();
        if(candidates.Length==0){t.AddBuff(Bless,1);return;}
        t.Give(Pick(t,"Composition",candidates.Select(c=>c.Id)),CardZone.Hand,Seal);
    }
    // Projection cards run inside the original autonomous action and can only see this actor's private deck.
    private static void ProjectedMorning(CareerActorCard actor)
    {
        bool Hand(CombatCardView c)=>c.Zone==CardZone.Hand&&!c.Tags.Contains("Froze");
        bool Curse(CombatCardView c)=>Hand(c)&&c.Tags.Contains("Curse");
        if(actor.Moment==CareerMoment.CardPrepared)
        {
            if(actor.Definition==Row+"omen_transfer")actor.SetUsable(actor.Cards().Any(Curse));
            return;
        }
        if(actor.Moment!=CareerMoment.Card)return;
        if(actor.Definition==Row+"omen_transfer")
            actor.ChooseCards(new CardSelectionRequest("恶兆转移",1,1),Curse,(next,result)=>{
                if(result.Selected.Count!=1||!next.BurnHandCard(result.Selected[0].InstanceId))return;
                next.AddBuff("buff_weak",2,CareerTargets.Selected);next.AddBuff("buff_vulnerability",2,CareerTargets.Selected);
            },true);
    }

    private static void SelectCards(ICareerBoardTurn t,string title,Func<CombatCardView,bool> eligible,int maximum,bool optional,
        Action<ICareerBoardTurn,IReadOnlyList<CombatCardView>> submit,bool requireOriginalTarget=false)
    {
        ((ICardSelectionTurn)t).ChooseCards(new CardSelectionRequest(title,optional?0:maximum,maximum,optional?"取消":null,!optional),
            c=>!c.Tags.Contains("Froze")&&eligible(c),(next,result)=>submit(next,result.Selected),requireOriginalTarget);
    }
}
