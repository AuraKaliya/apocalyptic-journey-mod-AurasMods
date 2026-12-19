using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private sealed class IconSite
    {
        internal UnityEngine.Component Target=null!;
        internal GameObject Owner=null!;
        internal string Subject="",Lease="",Showing="";
        internal PresentationSlot Slot;
        internal ScopeRef Scope;
        internal Func<bool> Original=null!;
        internal Func<bool>? Ready;
        internal Func<Sprite?> Read=null!;
        internal Action<Sprite> Write=null!;
        internal Sprite Native=null!;
        internal Sprite? Last;
        internal Sprite[]? Frames;
        internal long Revision=-1;
        internal bool Contested;
        internal float Start,Interval;
    }
    private readonly Dictionary<int,IconSite> icons=new();
    private readonly List<KeyValuePair<int,IconSite>> visibleIcons=new();
    private readonly Dictionary<(ScopeRef Scope,PresentationSlot Slot,string Subject),MediaService.Asset[]> iconOptions=new();
    private static readonly FieldInfo? lastBlessing=AccessTools.Field(typeof(DictionaryUI),"NowBless");
    private long iconRevision,iconResourceRevision=-1;
    private bool iconScan=true;

    private void InstallIconFrames()
    {
        Hook(typeof(BlessItem),"$Rougamo_Init",null,nameof(BlessIcon));
        Hook(typeof(BlessItem),"$Rougamo_BindDictionaryDescription",null,nameof(BlessDetailIcon));
        InstallEnemyPortraitRead();
        ModHookRegistry.AddAfter("DictionaryUI.MoveItem",DictionaryPage);
        Hook(typeof(StatusUI),"$Rougamo_ShowBless",null,nameof(StatusBlessIcons));
        InstallBuffFrames();InstallChoiceFrames();
    }

    private static void BlessIcon(BlessItem __instance,DataConfig __0)=>Guard(h=>h.BindBlessItem(__instance,__0));
    private void BindBlessItem(BlessItem item,DataConfig data)
    {
        if(item==null||data?.Type!=DataType.Bless||item.ItemType!="Bless"||item.itemIcon==null)return;
        foreach(string state in new[]{"Normal","Highlighted","Pressed"})
            BindIcon(item.transform.Find(state+"/Icon/Icon"),item.gameObject,data,PresentationSlot.BlessingIcon,item.itemIcon,
                ()=>item!=null&&ReferenceEquals(item.dataConfig,data)&&item.ItemType=="Bless");
    }
    private static void BlessDetailIcon(BlessItem __instance,Transform __0)=>Guard(h=>
    {
        if(__0==null)return;
        var target=__0.Find("Icon/Icon")?.GetComponent<Image>();if(target==null)return;
        h.DropIcon(target.GetInstanceID());
        if(__instance==null||__instance.ItemType!="Bless"||__instance.itemIcon==null||__instance.dataConfig?.Type!=DataType.Bless)return;
        var data=__instance.dataConfig;var page=__0.GetComponentInParent<DictionaryUI>();
        if(page==null)return;
        h.BindIcon(target.transform,__0.gameObject,data,PresentationSlot.BlessingIcon,__instance.itemIcon,
            ()=>page!=null&&__instance!=null&&ReferenceEquals(lastBlessing?.GetValue(page),__instance)&&ReferenceEquals(__instance.dataConfig,data));
    });
    // Init runs for the entire dictionary in UnShowList. MoveItem is the native
    // projection of the selected page, including search and filter changes.
    private static void DictionaryPage(ModHookContext context)
    {
        if(context.Target is DictionaryUI page&&page!=null&&context.Arguments is {Length:>1}&&
            context.Arguments[1] is Transform list&&list!=null)
        {
            if(list==page.EnemyList)Guard(h=>h.BindEnemyPage(list));
            else if(list==page.CardList)Guard(h=>h.BindCardPage(list));
        }
    }
    private void BindEnemyPage(Transform list)
    {
        foreach(var item in list.GetComponentsInChildren<EnemyItem>(true))
            if(item!=null&&item.gameObject.activeSelf&&item.dataConfig!=null)BindEnemyItem(item,item.dataConfig);
    }
    private void BindEnemyItem(EnemyItem item,DataConfig data)
    {
        if(item==null||data==null||item.itemIcon==null||!data.data.TryGetValue("Id",out var id)||
           !media.HasPresentation(PresentationSlot.EnemyDictionaryIcon,id))return;
        var visibleParent=item.transform.parent;
        BindIcon(item.transform.Find("Rect/Rect/Role"),item.gameObject,data,PresentationSlot.EnemyDictionaryIcon,item.itemIcon,
            ()=>item!=null&&item.transform.parent==visibleParent&&ReferenceEquals(item.dataConfig,data));
    }
    private static void StatusBlessIcons(StatusUI __instance)=>Guard(h=>h.BindStatusBlessings(__instance));
    private void BindStatusBlessings(StatusUI page)
    {
        if(page==null||page.BlessParent==null)return;
        foreach(var item in page.BlessParent.GetComponentsInChildren<ItemNonDrag>(false))
        {
            var data=item.dataConfig;if(data?.Type!=DataType.Bless||item.itemIcon==null)continue;
            BindIcon(item.transform.Find("Icon/Icon"),item.gameObject,data,PresentationSlot.BlessingIcon,item.itemIcon,
                ()=>page!=null&&item!=null&&item.transform.IsChildOf(page.BlessParent)&&ReferenceEquals(item.dataConfig,data));
        }
    }
    private void BindIcon(Transform? path,GameObject ownerObject,DataConfig data,PresentationSlot slot,Sprite native,Func<bool> original)
    {
        if(path==null||path.GetComponent<Image>() is not Image image||!data.data.TryGetValue("Id",out var subject))return;
        AddIcon(image,ownerObject,subject,slot,native,original,()=>image.sprite,s=>image.sprite=s);
    }
    private void AddIcon(UnityEngine.Component target,GameObject ownerObject,string subject,PresentationSlot slot,Sprite native,Func<bool> original,Func<Sprite?> read,Action<Sprite> write,Func<bool>? ready=null)
    {
        if(!owner.HasLocalPlayer||native==null||string.IsNullOrWhiteSpace(subject)||!media.HasPresentation(slot,subject))return;
        int key=target.GetInstanceID();DropIcon(key);
        icons[key]=new IconSite{Target=target,Owner=ownerObject,Subject=subject,Slot=slot,Native=native,Scope=media.NativeScope(),Original=original,Ready=ready,Read=read,Write=write};
    }
    private void DropIcon(int key)
    {
        if(icons.TryGetValue(key,out var binding)){icons.Remove(key);ResetIcon(binding);}
    }
    private void ReleaseIcons(ScopeRef? scope)
    {
        if(!scope.HasValue||scope.Value.Kind==ScopeKind.Battle)CancelBuffReview();
        media.ForgetSelections();
        foreach(var p in icons.Where(p=>!scope.HasValue||p.Value.Scope.Equals(scope.Value)).ToArray())DropIcon(p.Key);
        foreach(var k in iconOptions.Keys.Where(k=>!scope.HasValue||k.Scope.Equals(scope.Value)).ToArray())iconOptions.Remove(k);
        if(!scope.HasValue){choiceFrames=null;iconScan=true;}
    }
    private void ResetIcon(IconSite b)
    {
        if(b.Target!=null&&b.Native!=null&&b.Last!=null&&b.Read()==b.Last)b.Write(b.Native);
        b.Last=null;b.Frames=null;b.Showing="";b.Revision=-1;
        string lease=b.Lease;b.Lease="";if(lease.Length!=0)player.Stop(lease);
    }
    private bool IconAlive(IconSite b)=>owner.HasLocalPlayer&&profile==owner.LocalPlayer.Id&&scopes.IsLive(b.Scope)&&b.Target!=null&&b.Owner!=null&&b.Original();
    private void DrawIcons()
    {
        long resources=media.SceneryResourceRevision;
        if(resources!=iconResourceRevision){iconResourceRevision=resources;InvalidateIconOptions();}
        if(!owner.HasLocalPlayer||profile!=owner.LocalPlayer.Id){if(icons.Count!=0)ReleaseIcons(null);return;}
        if(iconScan){iconScan=false;DiscoverOpenIcons();}
        if(icons.Count==0)return;
        visibleIcons.Clear();
        foreach(var entry in icons)visibleIcons.Add(entry);
        foreach(var pair in visibleIcons)
        {
            try
            {
                var b=pair.Value;
                if(!icons.TryGetValue(pair.Key,out var binding)||binding!=b)continue;
                if(!IconAlive(b)){DropIcon(pair.Key);continue;}
                if(b.Slot==PresentationSlot.BuffIcon&&b.Scope.Kind!=ScopeKind.Battle)
                {
                    var active=scopes.OfKind(ScopeKind.Battle);if(active.Count!=1)continue;
                    b.Scope=active[0];
                }
                if(!b.Owner.activeInHierarchy||!b.Target.gameObject.activeInHierarchy||b.Ready?.Invoke()==false)
                {if(b.Lease.Length!=0)ResetIcon(b);continue;}
                if(b.Revision!=iconRevision){ResetIcon(b);b.Contested=false;b.Revision=iconRevision;PrepareIcon(b);}
                if(b.Contested||b.Frames==null)continue;
                var visible=b.Read();
                if(visible!=b.Native&&(b.Last==null||visible!=b.Last))
                {b.Contested=true;ResetIcon(b);b.Revision=iconRevision;continue;}
                int index=b.Interval<=0?0:(int)(Math.Floor((Time.unscaledTime-b.Start)/b.Interval)%b.Frames.Length);
                var sprite=b.Frames[Math.Max(0,index)];if(visible!=sprite)b.Write(sprite);b.Last=sprite;
                if(b.Showing.Length>0){media.Actual(b.Scope,b.Slot,b.Subject,b.Showing);b.Showing="";}
            }
            catch(Exception e){DropIcon(pair.Key);Diag.For(log, "presentation.icon-unavailable")?.Write(("reason", e.GetType().Name));}
        }
        visibleIcons.Clear();
    }
    private void PrepareIcon(IconSite b)
    {
        var key=(b.Scope,b.Slot,b.Subject);
        if(!iconOptions.TryGetValue(key,out var options))iconOptions[key]=options=media.PersonalAssets(b.Scope,b.Slot,b.Subject);
        if(options.Length==0)return;
        long revision=iconRevision,resources=iconResourceRevision;
        bool Live(string lease)=>lease==b.Lease&&revision==iconRevision&&resources==media.SceneryResourceRevision&&
            IconAlive(b)&&b.Owner.activeInHierarchy&&b.Target.gameObject.activeInHierarchy&&b.Ready?.Invoke()!=false;
        void Try(int index)
        {
            if(index>=options.Length){media.Actual(b.Scope,b.Slot,b.Subject,"原生图标");return;}
            var option=options[index];var plan=media.IconFrames(b.Scope,b.Slot,option);
            if(!plan.IsSuccess){Try(index+1);return;}
            var frames=plan.Value;string lease=b.Lease="native-icons/"+(++serial);
            void Load(int pos)
            {
                if(!Live(lease))return;
                if(pos==frames.Length)
                {
                    b.Frames=Array.ConvertAll(frames,f=>player.SpriteFor(f)!);b.Interval=media.IconMotion(b.Scope)?media.IconInterval(option):0;
                    b.Start=Time.unscaledTime;b.Showing=option.Id+" · "+option.Version;return;
                }
                player.Probe(frames[pos],lease,ok=>
                {
                    if(!Live(lease)){if(b.Lease==lease)b.Revision=-1;return;}
                    if(ok&&player.SpriteFor(frames[pos])!=null){Load(pos+1);return;}
                    b.Lease="";player.Stop(lease);Try(index+1);
                });
            }
            Load(0);
        }
        Try(0);
    }
    private void InvalidateIconOptions(){CancelBuffReview();media.ForgetSelections();iconRevision++;iconOptions.Clear();iconScan=true;}
    private void DiscoverOpenIcons()
    {
        foreach(var item in UnityEngine.Object.FindObjectsByType<BlessItem>(FindObjectsSortMode.None))if(item.dataConfig!=null)BindBlessItem(item,item.dataConfig);
        foreach(var status in UnityEngine.Object.FindObjectsByType<StatusUI>(FindObjectsSortMode.None))BindStatusBlessings(status);
        DiscoverOpenBuffIcons();
        var page=UIManager.Instance?.GetUI<DictionaryUI>("DictionaryUI");
        if(page!=null&&page.isActiveAndEnabled)
        {
            if(page.EnemyList!=null)BindEnemyPage(page.EnemyList);
            if(page.CardList!=null)BindCardPage(page.CardList);
            var pane=page.transform.Find("Content/Window Manager/Windows/祝福/Content/Des");
            if(lastBlessing?.GetValue(page) is BlessItem currentItem&&pane!=null)BlessDetailIcon(currentItem,pane);
        }
    }
}
