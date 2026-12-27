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
    // Existing board keys and wire values stay stable across player and party views.
    private const string ScoreKey="星谱", HistoryKey="谱句", PreludeKey="伏谱", ClockKey="时钟";
    private readonly struct ScoreProgress
    {
        internal readonly string Pending;
        internal ScoreProgress(string pending)
        {
            if(pending.Length>2||pending.Any(c=>Notes.IndexOf(c)<0))throw new FormatException("星谱进度无效。");
            Pending=pending;
        }
        internal ScoreProgress Add(char note,out string completed)
        {
            string pattern=Pending+note;
            completed=pattern.Length==3?pattern:"";
            return new ScoreProgress(completed.Length==0?pattern:note.ToString());
        }
        internal string Rewrite()=>Pending.Length==0?"":Pending.Substring(0,Pending.Length-1)+
            Notes[(Notes.IndexOf(Pending[Pending.Length-1])+1)%Notes.Length];
    }
    private static string[] ReadPhrases(ICareerBoardTurn turn)
    {
        var phrases=turn.ReadText(HistoryKey).Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);
        if(phrases.Any(p=>p.Length!=3||p.Any(n=>Notes.IndexOf(n)<0)))throw new FormatException("星谱历史无效。");
        return phrases;
    }
    private static string NoteCard(char note)=>Row+Overtures[Notes.IndexOf(note)];
    private static CareerPartyResult PartyScore(CareerPartyCard action)
    {
        var old=action.Previous.Split('|');
        string notes=new ScoreProgress(old[0]).Pending;int last=-1,total=0,draw=0;
        if(old.Length!=1&&old.Length!=4)throw new FormatException("星谱记录不完整。");
        var culture=System.Globalization.CultureInfo.InvariantCulture;
        if(old.Length==4){last=int.Parse(old[1],culture);total=int.Parse(old[2],culture);}
        string history=old.Length==4?old[3]:"";
        if(history.Any(c=>c<'0'||c>'9')||last!=(history.Length==0?-1:history[history.Length-1]-'0')||
            total!=history.Sum(c=>c-'0'))throw new FormatException("星谱记录不一致。");
        IReadOnlyList<int>? ordered=null;
        string id=Short(action.Definition);int ix=Array.IndexOf(Overtures,id);
        if(ix>=0)
        {
            notes=new ScoreProgress(notes).Add(Notes[ix],out var phrase).Pending;
            if(phrase.Length!=0)
            {
                last=draw=PartyDrawCount(phrase);total=checked(total+draw);
                history+=(char)('0'+draw);
            }
        }
        else switch(id)
        {
            case "blank_star_score":case "star_orbit_transpose":case "rest_mark":notes="";break;
            case "meter_rewrite":notes=new ScoreProgress(notes).Rewrite();break;
            case "witch_star_score":
                ordered=history.Select(c=>c-'0').ToArray();break;
            case "star_score_echo":ordered=last<0?Array.Empty<int>():new[]{last};break;
        }
        string suffix="|"+last.ToString(culture)+"|"+total.ToString(culture)+"|"+history;
        return new CareerPartyResult(notes+suffix,draw,suffix,ordered,null);
    }
    private static string ClearNotes(ICareerBoardTurn t)
    {
        string notes=new ScoreProgress(t.ReadText(ScoreKey)).Pending;t.WriteText(ScoreKey,"");t.SetBuffLevel(Score,0,true);return notes;
    }
    private void Play(ICareerBoardTurn t,bool seat=false)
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
            Record(t,Notes[note],seat);return;
        }
        switch(id)
        {
            case "witch_star_score":
                Replay(t,false);
                break;
            case "star_map":
                t.DrawMarked(3,Seal,next=>SelectCards(next,"星图 · 选择焚毁的手牌",c=>c.Zone==CardZone.Hand,3,false,
                    (turn,chosen)=>{foreach(var c in chosen)turn.Burn(c.InstanceId);}));
                break;
            case "blank_star_score":ClearNotes(t);t.AddBuff(Bless,1);t.Draw(1);break;
            case "meter_rewrite":
                var current=new ScoreProgress(t.ReadText(ScoreKey));
                if(current.Pending.Length>0)t.WriteText(ScoreKey,current.Rewrite());
                break;
            case "prewritten_measure":
                var pending=new HashSet<char>(t.ReadText(PreludeKey)){'U'};
                if(t.ReadBattleValue("OneCost")>=2)pending.Add('T');
                t.WriteText(PreludeKey,new string(Notes.Where(pending.Contains).ToArray()));break;
            case "star_orbit_transpose":foreach(char c in ClearNotes(t))t.Give(NoteCard(c));break;
            case "rest_mark":
                int count=ClearNotes(t).Length;if(count>0){t.AddBuff(Resonance,count);t.Draw(count);}break;
            case "morning_star_stage":t.AddBuff(Stage,1);break;
            case "star_score_echo":
                Replay(t,true);break;
            default:CurseCard(t,id);break;
        }
    }
    private static void Replay(ICareerBoardTurn t,bool latest)
    {
        var history=ReadPhrases(t);
        var phrases=latest&&history.Length>0?new[]{history[history.Length-1]}:history;
        ((ICareerPartySequenceTurn)t).RunPartySequence(phrases.Select(PartyDrawCount).ToArray(),
            (turn,index)=>Cadence(turn,phrases[index]),turn=>
            {
                if(phrases.Length!=0){if(latest)Compose(turn);}
                else if(latest){foreach(char c in "SUT")turn.Give(NoteCard(c));}
                else
                {
                    if(turn.Moment==CareerMoment.Card&&turn is ICardEffectFeedback feedback)
                        feedback.ReportSkippedEffect("NoCompletedPhrase");
                    turn.Notice("尚未完成星谱。");
                }
            });
    }
    private void Record(ICareerBoardTurn t,char note,bool seat)
    {
        var before=new ScoreProgress(t.ReadText(ScoreKey));
        int position=before.Pending.Length;
        string pattern=before.Add(note,out var completed).Pending;
        if(completed.Length!=0)
        {
            var history=t.ReadText(HistoryKey);t.WriteText(HistoryKey,history.Length==0?completed:history+","+completed);
            Cadence(t,completed);
            if(seat)((ICareerPartySequenceTurn)t).RunPartySequence(new[]{PartyDrawCount(completed)},(_,_)=>{});
            else CompleteFamiliarCadence(t);
        }
        t.WriteText(ScoreKey,pattern);Exact(t,Score,pattern.Length);
        if(diagnostics?.IsEnabled("score.progress")==true)
            diagnostics.Emit("score.progress",new Aura.Core.Api.Diagnostics.LogContext(t.Battle),
                ("position",position),("progress",pattern.Length),("completed",completed.Length!=0),("play",t.PlayId??""));
        if(!seat&&t.PlayId is string play)notation?.ReportNotation(t.Battle,Terrias.Presentation.MorningNotation.Track,play,note.ToString(),position,completed);
    }
    private static void Compose(ICareerBoardTurn t)
    {
        var candidates=t.Definitions().Where(c=>c.EnabledPack&&!c.Id.StartsWith("*",StringComparison.Ordinal)&&!IsOverture(c.Id)&&c.Id!=WitchScore&&
            c.Id!="Terrias_wuna_wuna_grave_song"&&c.Names.Concat(new[]{c.Name}).Any(n=>n.Contains("曲")&&!n.Contains("圣庭墓曲")&&!n.Contains("聖庭墓曲"))).ToArray();
        if(candidates.Length==0||t is not ICareerHandEntryTurn hand){t.AddBuff(Bless,1);return;}
        hand.GenerateToHand(Pick(t,"Composition",candidates.Select(c=>c.Id)),Seal,(next,line)=>
        {
            if(ObtainedCard(line)==false)next.AddBuff(Bless,1);
        });
    }
    private static void SelectCards(ICareerBoardTurn t,string title,Func<CombatCardView,bool> eligible,int maximum,bool optional,
        Action<ICareerBoardTurn,IReadOnlyList<CombatCardView>> submit,bool requireOriginalTarget=false)
    {
        ((ICardSelectionTurn)t).ChooseCards(new CardSelectionRequest(title,optional?0:maximum,maximum,optional?"取消":null,!optional),
            c=>!c.Tags.Contains("Froze")&&eligible(c),(next,result)=>submit(next,result.Selected),requireOriginalTarget);
    }
}
