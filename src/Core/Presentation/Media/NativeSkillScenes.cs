using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private sealed class OriginalSkillMedia
    {
        internal FightUI Page=null!;
        internal FightManager Fight=null!;
        internal IStatusManager Body=null!;
        internal DataConfig Career=null!;
        internal ScriptExecutor Source=null!;
        internal CardItem[] Hand=Array.Empty<CardItem>();
        internal string? DrawSubject,TransformSubject,ConfirmedSubject;
        internal bool Returned,Sent;
    }
    private sealed class SkillDraw
    {
        internal NativeSkill Original=null!;
        internal DataConfig Data=null!;
        internal CardItem[] Before=Array.Empty<CardItem>();
    }
    private sealed class TransformedCard
    {
        internal NativeSkill Original=null!;
        internal int HandIndex;
        internal UnityEngine.GameObject Control=null!;
        internal DataConfig Before=null!;
    }
    private readonly List<SkillDraw> skillDraws=new();
    private NativeSkill? selectingSkill;
    private IReadOnlyList<IDataConfig>? selectedSkillCards;
    private SkillItem? usingSkill;
    private NativeSkill? originalSkillScript;

    private void InstallSkillEvidence()
    {
        Hook(typeof(SkillItem),"$Rougamo_TrueUse",nameof(EnterOriginalSkillUse),null,Type.EmptyTypes,nameof(LeaveOriginalSkillUse));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.RunScript),nameof(EnterOriginalSkillScript),null,new[]{typeof(string)},nameof(LeaveOriginalSkillScript));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.PackToDeckAction),nameof(ObserveSkillSelection),null);
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.GetCardFromDeck),nameof(BeforeSelectedDraw),nameof(AfterSelectedDraw));
        Hook(typeof(FightUI),"$Rougamo_CreateCardItem",nameof(BeforeSkillQueue),null,new[]{typeof(DataConfig)});
        Hook(typeof(FightUI),"$Rougamo_CreateCardItemInternal",nameof(BeforeSelectedHand),nameof(AfterSelectedHand));
        Hook(typeof(FightUI),"$Rougamo_Init",nameof(ReleaseSkillPage),null,Type.EmptyTypes);
        Hook(typeof(CardItem),"$Rougamo_TransformToConfiguredType",nameof(BeforeSkillTransform),nameof(AfterSkillTransform));
    }
    private static void EnterOriginalSkillUse(SkillItem __instance,out SkillItem? __state)
    {__state=current?.usingSkill;if(current!=null)current.usingSkill=__instance;}
    private static void LeaveOriginalSkillUse(SkillItem? __state){if(current!=null)current.usingSkill=__state;}
    private static void EnterOriginalSkillScript(ScriptExecutor __instance,string __0,out NativeSkill? __state)
    {
        __state=current?.originalSkillScript;var h=current;if(h==null)return;
        var action=h.activeSkill;
        h.originalSkillScript=__0=="UseScript"&&action?.Proof!=null&&ReferenceEquals(action.Proof.Source,__instance)?action:null;
    }
    private static void LeaveOriginalSkillScript(NativeSkill? __state){if(current!=null)current.originalSkillScript=__state;}
    private OriginalSkillMedia? CaptureSkill(NativeSkill action,SkillItem item)
    {
        var native=FightManager.Instance;var page=UIManager.Instance?.GetUI<FightUI>("FightUI");var body=FightPlayer.Instance?.Status;
        if(!ReferenceEquals(usingSkill,item)||native==null||native.IsFake||FightUI.IsReset||page==null||body==null||item.scriptExecutor is not ScriptExecutor source||
            !ReferenceEquals(source.Self,body)||!ReferenceEquals(source.dataConfig,item.dataConfig)||action.Role.Career is not DataConfig career||LocalCareer() is not string id)return null;
        string? Subject(OriginalSkillCompletion evidence)
        {
            var subject=PresentationSubjects.CareerSkill(id,action.Definition,evidence);
            return media.HasPresentation(PresentationSlot.SkillScene,subject)?subject:null;
        }
        string? draw=Subject(OriginalSkillCompletion.SelectedDeckCardEnteredHand),transform=Subject(OriginalSkillCompletion.HandCardTransformed);
        return draw==null&&transform==null?null:new OriginalSkillMedia{Page=page,Fight=native,Body=body,Career=career,Source=source,DrawSubject=draw,
            TransformSubject=transform,Hand=transform==null?Array.Empty<CardItem>():FightUI.cardItemList.ToArray()};
    }
    private bool SameSkill(NativeSkill action)
    {
        var p=action.Proof;
        return p!=null&&!p.Sent&&ReferenceEquals(current,this)&&owner.HasLocalPlayer&&owner.LocalPlayer.Id==action.Actor&&
            scopes.IsLive(action.Battle)&&battle.Equals(action.Battle)&&ReferenceEquals(RoleTable.Instance,action.Role)&&action.Role.Id==action.Actor&&
            ReferenceEquals(action.Role.Career,p.Career)&&ReferenceEquals(FightManager.Instance,p.Fight)&&!p.Fight.IsFake&&!FightUI.IsReset&&
            p.Fight.fightType is not (FightType.Win or FightType.Loss or FightType.Escape)&&
            ReferenceEquals(UIManager.Instance?.GetUI<FightUI>("FightUI"),p.Page)&&ReferenceEquals(FightPlayer.Instance?.Status,p.Body)&&ReferenceEquals(p.Source.Self,p.Body);
    }
    private void ShowOriginalSkill(NativeSkill action)
    {
        if(!SameSkill(action)||action.Proof is not {Returned:true,ConfirmedSubject:string subject} p)return;
        p.Sent=true;
        careers.ConfirmedFormSkill(action.FormUse);
        media.NativeSignal(action.Battle,PresentationSlot.SkillScene,subject,action.Operation,"confirmed-skill",LocalCareer());
        RoleVoice(action.Battle,PresentationSubjects.SkillVoice(action.Definition),action.Operation);
    }
    private static void ObserveSkillSelection(ScriptExecutor __instance,List<IDataConfig> __1,ref Action<List<IDataConfig>> __2)
    {
        var h=current;var action=h?.activeSkill;
        if(h==null||action?.Proof?.DrawSubject==null||!ReferenceEquals(h.originalSkillScript,action)||!h.SameSkill(action)||!ReferenceEquals(action.Proof.Source,__instance)||__1==null||__2==null)return;
        var offered=__1.ToArray();var callback=__2;
        __2=selection=>{
            var old=h.selectingSkill;var oldCards=h.selectedSkillCards;
            try{
                h.selectingSkill=h.SameSkill(action)?action:null;
                h.selectedSkillCards=selection?.Where(s=>offered.Any(o=>ReferenceEquals(o,s))).ToArray();
                callback(selection!);
            }
            finally{h.selectingSkill=old;h.selectedSkillCards=oldCards;}
        };
    }
    private static void BeforeSelectedDraw(ScriptExecutor __instance,IDataConfig __0,out SkillDraw? __state)
    {
        __state=null;var h=current;var action=h?.selectingSkill;
        if(h==null||action?.Proof==null||!h.SameSkill(action)||!ReferenceEquals(__instance,action.Proof.Source)||__0 is not DataConfig data||
            h.selectedSkillCards?.Any(c=>ReferenceEquals(c,data))!=true||FightCardManager.Instance?.cardList?.Any(c=>ReferenceEquals(c,data))!=true||
            action.Proof.Page.createCardQueue.Any(c=>ReferenceEquals(c,data)))return;
        __state=new SkillDraw{Original=action,Data=data};
    }
    private static void AfterSelectedDraw(SkillDraw? __state)=>Guard(h=>{
        if(__state is not {} draw||!h.SameSkill(draw.Original)||!draw.Original.Proof!.Page.createCardQueue.Any(c=>ReferenceEquals(c,draw.Data)))return;
        h.skillDraws.Add(draw);
    });
    private static void ReleaseSkillPage(FightUI __instance)=>Guard(h=>h.skillDraws.RemoveAll(d=>ReferenceEquals(d.Original.Proof?.Page,__instance)));
    private static void BeforeSkillQueue(FightUI __instance,DataConfig __0)=>Guard(h=>{
        if(!__instance.createCardQueue.Any(c=>ReferenceEquals(c,__0)))h.skillDraws.RemoveAll(d=>ReferenceEquals(d.Data,__0)&&ReferenceEquals(d.Original.Proof?.Page,__instance));
    });
    private static void BeforeSelectedHand(FightUI __instance,DataConfig __0,out SkillDraw? __state)
    {
        __state=null;var h=current;if(h==null)return;
        var row=h.skillDraws.FirstOrDefault(d=>ReferenceEquals(d.Original.Proof?.Page,__instance)&&ReferenceEquals(d.Data,__0));
        if(row==null)return;
        h.skillDraws.Remove(row);
        if(!h.SameSkill(row.Original))return;
        row.Before=FightUI.cardItemList.ToArray();__state=row;
    }
    private static void AfterSelectedHand(SkillDraw? __state)=>Guard(h=>{
        if(__state is not {} row||!h.SameSkill(row.Original)||!FightUI.cardItemList.Any(item=>item!=null&&ReferenceEquals(item.dataConfig,row.Data)&&
            !row.Before.Any(prior=>ReferenceEquals(prior,item))))return;
        var p=row.Original.Proof!;p.ConfirmedSubject=p.DrawSubject;h.ShowOriginalSkill(row.Original);
    });
    private static void BeforeSkillTransform(CardItem __instance,DataConfig __0,out TransformedCard? __state)
    {
        __state=null;var h=current;var action=h?.activeSkill;
        if(h==null||action?.Proof?.TransformSubject==null||!ReferenceEquals(h.originalSkillScript,action)||!h.SameSkill(action)||__instance==null||__0==null||
            !action.Proof.Hand.Any(card=>ReferenceEquals(card,__instance))||
            __instance.dataConfig==null||ReferenceEquals(__0,__instance.dataConfig))return;
        int index=FightUI.cardItemList.IndexOf(__instance);if(index<0)return;
        __state=new TransformedCard{Original=action,HandIndex=index,Control=__instance.gameObject,Before=__instance.dataConfig};
    }
    private static void AfterSkillTransform(TransformedCard? __state,DataConfig __0,CardItem __result)=>Guard(h=>{
        if(__state is not {} row||!h.SameSkill(row.Original)||__result==null||row.HandIndex>=FightUI.cardItemList.Count||
            !ReferenceEquals(FightUI.cardItemList[row.HandIndex],__result)||!ReferenceEquals(row.Control,__result.gameObject)||
            !ReferenceEquals(__result.dataConfig,__0)||ReferenceEquals(row.Before,__result.dataConfig))return;
        var p=row.Original.Proof!;p.ConfirmedSubject=p.TransformSubject;h.ShowOriginalSkill(row.Original);
    });
}
