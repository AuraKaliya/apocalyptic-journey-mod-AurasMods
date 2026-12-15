using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.State;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Data.Save;
using Mirror;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Witch;
using Witch.Core;
using Witch.UI.Window;
using Object=UnityEngine.Object;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class AdventureModeService
{
    private const string RandomProfile="RandomOption";
    private (SessionAccess Owner,ConfiguredOpening Profile,string Player,string Save)? pendingLoadout;
    internal OrdinaryStartChoice? TakeLoadout(RoleTable role)
    {
        var frozen=pendingLoadout;
        pendingLoadout=null;
        if(frozen is not {} entry||entry.Player!=role.Id||entry.Save!=Save||!entry.Owner.IsActive||
           !host.HasLocalPlayer||host.LocalPlayer.Id!=role.Id||role.Career?.data==null)return null;
        using var guard=ExecutionGuard.Restrict(entry.Owner);
        return entry.Profile.ForCareer(role.Career.data["Id"]);
    }
    internal sealed class RandomOption
    {
        internal readonly SessionAccess Owner;
        private readonly Func<ScopeRef,bool> enabled;
        private readonly string[] tokens={"",""};
        // Two independently renewable selections travel as one fixed-size value.
        private readonly bool[] edited=new bool[2];
        internal string Identity=>tokens[0].PadLeft(32,'0')+tokens[1].PadLeft(32,'0');
        internal static string Token(string? selection,int index)
        {
            if(selection?.Length!=64)return "";
            string value=selection.Substring(index*32,32);
            return value==new string('0',32)?"":value;
        }
        internal void Resume(OrdinaryOrder? order)
        {
            if(order?.OwnedBy(OrdinaryOrderSource.From(Owner,RandomProfile))!=true)return;
            for(int i=0;i<2;i++)if(!edited[i])tokens[i]=Token(order.Selection,i);
        }
        internal bool Selected(int index)=>tokens[index].Length!=0;
        internal void Set(int index,bool random){edited[index]=true;tokens[index]=random?Guid.NewGuid().ToString("N"):"";}
        internal void Reset(){tokens[0]=tokens[1]="";edited[0]=edited[1]=false;}
        internal RandomOption(SessionAccess owner,Func<ScopeRef,bool> read){Owner=owner;enabled=read;}
        internal bool Enabled(ScopeRef scope)
        {
            if(!Owner.IsActive)return false;
            try {using(ExecutionGuard.Restrict(Owner))return enabled(scope);}
            catch(Exception ex){Owner.ReportCallback("selection.random",ex);return false;}
        }
        internal OrdinaryStartChoice Choice()=>new(Selected(0)?OrdinaryStartChoice.Random:null,Selected(1)?OrdinaryStartChoice.Random:null);
    }
    internal RandomOption? randomOption;
    internal void ResumeRandomSelection()
    {
        if(randomOption!=null&&host.HasLocalPlayer)randomOption.Resume(OrdinaryFor(host.LocalPlayer.Id));
    }
    private sealed partial class OrdinaryBound:IStartSelectionApi
    {
        public Result<IDisposable> RegisterRandomOption(Func<ScopeRef,bool> enabled)
        {
            var check=access.CheckControl();if(!check.IsSuccess)return Result<IDisposable>.Failure(check.Error);
            if(enabled==null||world.randomOption!=null)return Result<IDisposable>.Failure(CoreErrorCode.Conflict,"随机选择入口不可用。");
            var option=world.randomOption=new RandomOption(access,enabled);
            var lease=new Subscription(()=>{if(world.randomOption==option){world.randomOption=null;world.native?.ClearRandomTiles();}});
            access.OnClose(lease.Dispose);
            return Result<IDisposable>.Success(lease);
        }
    }
    // Host only. Repeated startup attempts reuse the confirmed selections.
    internal bool RevealAtDeparture(string player,out string reason)
    {
        reason="";
        try
        {
            var order=OrdinaryFor(player);
            if(order==null||order.CareerPool==null&&order.PartnerPool==null)return true;
            var catalog=OrdinaryStartCatalog.Read(false);
            string? Pick(StartSlot slot,string[]? roster,string? previous)
            {
                if(roster==null)return previous;
                var live=catalog[slot].Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
                if(previous!=null)
                {
                    if(!live.Contains(previous))throw new InvalidOperationException("已揭晓的选择不可用，请重新选择。");
                    return previous;
                }
                return RandomOpeningSlot(Save+"/"+RandomOption.Token(order.Selection,slot==StartSlot.Career?0:1),player,slot,roster.Where(live.Contains).Distinct(StringComparer.Ordinal));
            }
            var career=Pick(StartSlot.Career,order.CareerPool,order.Career);
            var familiar=Pick(StartSlot.Familiar,order.PartnerPool,order.Familiar);
            if(career==order.Career&&familiar==order.Familiar)return true;
            order.Career=career;order.Familiar=familiar;
            if(order.CareerPool!=null)order.RandomCareer=career;
            if(order.PartnerPool!=null)order.RandomFamiliar=familiar;
            order.Digest=order.Identity();
            var save=GameSaveManager.GetNowSave();string key=OrdinaryKey(player);
            var prior=save.GameVars[key];
            save.GameVars[key]=JsonConvert.SerializeObject(order);
            try{NativeAdventureSave.Write(save);}catch{save.GameVars[key]=prior;throw;}
            transport?.ProjectionsChanged();
            return true;
        }
        catch(Exception error){reason=error.GetBaseException().Message;return false;}
    }
}

