using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Michsky.MUIP;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI.Window;
using Object=UnityEngine.Object;

namespace Aura.Core.GUI;

internal sealed class SettingsSessionSignal : MonoBehaviour
{
    internal Action? Hidden;
    internal Action? DeferredRemoval;
    private void OnDisable()=>Hidden?.Invoke();
    private void OnEnable(){var remove=DeferredRemoval;DeferredRemoval=null;remove?.Invoke();}
}

/// <summary>The manager owns switching and animation. Only our visual button owns its click listener.</summary>
internal sealed class NativeSettingsTab : IDisposable
{
    private const string WindowName="Aura.Core.Settings";
    private readonly GuiNavigation navigation;
    private readonly Action<Result<Unit>> submit;
    private readonly Action<string> log;
    private SettingUI? owner;
    private WindowManager? manager;
    private WindowManager.WindowItem? item;
    private NativeSlotButton? button;
    private SettingsSessionSignal? signal;
    private RectTransform? page,detail;
    private bool selected,reopen,reported;
    internal readonly Dictionary<string,float> ScrollPositions=new(StringComparer.Ordinal);
    internal long Session {get;private set;}
    internal Transform? Page=>selected&&page!=null&&page.gameObject.activeInHierarchy?page:null;
    internal Transform? Detail=>Page!=null?detail:null;
    internal NativeSettingsTab(GuiNavigation navigation,Action<Result<Unit>> submit,Action<string> log)
    {this.navigation=navigation;this.submit=submit;this.log=log;}

    internal void Sync(SettingUI? host)
    {
        if(host==null){if(selected)EndSession();return;}
        if(owner!=host||page==null)
        {
            if(!navigation.Available)return;
            Dispose();
            var template=host.KeyButton;
            var windows=host.GetComponentsInChildren<WindowManager>(true).FirstOrDefault(m=>template!=null&&
                m.windows.Any(w=>w.buttonObject==template.gameObject));
            var reference=windows?.windows.FirstOrDefault(w=>w.buttonObject==template.gameObject)?.windowObject;
            if(reference==null||!reference.TryGetComponent<Animator>(out var animation))
            {
                if(!reported)Diag.For(log,"gui.native.unavailable")?.Write(("surface","Settings"),("reason","KeyButton/WindowManager"));
                reported=true;return;
            }
            if(windows!.windows.LastOrDefault()?.windowObject==null)return;
            try
            {
                owner=host;manager=windows;
                var root=new GameObject(WindowName,typeof(RectTransform));root.SetActive(false);root.layer=reference.layer;
                page=(RectTransform)root.transform;page.SetParent(reference.transform.parent,false);
                page.anchorMin=Vector2.zero;page.anchorMax=Vector2.one;page.offsetMin=page.offsetMax=Vector2.zero;
                root.AddComponent<CanvasGroup>();var animator=root.AddComponent<Animator>();
                animator.runtimeAnimatorController=animation.runtimeAnimatorController;animator.updateMode=animation.updateMode;
                var detailSlot=new GameObject("ToolDetail",typeof(RectTransform));detailSlot.layer=root.layer;
                detail=(RectTransform)detailSlot.transform;detail.SetParent(page,false);
                detail.anchorMin=new Vector2(.28f,.022f);detail.anchorMax=new Vector2(.982f,.835f);
                detail.offsetMin=detail.offsetMax=Vector2.zero;
                var source=(RectTransform)template.transform;
                button=NativeSlotButton.Create(source,source.parent,"SettingsTab",navigation.TitleIn(Globals.Language??"zh-CN"),null,true);
                var rect=(RectTransform)button.transform;
                if(source.parent.GetComponent<LayoutGroup>()==null)
                    rect.anchoredPosition=source.anchoredPosition+Vector2.right*((source.rect.width+rect.rect.width)/2+4);
                if(windows!.NeedAnimator&&source.TryGetComponent<Animator>(out var buttonAnimation))
                    button.gameObject.AddComponent<Animator>().runtimeAnimatorController=buttonAnimation.runtimeAnimatorController;
                windows.AddNewItemForEvent(WindowName,root,null);
                item=windows.windows.Last(w=>w.windowObject==root);item.buttonObject=button.gameObject;
                button.onClick.AddListener(()=>{if(owner!=null&&owner.isActiveAndEnabled&&navigation.Available)windows.OpenPanel(WindowName);});
                windows.onWindowChange.AddListener(Switched);
                signal=host.gameObject.AddComponent<SettingsSessionSignal>();signal.Hidden=EndSession;
            }
            catch{Dispose();throw;}
        }
        bool available=navigation.Available;
        if(button!.gameObject.activeSelf!=available)button.gameObject.SetActive(available);
        if(available)button.Caption(navigation.TitleIn(Globals.Language??"zh-CN"));
        bool reset=reopen||!available;reopen=false;
        if(reset&&IsCurrent(manager!.currentWindowIndex))manager.OpenWindowByIndex(0);
        Switched(manager!.currentWindowIndex);
        if(selected)navigation.RebindSelected();
    }
    private bool IsCurrent(int index)=>manager!=null&&index>=0&&index<manager.windows.Count&&manager.windows[index]==item;
    internal Transform? Template(string relative)=>owner!=null?owner.transform.Find("Windows/setting/音画/Content/list/"+relative):null;
    private void Switched(int index)
    {
        bool active=owner!=null&&owner.isActiveAndEnabled&&IsCurrent(index);
        if(active==selected)return;
        selected=active;button?.SetTab(active);
        if(active)submit(navigation.Settings());else navigation.LeaveSettings(false);
    }
    private void EndSession()
    {reopen|=selected;selected=false;Session++;ScrollPositions.Clear();navigation.HideSettings();if(button!=null)button.SetTab(false);}
    public void Dispose()
    {
        if(item!=null)EndSession();
        var oldManager=manager;var oldItem=item;var oldSignal=signal;var oldButton=button;var oldPage=page;
        if(oldSignal!=null)oldSignal.Hidden=null;
        if(oldButton!=null)oldButton.onClick.RemoveAllListeners();
        if(oldManager!=null)oldManager.onWindowChange.RemoveListener(Switched);
        void Remove()
        {
            if(oldManager!=null&&oldItem!=null)
            {
                int index=oldManager.windows.IndexOf(oldItem);
                if(index>=0&&oldManager.currentWindowIndex>=index)oldManager.OpenWindowByIndex(0);
                oldManager.windows.Remove(oldItem);
            }
            if(oldButton!=null){oldButton.gameObject.SetActive(false);Object.Destroy(oldButton.gameObject);}
            if(oldPage!=null){oldPage.gameObject.SetActive(false);Object.Destroy(oldPage.gameObject);}
            if(oldSignal!=null)Object.Destroy(oldSignal);
        }
        if(oldSignal!=null&&oldManager!=null&&oldItem!=null&&!oldManager.gameObject.activeInHierarchy)
            oldSignal.DeferredRemoval=Remove;
        else Remove();
        item=null;manager=null;owner=null;page=detail=null;button=null;signal=null;reopen=false;
    }
}
