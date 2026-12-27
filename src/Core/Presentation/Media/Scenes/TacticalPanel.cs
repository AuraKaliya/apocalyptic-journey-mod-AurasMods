using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Hosting;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;

namespace Aura.Core.Presentation.Media;

internal sealed class TacticalPanel:IDisposable
{
    private readonly NetworkActionService network;
    private readonly TacticalSignal[] signals;
    private readonly RectTransform emoji,root,launcher,palette,layer;
    private readonly Transform nativePalette;
    private readonly FightManager battle;
    private readonly object epoch;
    private readonly string player;
    private readonly TMP_FontAsset? font;
    private readonly double entered;
    private readonly Dictionary<string,SignalEffect> effects=new();
    private readonly Dictionary<string,double> received=new();
    private double cooldown;
    private RectTransform? cursor;
    private TravelMark? guide,hover;
    private TacticalSignal? armed;
    private bool closed;

    internal ScopeRef Scope {get;}
    internal Action<ScopeRef,string,string,string>? Observed;
    internal bool Captures=>armed!=null||palette!=null&&palette.gameObject.activeInHierarchy;
    internal TacticalPanel(NetworkActionService service,TacticalSignal[] choices,RectTransform source,RectTransform page,string id,ScopeRef scope)
    {
        Scope=scope;
        network=service;signals=choices;emoji=source;root=page;player=id;
        nativePalette=source.parent.Find("Panel");
        entered=Mirror.NetworkTime.time;
        battle=FightManager.Instance;epoch=battle.TempVarsMap;
        font=page.GetComponentInChildren<TMP_Text>(true)?.font;
        layer=Cover(root,"Aura.Tactics",false);
        launcher=Launcher(source.parent,font,Toggle);
        launcher.anchorMin=source.anchorMin;launcher.anchorMax=source.anchorMax;launcher.pivot=source.pivot;
        launcher.anchoredPosition=source.anchoredPosition+Vector2.right*65;
        palette=Palette(layer,font);
        for(int i=0;i<choices.Length;i++)
        {
            var choice=choices[i];
            var button=SignalButton(palette,font,i,choice.Id,choice.Title,Tint(choice));
            if(choice.Target==SignalTarget.Self)button.onClick.AddListener(()=>Send(choice,player));
            else
            {
                var pointer=button.gameObject.AddComponent<TravelPointer>();
                pointer.Begin=p=>Arm(choice,p);
                pointer.Move=Aim;
                pointer.End=(p,moved)=>{if(moved)Confirm(p);else if(armed!=null)palette.gameObject.SetActive(false);};
            }
        }
        palette.gameObject.SetActive(false);
        network.PresentationReceived+=Receive;
        network.MembershipChanged+=RoomChanged;
    }
    internal bool Matches(RectTransform button,string id)=>!closed&&root!=null&&launcher!=null&&emoji==button&&player==id&&
        ReferenceEquals(battle,FightManager.Instance)&&ReferenceEquals(epoch,battle.TempVarsMap);
    private static int Tint(TacticalSignal s)=>s.Target switch
    {SignalTarget.Enemy=>0xff9577,SignalTarget.Ally=>0x87f5d9,_=>0xffe4a0};
    private void Toggle()
    {
        if(closed)return;
        if(armed!=null||palette.gameObject.activeSelf){Cancel();return;}
        layer.SetAsLastSibling();
        Vector2 point=root.InverseTransformPoint(launcher.position);
        palette.anchoredPosition=PalettePosition(root.rect,point);
        palette.gameObject.SetActive(true);
    }
    private StatusManager? Find(string id)=>battle!=null&&battle.statuses!=null&&battle.statuses.TryGetValue(id,out var unit)&&
        unit!=null&&unit.InstanceId==id&&unit.CurHp>0&&unit.state!=IStatusManager.State.Dead?unit:null;
    private static bool Allowed(TacticalSignal s,StatusManager unit,string sender)=>s.Target switch
    {
        SignalTarget.Enemy=>unit.fatherObject is Enemy,
        SignalTarget.Ally=>unit.fatherObject is FightPlayer or OtherPlayer or Partner,
        SignalTarget.Self=>unit.InstanceId==sender,
        _=>false
    };
    private StatusManager? Pick(Vector2 point)
    {
        if(armed==null||battle.statuses==null)return null;
        float best=float.MaxValue;StatusManager? nearest=null;
        foreach(var body in battle.statuses.Values)
        {
            if(body==null||!Allowed(armed,body,player)||!UnitScreen.TryRect(body,out var r)||!r.Contains(point))continue;
            float distance=(r.center-point).sqrMagnitude;
            if(distance<best){best=distance;nearest=body;}
        }
        return nearest;
    }
    private void Arm(TacticalSignal choice,Vector2 position)
    {
        if(closed||armed!=null)return;
        armed=choice;
        cursor=Cover(layer,"Select",true);
        cursor.gameObject.AddComponent<TravelPointer>().End=(p,_)=>Confirm(p);
        guide=Mark(cursor,"Arrow",Tint(choice),1);hover=Mark(cursor,choice.Id,Tint(choice),55);
        var info=Box(cursor,"Prompt",0,0,404,44);
        info.anchorMin=info.anchorMax=new Vector2(.5f,.85f);
        SceneSurface.Frame(info,SceneFrame.Kind.Panel);
        Label(info,font,choice.Title+(choice.Target==SignalTarget.Enemy?"  ·  选择敌人":"  ·  选择友方")+"    右键取消",20);
        Aim(position);
    }
    private void Aim(Vector2 position)
    {
        if(guide==null||hover==null||Find(player) is not {} sender||!UnitScreen.TryRect(sender,out var from))return;
        var target=Pick(position);
        bool locked=target!=null;
        if(target!=null&&UnitScreen.TryRect(target,out var bounds))position=bounds.center;
        var end=UnitScreen.Local(layer,position);
        guide.Aim(UnitScreen.Local(layer,from.center),end);
        hover.rectTransform.anchoredPosition=end;
        hover.rectTransform.localScale=locked?Vector3.one*1.24f:Vector3.one*.75f;
    }
    private void Confirm(Vector2 point)
    {
        if(!closed&&armed!=null&&Pick(point) is {} target)Send(armed,target.InstanceId);
        else Cancel();
    }
    private void Cancel()
    {
        armed=null;Retire(cursor);cursor=null;guide=null;hover=null;
        if(palette!=null)palette.gameObject.SetActive(false);
    }
    internal void Tick()
    {
        if(closed)return;
        var mouse=Mouse.current;
        bool covered=nativePalette!=null&&nativePalette.gameObject.activeInHierarchy;
        if(launcher.gameObject.activeSelf==covered)launcher.gameObject.SetActive(!covered);
        if(covered||!Application.isFocused||Keyboard.current?.escapeKey.wasPressedThisFrame==true||
            mouse?.rightButton.wasPressedThisFrame==true||Find(player)==null)Cancel();
        else if(armed!=null&&mouse!=null)Aim(mouse.position.ReadValue());
        else if(palette.gameObject.activeSelf&&mouse?.leftButton.wasPressedThisFrame==true)
        {
            var p=mouse.position.ReadValue();
            if(!palette.rect.Contains(UnitScreen.Local(palette,p))&&!launcher.rect.Contains(UnitScreen.Local(launcher,p)))Cancel();
        }
        if(effects.Count==0)return;
        string? expired=null;
        foreach(var pair in effects)
            if(!pair.Value.Advance(this)){expired=pair.Key;break;}
        if(expired!=null){effects[expired].Dispose();effects.Remove(expired);}
    }
    private void Send(TacticalSignal signal,string target)
    {
        Cancel();
        double now=Mirror.NetworkTime.time;
        if(closed||now<cooldown||!Display(player,signal,target))return;
        cooldown=now+.85;
        var room=network.CurrentMembership;
        var token=network.CurrentBattleToken(Scope);
        if(!room.Connected||room.LocalMember!=player||string.IsNullOrEmpty(token))return;
        string json=new JObject{["type"]="tactics.v1",["action"]=signal.Id,["target"]=target,["at"]=now,
            ["battle"]=token}.ToString(Formatting.None);
        foreach(var member in room.Members)
            if(member!=player)network.SendPresentation(member,json);
    }
    private void Receive(NetworkPeerMessage packet)
    {
        var room=network.CurrentMembership;
        if(closed||!room.Connected||packet.PlayerId==player||packet.RoomId!=room.RoomId||room.Generation!=packet.Generation||
            !room.Members.Contains(packet.PlayerId)||packet.Payload.Length>1024||!Matches(emoji,player))return;
        JObject json;
        try{json=JObject.Parse(packet.Payload);}catch(JsonException){return;}
        if(!Decode(json,network.CurrentBattleToken(Scope),entered,Mirror.NetworkTime.time,out var action,out var target,out var time))return;
        var signal=Array.Find(signals,s=>s.Id==action);
        if(signal==null||received.TryGetValue(packet.PlayerId,out double prior)&&time-prior<.8)return;
        if(Display(packet.PlayerId,signal,target))received[packet.PlayerId]=time;
    }
    internal static bool Decode(JObject json,string token,double entered,double now,
        out string action,out string target,out double time)
    {
        action=target="";time=0;
        if(json["type"]?.Type!=JTokenType.String||(string?)json["type"]!="tactics.v1"||
           string.IsNullOrEmpty(token)||json["battle"]?.Type!=JTokenType.String||(string?)json["battle"]!=token||
           json["action"]?.Type!=JTokenType.String||json["target"]?.Type!=JTokenType.String||
           json["at"]?.Type is not (JTokenType.Float or JTokenType.Integer))return false;
        try{time=(double)json["at"]!;}catch(OverflowException){return false;}
        action=(string)json["action"]!;target=(string)json["target"]!;
        return action.Length is >0 and <=36&&target.Length is >0 and <=180&&time>=entered-.2&&time<=now+.4&&now-time<=2;
    }
    private bool Display(string sender,TacticalSignal signal,string target)
    {
        if(Find(sender) is not {} a||a.fatherObject is not (FightPlayer or OtherPlayer)||
           Find(target) is not {} b||!Allowed(signal,b,sender)||!UnitScreen.TryRect(a,out _)||!UnitScreen.TryRect(b,out _))return false;
        if(effects.TryGetValue(sender,out var old))old.Dispose();
        int lane=0;
        while(effects.Any(pair=>pair.Key!=sender&&pair.Value.Uses(b,lane)))lane++;
        effects[sender]=new SignalEffect(layer,font,a,b,signal,lane);
        Observed?.Invoke(Scope,sender,target,signal.Title);
        return true;
    }
    private void RoomChanged(NetworkMembership _)
    {
        Cancel();received.Clear();cooldown=0;
        foreach(var effect in effects.Values)effect.Dispose();
        effects.Clear();
    }
    public void Dispose()
    {
        if(closed)return;closed=true;
        network.PresentationReceived-=Receive;network.MembershipChanged-=RoomChanged;
        RoomChanged(network.CurrentMembership);Retire(layer);Retire(launcher);
    }