internal sealed partial class NativeModes
{
    private const string LoadoutApplied="Aura.Core.Opening.Equipment";
    private void ApplyLoadout(RoleTable? role)
    {
        if(role==null||role.SpecialVarMap.ContainsKey(LoadoutApplied)||role.SpecialVarMap.ContainsKey(OrdinaryDeck)||
            role.SpecialVarMap.ContainsKey(OrdinaryRelics)||!IsRemote&&!ConfirmedWorld)return;
        var selected=World.TakeLoadout(role);
        if(selected==null)return;
        var table=OrdinaryStartCatalog.Read(false);
        string[]? Resolve(StartSlot slot,IReadOnlyList<string>? requested)
        {
            if(requested==null||requested.Count>150)return null;
            var known=table[slot].Select(row=>row.Id).ToHashSet(StringComparer.Ordinal);
            var valid=requested.Where(known.Contains);
            var result=(slot==StartSlot.Relics?valid.Distinct(StringComparer.Ordinal):valid).ToArray();
            return requested.Count>0&&result.Length==0?null:result;
        }
        var cards=Resolve(StartSlot.Deck,selected.Deck)?.Select(id=>new DataConfig(id,DataType.Card)).ToArray();
        var relics=Resolve(StartSlot.Relics,selected.Relics);
        if(cards==null&&relics==null)return;
        string stamp=AtomicFileStore.Key(World.CurrentSave+"/opening/"+role.Id);
        // Late joins reach NormalGame before the host installs inventory observers.
        role.Listen();
        role.SpecialVarMap[LoadoutApplied]=stamp;
        if(cards!=null)
        {
            role.cardList.Clear();
            foreach(var card in cards)role.cardList.Add(card);
        }
        if(relics!=null)
        {
            SetPersonalRelics(role,stamp,relics);
            foreach(var item in role.relicList.Concat(role.WithoutArmedRelicList))
                if(item.Vars.TryGetValue(PendingGrant,out var grant)&&grant==stamp)item.Vars.Remove(PendingGrant);
        }
        if(NetworkServer.active)GameSaveManager.UpdateRoles(role);
        if(NetworkClient.active&&NetworkClient.isConnected&&PlayerManager.Instance!=null)PlayerManager.Instance.CmdSyncRoleTable(role);
    }

