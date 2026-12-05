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
    private static int PartyDrawCount(string pattern)=>pattern switch{
        "SSS"=>2,"UUU"=>0,"TTT"=>0,"CCC"=>0,"SUT"=>0,"UTC"=>0,"TUS"=>0,_=>1};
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
    private static Result<Unit> RegisterDisplay(ICoreSession session,ICareerBoardApi board)
    {
        var views=session.GetService<IViewApi>();if(!views.IsSuccess)return Result<Unit>.Failure(views.Error);
        var scopes=session.GetService<IScopeLifecycle>();if(!scopes.IsSuccess)return Result<Unit>.Failure(scopes.Error);
        var hud=views.Value.RegisterView(new ViewDefinition("MorningScore","1",ScopeKind.Battle,
            new MountSpec(ViewSurface.BattleHud,new ViewRect(.025f,.65f,.26f,.81f))),ctx=>
        {
            var read=board.GetBoard(ctx.Scope,scopes.Value.LocalPlayer,Career);
            if(!read.IsSuccess)return new ViewComponent("Hidden",ComponentKind.Hidden);
            string Field(string key)=>read.Value.TryGetValue(key,out var value)?value:"";
            string guidance=Field("指引牌名"),notes=Field("星谱"),history=Field("谱句"),clock=Field("时钟");
            if(guidance.Length+notes.Length+history.Length+clock.Length==0)return new ViewComponent("Hidden",ComponentKind.Hidden);
            string Symbols(string s)=>string.Join(" ",s.Select(c=>c=='S'?"启":c=='U'?"承":c=='T'?"转":"合"));
            var items=new List<ViewComponent>{new ViewComponent("Notes",ComponentKind.Text,"星谱　"+(notes.Length==0?"—":Symbols(notes)))};
            if(history.Length>0)items.Add(new ViewComponent("Last",ComponentKind.Text,"上一谱句　"+Symbols(history.Split(',').Last())));
            if(clock.Length>0)items.Add(new ViewComponent("Clock",ComponentKind.Text,"奇迹时钟　"+clock));
            if(guidance.Length>0)items.Add(new ViewComponent("Guidance",ComponentKind.Text,"指引　"+guidance));
            return new ViewComponent("Score",ComponentKind.Column,children:items);
        });
        if(!hud.IsSuccess)return Result<Unit>.Failure(hud.Error);
        var observe=board.ObserveBoards(_=>views.Value.Refresh(hud.Value));
        return observe.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(observe.Error);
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
                t.DrawMarked(3,Seal,next=>SelectCards(next,"星图 · 选择焚毁的手牌",next.Cards().Where(c=>c.Zone==CardZone.Hand).ToArray(),3,false,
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
        if(t.PlayId is string play)notation?.ReportNotation(t.Battle,Terrias.Presentation.MorningNotation.Track,play,note.ToString(),position,completed);
    }
    private static void Cadence(ICareerBoardTurn t,string pattern)
    {
        switch(pattern)
        {
            case "SSS":t.AddBuff(Resonance,1,CareerTargets.Allies);break;
            case "UUU":t.DoubleShields(CareerTargets.Allies);t.AdjustBuffs(CareerTargets.Allies,CareerBuffPolarity.Positive,2);break;
            case "TTT":t.AdjustBuffs(CareerTargets.Enemies,CareerBuffPolarity.Negative,0,true);break;
            case "CCC":int hit=(int)Math.Min(int.MaxValue,1L+(long)t.BuffKinds(CareerTargets.Allies)*t.BuffKinds(CareerTargets.Enemies));t.Damage(hit,CareerTargets.Enemies);break;
            case "SUT":t.AddBuff(Resonance,1);t.AddBuff(Resonance,1,CareerTargets.Allies);break;
            case "UTC":t.AddBuff("buff_extraordinary",t.BuffKinds(CareerTargets.Allies));break;
            case "TUS":t.AddBuff("buff_rebirth",30,CareerTargets.Allies);break;
        }
    }
    private static void Compose(ICareerBoardTurn t)
    {
        var candidates=t.Definitions().Where(c=>c.EnabledPack&&!c.Id.StartsWith("*",StringComparison.Ordinal)&&!IsOverture(c.Id)&&c.Id!=WitchScore&&
            c.Id!="Terrias_wuna_wuna_grave_song"&&c.Names.Concat(new[]{c.Name}).Any(n=>n.Contains("曲")&&!n.Contains("圣庭墓曲")&&!n.Contains("聖庭墓曲"))).ToArray();
        if(candidates.Length==0){t.AddBuff(Bless,1);return;}
        t.Give(Pick(t,"Composition",candidates.Select(c=>c.Id)),CardZone.Hand,Seal);
    }
    private static void SelectCards(ICareerBoardTurn t,string title,IReadOnlyList<CombatCardView> original,int maximum,bool optional,
        Action<ICareerBoardTurn,IReadOnlyList<CombatCardView>> submit,bool requireOriginalTarget=false)
    {
        var chosen=new HashSet<string>(StringComparer.Ordinal);
        void Next(ICareerBoardTurn turn)
        {
            var available=turn.Cards().Where(c=>original.Any(o=>o.InstanceId==c.InstanceId&&o.NativeId==c.NativeId&&o.Zone==c.Zone)).ToArray();
            var candidates=original.Where(c=>!chosen.Contains(c.InstanceId)&&available.Any(x=>x.InstanceId==c.InstanceId)).ToArray();
            var selected=original.Where(c=>chosen.Contains(c.InstanceId)&&available.Any(x=>x.InstanceId==c.InstanceId)).ToArray();
            if(candidates.Length==0||selected.Length>=maximum){submit(turn,selected);return;}
            var options=candidates.Select(c=>new ChoiceOption(c.InstanceId,turn.CardInfo(c.NativeId)?.Name??c.NativeId)).ToList();
            if(optional)options.Add(new ChoiceOption("done","完成选择"));
            turn.Choose(title+"（"+selected.Length+"）",options,optional,(next,id)=>
            {
                if(id==null||id=="done"){submit(next,selected);return;}
                if(candidates.Any(c=>c.InstanceId==id))chosen.Add(id);
                Next(next);
            },requireOriginalTarget);
        }
        Next(t);
    }
}