    private sealed class SignalEffect:IDisposable
    {
        private readonly StatusManager source,target;
        private readonly RectTransform canvas,plate;
        private readonly TravelMark arc;
        private readonly CanvasGroup group;
        private readonly float start=Time.unscaledTime;
        private readonly int lane;
        internal bool Uses(StatusManager unit,int row)=>unit==target&&lane==row;
        internal SignalEffect(RectTransform root,TMP_FontAsset? font,StatusManager from,StatusManager to,TacticalSignal signal,int row)
        {
            source=from;target=to;lane=row;
            canvas=Cover(root,"Callout",false);
            group=canvas.gameObject.AddComponent<CanvasGroup>();group.blocksRaycasts=false;
            arc=Mark(canvas,"Arrow",Tint(signal),1);
            plate=Badge(canvas,font,signal.Id,signal.Title,Tint(signal));
        }
        internal bool Advance(TacticalPanel panel)
        {
            float age=Time.unscaledTime-start;
            if(age>2.8f||canvas==null||source==null||target==null||panel.Find(source.InstanceId)!=source||
               panel.Find(target.InstanceId)!=target||!UnitScreen.TryRect(source,out var from)||!UnitScreen.TryRect(target,out var to))return false;
            float t=Mathf.SmoothStep(0,1,age/.36f);
            var a=UnitScreen.Local(canvas,from.center);
            var b=UnitScreen.Local(canvas,to.center);
            var radius=Mathf.Abs(UnitScreen.Local(canvas,to.max).x-b.x);
            var end=Vector2.Lerp(a,b,t)+Vector2.up*(156*t*(1-t));
            var badge=BadgeCenter(canvas.rect,a,b,Mathf.Min(radius,128),lane);
            plate.anchoredPosition=Vector2.Lerp(a,badge,t)+Vector2.up*(156*t*(1-t));
            arc.Aim(a,end);arc.enabled=source!=target&&age<1.7f;
            group.alpha=Mathf.Clamp01((2.8f-age)*3.2f);
            plate.localScale=Vector3.one*(1+.12f*Mathf.Sin(t*Mathf.PI));
            return true;
        }
        public void Dispose()=>Retire(canvas);
    }
}