    private readonly GameObject?[] randomTiles=new GameObject?[2];
    private readonly GameObject?[] randomPortraits=new GameObject?[2];
    internal void ClearRandomTiles()
    {
        for(int i=0;i<2;i++)
        {
            if(randomTiles[i]!=null)Object.Destroy(randomTiles[i]);
            if(randomPortraits[i]!=null)Object.Destroy(randomPortraits[i]);
            randomTiles[i]=randomPortraits[i]=null;
        }
    }
    private void SpecificChoice(ModHookContext call)
    {
        if(call.Arguments.Length<2||call.Arguments.Length>2&&call.Arguments[2] is false)return;
        int i=call.Arguments[1] as string=="职业选择"?0:1;
        if(World.randomOption?.Selected(i)!=true)return;
        World.randomOption.Set(i,false);
        if(randomPortraits[i]!=null)randomPortraits[i]!.SetActive(false);
        RecheckOwnReady("备战选择已修改。");
    }
    private static void Question(Transform target,float fontSize)
    {
        var text=new GameObject("RandomMark",typeof(RectTransform),typeof(TextMeshProUGUI));
        text.layer=target.gameObject.layer;
        var r=(RectTransform)text.transform;r.SetParent(target,false);
        r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.offsetMin=r.offsetMax=Vector2.zero;
        var caption=text.GetComponent<TextMeshProUGUI>();caption.text="?";caption.raycastTarget=false;
        caption.fontSize=fontSize;caption.alignment=TextAlignmentOptions.Center;caption.color=new Color32(246,224,156,255);
        var font=target.root.GetComponentInChildren<TMP_Text>(true);
        if(font!=null&&font.font!=null)caption.font=font.font;
    }
    private void InstallRandomOptions(GameEntryUI? entry)
    {
        if(entry==null||World.randomOption is not {} option||World.ConfigurationLobby is not {} room||
           !option.Enabled(room)||RoleTable.Instance?.IsStarted==true)
        {ClearRandomTiles();return;}
        var plan=World.Plan(World.HostAccess,room);
        if(!plan.IsSuccess||!World.OrdinaryMode(plan.Value)){ClearRandomTiles();return;}
        World.ResumeRandomSelection();
        for(int n=0;n<2;n++)
        {
            int index=n;
            var page=entry.transform.Find("Window Manager/Windows/"+(n==0?"职业选择":"战备"));
            var template=page?.Find("Content/Middle/View/Content/Prefab") as RectTransform;
            if(template==null)continue;
            if(randomTiles[n]!=null&&randomTiles[n]!.transform.parent==template.parent)continue;
            var source=template.parent.GetComponentsInChildren<ShowCareer>(true).FirstOrDefault(o=>o.transform!=template&&o.gameObject.activeSelf);
            if(source==null)continue;
            var tile=new GameObject("RandomOption",typeof(RectTransform),typeof(Image),typeof(Button));
            randomTiles[n]=tile;tile.layer=template.gameObject.layer;
            var rect=(RectTransform)tile.transform;rect.SetParent(template.parent,false);
            rect.anchorMin=template.anchorMin;rect.anchorMax=template.anchorMax;rect.pivot=template.pivot;rect.sizeDelta=template.sizeDelta;
            rect.SetSiblingIndex(template.GetSiblingIndex()+1);
            var icon=tile.GetComponent<Image>();icon.color=Color.black;icon.preserveAspect=true;
            icon.sprite=source.transform.Find("Image")?.GetComponent<Image>()?.sprite;
            var back=Object.Instantiate(template.Find("Back").gameObject,rect);back.name="Back";back.SetActive(option.Selected(n));
            Question(rect,82);
            var button=tile.GetComponent<Button>();button.targetGraphic=icon;
            button.onClick.AddListener(()=>
            {
                if(World.randomOption!=option||!World.ConfigurationLobby.Equals(room)||!option.Enabled(room))return;
                option.Set(index,true);RecheckOwnReady("备战选择已修改。");
                foreach(Transform sibling in rect.parent)
                    sibling.Find("Back")?.gameObject.SetActive(sibling==rect);
                var portrait=page!.Find("Content/RoleBack")?.GetComponent<Image>()??page.Find("RoleBack")?.GetComponent<Image>();
                if(portrait==null)return;
                if(randomPortraits[index]==null)
                {
                    var mask=new GameObject("RandomPortrait",typeof(RectTransform),typeof(Image));mask.layer=portrait.gameObject.layer;
                    var bounds=(RectTransform)mask.transform;bounds.SetParent(portrait.transform,false);bounds.anchorMin=Vector2.zero;
                    bounds.anchorMax=Vector2.one;bounds.offsetMax=bounds.offsetMin=Vector2.zero;
                    var image=mask.GetComponent<Image>();image.sprite=portrait.sprite;image.color=Color.black;image.raycastTarget=false;
                    Question(bounds,160);randomPortraits[index]=mask;
                }
                randomPortraits[index]!.SetActive(true);
            });
            template.GetComponentInParent<AnimatedLayout>()?.LayoutChildren(0f);
            template.GetComponentInParent<HorizontalScrollSnapController>()?.RefreshLayout();
        }
    }
}
