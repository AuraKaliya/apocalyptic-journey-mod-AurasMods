using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    internal sealed class CastMember
    {
        internal PortraitRule Rule=null!;
        internal ResourceUse Use;
        internal Func<ScopeRef,string?>? Selected;
    }
    private readonly Dictionary<(ScenePortraitSlot,string),CastMember> cast=new();
    internal CastMember? ScenePortraitFor(ScenePortraitSlot slot,string id)=>
        cast.TryGetValue((slot,id),out var actor)&&actor.Rule.Owner.IsActive?actor:null;
    private sealed partial class Api:IScenePresentationApi
    {
        public Result<Unit> RegisterScenePortrait(ScenePortraitSlot slot,string subject,PublishedResourceRef model,
            PublishedResourceRef poster,Func<ScopeRef,string?>? selectedFamiliar=null)
        {
            var permission=actor.CheckContentControl();
            if(!permission.IsSuccess)return permission;
            if(!Enum.IsDefined(typeof(ScenePortraitSlot),slot)||!Name(subject,128)||subject.Contains("*")||
               !Pinned(model)||!Pinned(poster)||!model.Id.Provider.Equals(actor.Provider)||!poster.Id.Provider.Equals(actor.Provider)||
               (slot==ScenePortraitSlot.Familiar)!=(selectedFamiliar!=null))
                return Fail<Unit>(CoreErrorCode.InvalidInput,"场景立绘对象或资源身份无效。");
            var name=actor.Provider.Value+"."+slot+"."+subject;
            var spec=new CareerPortraitDefinition(name,mode:PortraitMode.Live2D,model:model,poster:poster);
            var use=slot==ScenePortraitSlot.Familiar?ResourceUse.FamiliarPortrait:ResourceUse.DialoguePortrait;
            if(SourceFor(world.content.ResourceStore,spec,use)!=PortraitSource.Model)
                return Fail<Unit>(CoreErrorCode.SourceUnavailable,"场景立绘资源用途或版本不匹配。");
            var key=(slot,slot==ScenePortraitSlot.MarketHost?actor.Provider.Value+"/"+subject:subject);
            if(world.cast.TryGetValue(key,out var prior))
                return prior.Rule.Owner==actor&&prior.Rule.Matches(spec)&&prior.Selected==selectedFamiliar?Ok():
                    Fail<Unit>(CoreErrorCode.Conflict,"此对象已有场景立绘。");
            var member=new CastMember{Rule=new PortraitRule(actor,spec,++world.portraitRevision),Use=use,Selected=selectedFamiliar};
            world.cast.Add(key,member);
            actor.OnClose(()=>{world.cast.Remove(key);world.companion.Withdraw(member);world.merchant.Withdraw(member);});
            return Ok();
        }
    }

    private sealed class SceneActor
    {
        private CastMember? member;
        private UnityEngine.Component? anchor;
        private Image? holder,replaced;
        private PortraitView? view;
        private long version;
        private float retry;
        internal RectTransform? Rect=>holder!=null?holder.rectTransform:null;
        internal WorldPortrait? World=>view!=null?view.World:null;
        internal void Withdraw(CastMember value){if(member==value)Clear();}
        internal void Clear()
        {
            if(member==null&&holder is null&&view is null)return;
            if(view!=null)view.Dispose();
            if(holder!=null){holder.gameObject.SetActive(false);UnityEngine.Object.Destroy(holder.gameObject);}
            if(replaced!=null)replaced.enabled=true;
            member=null;view=null;holder=null;anchor=null;replaced=null;
        }

        internal void Bind(MediaService media,CastMember? who,UnityEngine.Component? parent,Vector2 size=default,Image? replace=null)
        {
            if(parent==null||!parent.gameObject.activeInHierarchy||who==null||!who.Rule.Owner.IsActive||
                parent is SpriteRenderer role&&!WorldPortrait.Visible(role)){Clear();return;}
            if(member==who&&anchor==parent&&version==media.SceneryResourceRevision&&
                (view!=null&&view.Showing||view==null&&Time.unscaledTime<retry))return;
            Clear();
            try
            {
                version=media.SceneryResourceRevision;anchor=parent;member=who;
                var rule=who.Rule;
                void Warn(string stage,Exception error)=>Diag.For(media.log,"presentation.scene-portrait")?.Write(
                    ("subject",rule.Spec.Career),("stage",stage),("reason",error.GetBaseException()));
                var files=new PortraitFiles(media.content.ResourceStore,media.Resources,rule.Spec,e=>Warn("source",e),who.Use);
                if(parent is SpriteRenderer sprite)
                    view=PortraitView.CreateWorld(sprite,files,rule,version);
                else
                {
                    var box=SceneSurface.Child(parent.transform,"Aura."+rule.Spec.Career);
                    holder=box.gameObject.AddComponent<Image>();
                    holder.raycastTarget=false;holder.enabled=false;
                    box.anchorMin=box.anchorMax=Vector2.one*.5f;box.pivot=new Vector2(.5f,0);box.sizeDelta=size;
                    view=PortraitView.Create(holder,files,rule,version,true);
                }
                view.Show(_=>member==who&&rule.Owner.IsActive&&version==media.SceneryResourceRevision&&anchor!=null,Warn,_=>{});
                if(replace!=null&&replace.enabled){replaced=replace;replace.enabled=false;}
            }
            catch(Exception e)
            {
                Clear();anchor=parent;member=who;retry=Time.unscaledTime+3;
                Diag.For(media.log,"presentation.scene-portrait-unavailable")?.Write(("subject",who.Rule.Spec.Career),("reason",e.GetBaseException()));
            }
        }
    }
    private readonly SceneActor merchant=new(),companion=new();
    private Image? shopCounter;
    private string shopKey="";
    internal void ObserveMarket(string key,Image? image){shopCounter=image;shopKey=key;}
    private void TickMerchant()
    {
        if(shopCounter==null||!shopCounter.gameObject.activeInHierarchy||
           ScenePortraitFor(ScenePortraitSlot.MarketHost,shopKey) is not {} role)
        {merchant.Clear();return;}
        merchant.Bind(this,role,shopCounter.transform,new Vector2(465,805),shopCounter);
        if(merchant.Rect is {} rect)TravelSurface.FitMerchant(shopCounter.rectTransform,rect);
    }
    private static readonly System.Reflection.FieldInfo? RandomFamiliar=AccessTools.Field(typeof(GameEntryUI),"isRandomPartner");
    private float nextSelection;
    private ScopeRef? selectedRun;
    private string? runPartner,selectedPlayer;
    private AnimatorRole? roleAnchor;
    private Transform? rolePage;
    private float nextRole;

    private string? PlayerChoice(string player)
    {
        if(selectedPlayer!=player||selectedRun.HasValue&&!scopes.IsLive(selectedRun.Value))
        {selectedRun=null;selectedPlayer=player;runPartner=null;nextSelection=0;}
        if(Time.unscaledTime<nextSelection)return runPartner;
        nextSelection=Time.unscaledTime+.5f;
        var runs=scopes.Find(ScopeKind.Adventure,scopes.Root,OwnerRef.System);
        if(runs.Count!=1)return runPartner=null;
        selectedRun=runs[0];
        foreach(var callback in cast.Values.Where(c=>c.Selected!=null&&c.Rule.Owner.IsActive).GroupBy(c=>c.Selected).Select(g=>g.First()))
        {
            using var guard=ExecutionGuard.Restrict(callback.Rule.Owner);
            string? result=callback.Selected!(runs[0]);
            if(result!=null&&cast.TryGetValue((ScenePortraitSlot.Familiar,result),out var registered)&&registered.Selected==callback.Selected)
                return runPartner=result;
        }
        return runPartner=null;
    }

    private void TickCompanion(GameEntryUI? lobby,BreaksUI? rest,string player)
    {
        var actor=FightPlayer.Instance;
        string? key;
        if(actor==null&&lobby!=null)
            key=RandomFamiliar?.GetValue(lobby) is false&&GameEntryUI.partner?.data?.TryGetValue("Id",out var id)==true?id:null;
        else key=PlayerChoice(player);
        if(key==null||ScenePortraitFor(ScenePortraitSlot.Familiar,key) is not {} member){companion.Clear();return;}
        if(actor!=null)
        {
            var fight=FightManager.Instance;
            var body=actor.Status as StatusManager;
            if(fight==null||fight.IsFake||FightUI.IsReset||body==null||body.InstanceId!=player||
                body.CurHp<=0||body.state==IStatusManager.State.Dead||!ReferenceEquals(body.fatherObject,actor)||
                fight.statuses==null||!fight.statuses.TryGetValue(player,out var current)||!ReferenceEquals(body,current))
            {companion.Clear();return;}
            var sprite=body.transform.Find("body")?.GetComponent<SpriteRenderer>();
            companion.Bind(this,member,sprite);
            companion.World?.PlaceBattle(body.GetComponent<BoxCollider>(),body.transform.Find("bottom"),Camera.main);
            return;
        }
        var map=lobby==null&&rest==null?mapPage:null;
        Transform? page=lobby!=null?lobby.transform.Find("Content"):rest!=null?rest.transform.Find("Content/RoleList"):
            map!=null&&map.isActiveAndEnabled?map.transform:null;
        if(page==null||!page.gameObject.activeInHierarchy){companion.Clear();return;}
        if(rolePage!=page||roleAnchor==null||roleAnchor.InstanceId!=player||!roleAnchor.isActiveAndEnabled||
            !roleAnchor.transform.IsChildOf(page))
        {
            if(rolePage!=page||Time.unscaledTime>=nextRole)
            {
                nextRole=Time.unscaledTime+.25f;rolePage=page;
                roleAnchor=page.GetComponentsInChildren<AnimatorRole>().FirstOrDefault(r=>r.isActiveAndEnabled&&r.InstanceId==player);
            }
        }
        if(roleAnchor==null||roleAnchor.InstanceId!=player||!roleAnchor.isActiveAndEnabled||
            !roleAnchor.transform.IsChildOf(page)){companion.Clear();return;}
        var scale=roleAnchor.transform.localScale;
        if(Mathf.Abs(scale.x)<.0001f||scale.y<.0001f){companion.Clear();return;}
        if(roleAnchor.TryGetComponent<SpriteRenderer>(out var renderer)&&renderer.sprite!=null)
        {
            var sprite=renderer.sprite;
            float feet=sprite.bounds.min.y+roleAnchor.BottomDistance/sprite.pixelsPerUnit;
            float side=(map!=null?76:114)/scale.y;
            companion.Bind(this,member,renderer);
            companion.World?.Place(new Vector2(-side*.92f,feet),side);
            return;
        }
        if(!roleAnchor.TryGetComponent<Image>(out var image)||!image.isActiveAndEnabled||image.sprite==null||image.color.a<=0)
        {companion.Clear();return;}
        const float height=114;
        companion.Bind(this,member,image,Vector2.one*height);
        if(companion.Rect is {} pet)
        {
            pet.anchorMin=pet.anchorMax=new Vector2(.5f,0);
            pet.localScale=new Vector3(1/scale.x,1/scale.y,1);
            pet.anchoredPosition=new Vector2(height*.92f/scale.x,roleAnchor.BottomDistance);
            pet.GetComponent<Image>().color=new Color(1,1,1,image.color.a);
        }
    }
}
