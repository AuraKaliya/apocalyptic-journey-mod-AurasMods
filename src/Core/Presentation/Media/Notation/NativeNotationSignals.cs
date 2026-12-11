using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using UnityEngine;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private sealed class NoteBody
    {
        internal ScopeRef Scope;
        internal string Viewer="";
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal StatusManager Body=null!;
        internal FightUI Page=null!;
        internal MediaService.NoteRule Rule=null!;
        internal NotationGraphic? View;
        internal long Assets;
        internal string Text="";
    }
    private sealed class NotePlay
    {
        internal ScopeRef Scope;
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal StatusManager Body=null!;
        internal FightUI Page=null!;
        internal string Member="",Physical="",Card="";
        internal Vector2 Point,Size;
        internal float Rotation;
        internal bool Visible,Committed;
        internal readonly HashSet<string> Seen=new(StringComparer.Ordinal);
        internal readonly HashSet<string> Successful=new(StringComparer.Ordinal);
        internal readonly Dictionary<(string Rule,string Step),(string Before,string After)> Writes=new();
        internal readonly List<NoteCueValue> Cues=new();
        internal readonly Dictionary<string,MediaService.NoteRule> Rules=new(StringComparer.Ordinal);
    }
    private sealed class NoteCueValue
    {
        internal MediaService.NoteRule Rule=null!;
        internal string Step="",Token="",Phrase="";
        internal int Slot;
        internal bool Played;
    }
    private readonly Dictionary<string,NoteBody> noteBoards=new(StringComparer.Ordinal);
    private readonly Dictionary<string,NotePlay> notePlays=new(StringComparer.Ordinal);
    private bool notationDirty=true;
    private FightUI? notationPage;
    private readonly Dictionary<string,SkillHint> skillHints=new(StringComparer.Ordinal);
    internal void InvalidateNotation()=>notationDirty=true;
    private void BoardChanged(ScopeRef scope){if(battle.Equals(scope))InvalidateNotation();}
    private void AttachNotation()
    {
        careers.BoardsChanged+=BoardChanged;cardPayments.OriginalVisualStarted+=NoteCardStart;cardPayments.OriginalVisualCommitted+=NoteCardCommitted;
        cardPayments.TargetedEffectResolved+=NoteCardResolved;cardPayments.OriginalVisualEnded+=NotePlayEnded;careers.OriginalTextWritten+=NoteWrite;
    }
    private void DetachNotation()
    {
        careers.BoardsChanged-=BoardChanged;cardPayments.OriginalVisualStarted-=NoteCardStart;cardPayments.OriginalVisualCommitted-=NoteCardCommitted;
        cardPayments.TargetedEffectResolved-=NoteCardResolved;cardPayments.OriginalVisualEnded-=NotePlayEnded;careers.OriginalTextWritten-=NoteWrite;CloseNotation();
    }
    private void CloseNotation(ScopeRef? scope=null)
    {
        notationDirty=true;notationPage=null;
        foreach(var hint in skillHints.Values)hint.Clear();skillHints.Clear();
        foreach(var row in noteBoards.Where(p=>!scope.HasValue||p.Value.Scope.Equals(scope.Value)).ToArray())DropNotation(row.Key);
        foreach(var row in notePlays.Where(p=>!scope.HasValue||p.Value.Scope.Equals(scope.Value)).ToArray())notePlays.Remove(row.Key);
    }
    private void NotePlayEnded(ScopeRef scope,string play)
    {if(notePlays.TryGetValue(play,out var original)&&original.Scope.Equals(scope))notePlays.Remove(play);}
    private void NoteWrite(ScopeRef scope,StatusManager body,string career,string field,string play,string step,string before,string after)
    {
        if(!notePlays.TryGetValue(play,out var original)||!original.Scope.Equals(scope)||!ReferenceEquals(original.Body,body))return;
        foreach(var rule in original.Rules.Values.Where(r=>r.Spec.Career==career&&r.Spec.Field==field&&media.CurrentNotation(r)))
            original.Writes[(rule.Id,step)]=(before,after);
    }
    private void NoteCardResolved(ScopeRef scope,OwnerRef player,string card,string play,string? target)
    {
        if(CombatCardService.CurrentEffectStep is not string step||!notePlays.TryGetValue(play,out var original)||!original.Scope.Equals(scope)||
            original.Member!=player.Id||original.Card!=card)return;
        original.Successful.Add(step);
        if(original.Committed)DeliverNotes(play,original);
    }
    internal void DropNotation(string id)
    {
        notationDirty=true;if(skillHints.Remove(id,out var hint))hint.Clear();
        if(noteBoards.TryGetValue(id,out var old))
        {
            if(old.View!=null){old.View.gameObject.SetActive(false);old.View.Release();UnityEngine.Object.Destroy(old.View.gameObject);}
            noteBoards.Remove(id);
        }
    }
    private bool OriginalNotes(ScopeRef scope,string viewer,FightManager fight,object epoch,StatusManager body,FightUI page)
    {
        return battle.Equals(scope)&&scopes.IsLive(scope)&&owner.HasLocalPlayer&&owner.LocalPlayer.Id==viewer&&body!=null&&page!=null&&page.gameObject.activeInHierarchy&&
            ReferenceEquals(FightManager.Instance,fight)&&ReferenceEquals(fight.TempVarsMap,epoch)&&!fight.IsFake&&!FightUI.IsReset&&
            fight.fightType is not (FightType.Win or FightType.Loss or FightType.Escape)&&ReferenceEquals(UIManager.Instance?.GetUI<FightUI>("FightUI"),page)&&
            ReferenceEquals(FightPlayer.Instance?.Status,body)&&body.InstanceId==viewer&&fight.statuses.TryGetValue(viewer,out var actual)&&ReferenceEquals(body,actual);
    }
    private bool OriginalNotes(NoteBody o)=>media.CurrentNotation(o.Rule)&&
        OriginalNotes(o.Scope,o.Viewer,o.Fight,o.Epoch,o.Body,o.Page)&&o.Assets==media.SceneryResourceRevision;
    private void DrawNotations(IReadOnlyCollection<string>? committedBoards=null)
    {
        foreach(var b in noteBoards.Values.ToArray())if(!OriginalNotes(b)){DropNotation(b.Rule.Id);notationDirty=true;}
        if(battle is not ScopeRef scope||!owner.HasLocalPlayer||FightManager.Instance is not FightManager fight||FightPlayer.Instance?.Status is not StatusManager body||
            UIManager.Instance?.GetUI<FightUI>("FightUI") is not FightUI page||!OriginalNotes(scope,owner.LocalPlayer.Id,fight,fight.TempVarsMap,body,page))
        {
            if(notationPage!=null){foreach(var hint in skillHints.Values)hint.Clear();skillHints.Clear();}
            notationPage=null;notationDirty=true;return;
        }
        if(notationPage!=page){notationPage=page;notationDirty=true;}
        if(!notationDirty&&committedBoards==null)
        {
            foreach(var hint in skillHints.Values)hint.Refresh(page);
            return;
        }
        notationDirty=false;
        foreach(var rule in media.Notations.ToArray())
        {
            var layout=rule.Spec.Layout;
            if(layout.Skill.Length!=0)
            {
                if(!skillHints.TryGetValue(rule.Id,out var hint))skillHints.Add(rule.Id,hint=new SkillHint(layout.Skill));
                var detail=careers.DisplayField(scope,rule.Spec.Career,layout.DetailField);
                hint.Value=detail.Length==0?"":"\n"+layout.DetailLabel+detail;
                hint.Refresh(page);
            }
            string notes=careers.DisplayField(scope,rule.Spec.Career,rule.Spec.Field);
            if(!noteBoards.TryGetValue(rule.Id,out var state))
            {
                if(notes.Length==0&&(committedBoards==null||!committedBoards.Contains(rule.Id)))continue;
                state=new NoteBody{Scope=scope,Viewer=owner.LocalPlayer.Id,Fight=fight,Epoch=fight.TempVarsMap,Body=body,Page=page,Rule=rule,Assets=media.SceneryResourceRevision};
                noteBoards[rule.Id]=state;
                var go=new GameObject("Aura.Notation."+rule.Id,typeof(RectTransform));
                try
                {
                    go.transform.SetParent(page.transform,false);
                    var view=go.AddComponent<NotationGraphic>();state.View=view;
                    view.Bind(media,state.Scope,rule,effectBundles,()=>OriginalNotes(state),log);
                }
                catch(Exception error)
                {
                    state.View?.Release();state.View=null;go.SetActive(false);UnityEngine.Object.Destroy(go);
                    Diag.For(log, "presentation.notation-unavailable")?.Write(("source", rule.Id), ("reason", error.GetBaseException()));
                }
            }
            if(state.Text!=notes)
            {
                state.Text=notes;
                media.RecordNotation?.Invoke(scope,rule,notes,"","","",0,0,default,default,0,false);
            }
            if(state.View!=null)state.View.Show(notes);
        }
    }
    private void NoteCardStart(CombatCardService.PlayAttempt action,CommonCardItem item)
    {
        if(!action.NativeAdventure||item==null||item.dataConfig==null||!owner.HasLocalPlayer||action.Battle.Owner.Id!=owner.LocalPlayer.Id||
            fightScene() is not FightUI page||FightManager.Instance is not FightManager fight||FightPlayer.Instance?.Status is not StatusManager body||
            !OriginalNotes(action.Battle.Scope,action.Battle.Owner.Id,fight,fight.TempVarsMap,body,page)||
            cardPayments.Source is not NativeCombatCards host||!ReferenceEquals(host.OriginalPhysicalCard(action.Cost.InstanceId),item.dataConfig))return;
        var note=new NotePlay{Scope=action.Battle.Scope,Fight=fight,Epoch=fight.TempVarsMap,Body=body,Page=page,Member=action.Battle.Owner.Id,
            Physical=action.Cost.InstanceId,Card=action.Definition};
        foreach(var r in media.Notations.Where(r=>r.Spec.Glyphs.Any(g=>g.Card==action.Definition)))note.Rules.Add(r.Id,r);
        if(note.Rules.Count==0)return;
        var visual=item.transform.Find("Front/icon")??item.transform.Find("Front/background")??item.transform;
        var canvas=visual.GetComponentInParent<Canvas>();var cam=canvas==null?Camera.main:canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera??Camera.main;
        if(visual.gameObject.activeInHierarchy&&(canvas!=null||cam!=null))
        {
            if(visual is RectTransform rect)
            {
                var corners=new Vector3[4];rect.GetWorldCorners(corners);
                var a=RectTransformUtility.WorldToScreenPoint(cam,corners[0]);var b=RectTransformUtility.WorldToScreenPoint(cam,corners[1]);
                var c=RectTransformUtility.WorldToScreenPoint(cam,corners[2]);var d=RectTransformUtility.WorldToScreenPoint(cam,corners[3]);
                note.Point=(a+c)*.5f;note.Size=new Vector2(Vector2.Distance(a,d),Vector2.Distance(a,b));note.Rotation=Mathf.Atan2(d.y-a.y,d.x-a.x)*Mathf.Rad2Deg;
            }
            else
            {note.Point=RectTransformUtility.WorldToScreenPoint(cam,visual.position);note.Size=Vector2.one;note.Rotation=visual.eulerAngles.z;}
            note.Visible=note.Point.x>=0&&note.Point.y>=0&&note.Point.x<=Screen.width&&note.Point.y<=Screen.height&&
                (cam==null||cam.WorldToScreenPoint(visual.position).z>=cam.nearClipPlane);
        }
        notePlays[action.Play]=note;
        static FightUI? fightScene()=>UIManager.Instance?.GetUI<FightUI>("FightUI");
    }
    internal Result<Unit> NoteCue(ScopeRef scope,OwnerRef player,MediaService.NoteRule rule,string play,string token,int slot,string phrase)
    {
        string? step=CombatCardService.CurrentEffectStep;
        if(play!=CombatCardService.CurrentPlayId||string.IsNullOrEmpty(step)||!notePlays.TryGetValue(play,out var original)||!scope.Equals(original.Scope)||
            !original.Rules.TryGetValue(rule.Id,out var frozen)||!ReferenceEquals(rule,frozen)||original.Member!=player.Id||
            !OriginalNotes(scope,player.Id,original.Fight,original.Epoch,original.Body,original.Page))
            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"没有这张本人原牌正在执行的效果步。");
        if(slot<0||slot>=rule.Spec.Layout.Slots.Count||!rule.Spec.Glyphs.Any(g=>g.Token==token&&g.Card==original.Card)||phrase==null||
            phrase.Length!=0&&(phrase.Length!=rule.Spec.Layout.Slots.Count||slot!=phrase.Length-1||phrase.Any(c=>!rule.Spec.Glyphs.Any(g=>g.Token==c.ToString()))))
            return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"符号、槽位或本次完成的谱句不符。");
        if(!original.Writes.TryGetValue((rule.Id,step),out var write)||write.Before.Length!=slot||
            write.Before.Any(c=>!rule.Spec.Glyphs.Any(g=>g.Token==c.ToString()))||
            (phrase.Length==0?write.After!=write.Before+token:
                phrase!=write.Before+token||!(write.After==token||write.After==""||write.After==phrase)))
            return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"本效果步缺少与符号和谱位吻合的实际谱面写入。");
        if(original.Seen.Add(rule.Id+"/"+step))
            original.Cues.Add(new NoteCueValue{Rule=rule,Step=step,Token=token,Slot=slot,Phrase=phrase});
        if(original.Committed)DeliverNotes(play,original);
        return Result<Unit>.Success(Unit.Value);
    }
    private void NoteCardCommitted(ScopeRef scope,OwnerRef buyer,string play,string action,StatusManager? physical,string stamp)
    {
        if(notePlays.TryGetValue(play,out var original)&&scope.Equals(original.Scope)&&buyer.Id==original.Member&&
            (physical==null||ReferenceEquals(original.Body,physical))&&OriginalNotes(scope,buyer.Id,original.Fight,original.Epoch,original.Body,original.Page))
        {original.Committed=true;DeliverNotes(play,original);}
    }
    private void DeliverNotes(string play,NotePlay card)
    {
        if(!OriginalNotes(card.Scope,card.Member,card.Fight,card.Epoch,card.Body,card.Page))return;
        var eligible=card.Cues.Where(c=>!c.Played&&card.Successful.Contains(c.Step)).ToArray();
        if(eligible.Length==0)return;
        DrawNotations(eligible.Select(c=>c.Rule.Id).Distinct().ToArray());
        foreach(var group in eligible.GroupBy(c=>c.Rule))
        {
            var notes=group.ToArray();foreach(var c in notes)c.Played=true;
            if(!media.CurrentNotation(group.Key)||!noteBoards.TryGetValue(group.Key.Id,out var board)||board.View==null)
            {Diag.For(log, "presentation.original-notation-ended")?.Write(("original", play), ("source", group.Key.Id));continue;}
            for(int i=0;i<notes.Length;i++)
            {
                var cue=notes[i];
                int index=card.Cues.TakeWhile(c=>!ReferenceEquals(c,cue)).Count(c=>ReferenceEquals(c.Rule,group.Key)&&card.Successful.Contains(c.Step));
                media.RecordNotation?.Invoke(card.Scope,group.Key,board.Text,play,cue.Token,cue.Phrase,cue.Slot,index,
                    card.Point,card.Size,card.Rotation,card.Visible);
                board.View.Cue(cue.Token,cue.Slot,cue.Phrase,card.Point,card.Size,card.Rotation,index,card.Visible);
            }
            Diag.For(log, "presentation.original-notation")?.Write(
                ("player", card.Member), ("original", play), ("physical", card.Physical),
                ("cues", notes.Length), ("visible", card.Visible));
        }
    }
}
