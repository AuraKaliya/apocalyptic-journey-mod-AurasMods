using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.GUI;
using Aura.Core.GUI;
using Aura.Core.Presentation.Media;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private Mounted? settingsDirectory,settingsDetail;
    private readonly GuiResourceSet<Widget,Sprite> settingsIcons=new();
    private ResourceLease<Sprite>? OpenSettingsIcon(string name)
    {
        if(name.Length==0)return null;
        try{return appearances.Resources.EmbeddedSprite(name);}
        catch(Exception error)
        {
            Diag.For(log,"gui.settings.icon-unavailable")?.Write(("icon",name),("reason",error.GetBaseException()));
            return null;
        }
    }
    private const string CategoryIconPrefix="settings.category/";
    private void AddSettingsIcon(GameObject parent,string key,Widget? widget,Image? slot=null)
    {
        if(widget==null)return;
        var icon=slot?.gameObject??Node("Icon",parent.transform);
        Rect(icon,new ViewRect(0,.5f,0,.5f,9,-12,33,12));
        if(key.Contains("/"))
        {
            icon.SetActive(true);
            if(slot!=null)slot.enabled=false;
            var artwork=Node("Artwork",icon.transform);
            Stretch(artwork);
            BindMedia(artwork,widget,key,ComponentKind.Image);
            return;
        }
        var sprite=settingsIcons.Replace(widget,OpenSettingsIcon(key));
        if(sprite==null)return;
        icon.SetActive(true);
        var graphic=slot??icon.AddComponent<Image>();graphic.sprite=sprite;graphic.preserveAspect=true;graphic.raycastTarget=false;
        graphic.color=new Color(.87f,.78f,.59f);
    }
    private static bool IsSettingsRow(ViewComponent node)=>node.Kind==ComponentKind.Row&&
        node.Resource is "settings.row" or "settings.resource" or "tool.actions" or "tool.header";
    private static void SizeSettingsCell(GameObject cell,ViewComponent data,int index)
    {
        if(!cell.activeSelf)return;
        var size=cell.GetComponent<LayoutElement>()??cell.AddComponent<LayoutElement>();
        size.layoutPriority=3;
        if(data.Resource=="tool.restore")
        {
            size.flexibleWidth=0;size.minWidth=size.preferredWidth=40;
            size.minHeight=size.preferredHeight=40;
            return;
        }
        if(data.Resource=="gui.stepper")
        {
            size.flexibleWidth=0;
            size.minWidth=size.preferredWidth=data.Children.Count==4?324:216;
            return;
        }
        size.minWidth=index==0?0:data.ActionRole==GuiActionRole.Switch?108:80;
        size.preferredWidth=size.minWidth;
        size.flexibleWidth=index==0?3:1;
        DetailLayout.AlignField(size,index,data.Resource=="settings.segments");
    }
    private void ReleaseSettingsIcons()=>settingsIcons.Dispose();
    private void SetSettingsFocus()
    {
        var active=mounted.Values.FirstOrDefault(m=>m.Definition.Mount.Surface==ViewSurface.SettingsPage&&m.Root!=null&&m.Root.activeInHierarchy);
        bool entering=!ReferenceEquals(active,settingsDirectory);
        settingsDirectory=active;
        settingsDetail=mounted.Values.FirstOrDefault(m=>m.Definition.Mount.Surface==ViewSurface.SettingsDetail&&m.Root!=null&&m.Root.activeInHierarchy);
        if(active==null||modal!=null||overlayOwnsInput)return;
        var current=SelectedObject;
        if(!entering&&current!=null&&current.activeInHierarchy&&current.GetComponentInParent<Selectable>() is {} live&&live.IsInteractable())return;
        var nestedFocus=settingsDetail?.Root.GetComponentsInChildren<Selectable>().FirstOrDefault(c=>c.IsInteractable());
        var back=NativeBack();
        if(!entering && nestedFocus!=null){nestedFocus.Select();return;}
        if(!entering && back is {} target&&target.Window.Widgets.TryGetValue(target.Key,out var link))
        {EventSystem.current?.SetSelectedGameObject(link.Object);return;}
        var category=active.Widgets.Values.FirstOrDefault(w=>IsCategory(w.Data)&&w.Data.Fraction>0);
        var first=category?.Object??active.Root.GetComponentInChildren<Selectable>()?.gameObject;
        if(first!=null)EventSystem.current?.SetSelectedGameObject(first);
    }
    private static bool IsCategory(ViewComponent node)=>node.Kind==ComponentKind.Button&&
        (node.Resource=="settings.category"||node.Resource.StartsWith("settings.category/",StringComparison.Ordinal));
    private void BindSearch(Widget widget,TMP_InputField input,GameObject viewport,ViewTheme theme,CommonControls.Parts? parts)
    {
        if(parts==null||common.Theme==null)AddSettingsIcon(input.gameObject,"search",widget,parts?.Icon);
        var hint=parts?.Hint?.gameObject??Node("Placeholder",viewport.transform);
        Stretch(hint);Text(hint,widget.Data.AccessibleName,theme,false);
        input.placeholder=hint.GetComponent<TMP_Text>();
        input.placeholder.color=new Color(.72f,.68f,.72f);
        hint.GetComponent<TMP_Text>().fontSize=24;
        var clear=parts?.Clear;
        var button=clear?.Root.gameObject??Node("Clear",input.transform);
        Rect(button,new ViewRect(1,.5f,1,.5f,-46,-21,-4,21));
        var caption=clear?.Label.gameObject??Node("Label",button.transform);Stretch(caption);
        Text(caption,"×",theme,true);
        var text=caption.GetComponent<TMP_Text>();text.fontSize=28;text.margin=Vector4.zero;
        var hit=clear?.Background??button.AddComponent<Image>();hit.color=Color.clear;
        if(clear!=null)common.Theme?.Bind(hit,ControlFace.Clear);
        var action=button.AddComponent<BoundButton>();action.targetGraphic=hit.GetComponent<CommonSkin>()!=null?hit:text;action.Generation=()=>widget.Binding.Context.Generation;
        FocusTint(action);
        var feedback=ControlFeedback.Mount(action,clear?.Focus,log:log);
        feedback.Refresh();
        var search=input.gameObject.AddComponent<PendingSearch>();
        search.Submit=value=>
        {
            if(!Live(widget)||!widget.Data.Enabled)return false;
            if(widget.Data.Text!=value)Result(views.Input(widget.Binding,widget.Data.Key,value));
            return true;
        };
        void ShowClear(string value)
        {
            bool show=value.Length!=0&&widget.Data.Enabled;
            if(button.activeSelf!=show)navigationRoot=null;
            action.interactable=widget.Data.Enabled;
            button.SetActive(show);
        }
        widget.SearchState=ShowClear;
        ShowClear(input.text);
        input.onValueChanged.AddListener(value=>{ShowClear(value);search.Queue(value);});
        action.onClick.AddListener(()=>
        {
            if(!Live(widget)||!widget.Data.Enabled||!feedback.TryActivate())return;
            search.Cancel();
            input.SetTextWithoutNotify("");
            ShowClear("");
            if(widget.Data.Text.Length!=0)Result(views.Input(widget.Binding,widget.Data.Key,""));
            if(input!=null&&input.isActiveAndEnabled){input.Select();input.ActivateInputField();}
        });
    }
    private void BindConfirmedInput(Widget widget,TMP_InputField input,GameObject viewport,ViewTheme theme)
    {
        var accept=common.Create(CommonBindings.TextButton.Asset,input.transform,t=>new CommonBindings.TextButton(t));
        var reset=common.Create(CommonBindings.TextButton.Asset,input.transform,t=>new CommonBindings.TextButton(t));
        var apply=accept?.Root.gameObject??Node("Confirm",input.transform);
        var cancel=reset?.Root.gameObject??Node("Cancel",input.transform);
        var step=input.transform.parent.GetComponent<DetailStepper>();
        bool narrow=widget.Data.Placement is {W:<120};
        void SetEditing(bool editing)
        {
            if(!input||!apply||!cancel)return;
            // The field keeps its width but its neighbours change. Refresh explicit
            // navigation on entry and exit, not on every character typed.
            if(apply.activeSelf!=editing||cancel.activeSelf!=editing)navigationRoot=null;
            apply.SetActive(editing);cancel.SetActive(editing);
            if(narrow)
            {
                DetailStepper.AnchorDraft((RectTransform)apply.transform,true);
                DetailStepper.AnchorDraft((RectTransform)cancel.transform,false);
                ((RectTransform)apply.transform).anchoredPosition=new Vector2(-26,0);
                ((RectTransform)cancel.transform).anchoredPosition=new Vector2(26,0);
                if(editing)input.transform.SetAsLastSibling();
            }
            else if(step!=null)
            {
                step.Edit((RectTransform)input.transform,(RectTransform)viewport.transform,editing);
                input.GetComponent<StepLimitDisplay>()?.Edit(editing);
            }
            else ((RectTransform)viewport.transform).offsetMax=new Vector2(editing?-84:-9,0);
        }
        widget.EndDraft=()=>SetEditing(false);
        var draft=widget.Draft=new DraftInput(widget.Data.Text);
        void Reset(){input.SetTextWithoutNotify(widget.Data.Text);SetEditing(false);}
        void Submit(string value)
        {
            if(input.wasCanceled||!Live(widget)||!widget.Data.Enabled)return;
            if(value!=widget.Data.Text)
            {
                var result=views.Input(widget.Binding,widget.Data.Key,value);Result(result);
                if(!result.IsSuccess){Reset();return;}
                draft.Accept(value);
            }
            SetEditing(false);
        }
        void SmallButton(GameObject obj,CommonBindings.TextButton? slot,int right,string caption,Action click)
        {
            if(step!=null)DetailStepper.AnchorDraft((RectTransform)obj.transform,obj==apply);
            else Rect(obj,new ViewRect(1,0,1,1,right-40,2,right,-2));
            var graphic=slot?.Background??obj.AddComponent<Image>();
            if(step!=null&&slot!=null&&common.Theme!=null)
                common.Theme.Bind(graphic,obj==apply?ControlFace.AcceptEdit:ControlFace.CancelEdit);
            else ButtonSurface(graphic,obj==apply,false,slot?.Focus);
            var button=obj.AddComponent<BoundButton>();button.targetGraphic=graphic;
            button.Generation=()=>widget.Binding.Context.Generation;
            FocusTint(button);
            var label=slot?.Label.gameObject??Node("Label",obj.transform);
            Stretch(label);Text(label,caption,theme,true);
            label.GetComponent<TMP_Text>().margin=Vector4.zero;
            var feedback=ControlFeedback.Mount(button,slot?.Focus,slot?.Selection,slot?.Busy,log);
            feedback.Refresh();
            button.onClick.AddListener(()=>{if(Live(widget)&&widget.Data.Enabled&&feedback.TryActivate())click();});
        }
        SmallButton(apply,accept,-42,"✓",()=>Submit(input.text));SmallButton(cancel,reset,-1,"×",Reset);
        input.onValueChanged.AddListener(value=>SetEditing(value!=widget.Data.Text));
        input.onSubmit.AddListener(Submit);
        input.onEndEdit.AddListener(_=>{if(input.wasCanceled)Reset();});
        SetEditing(false);
    }
    private bool NativeFieldFocused()=>settingsDirectory?.Root!=null&&nativeSlots.SettingsPage!=null&&
        SelectedObject?.GetComponentInParent<TMP_InputField>() is {isFocused:true} field&&
        field.transform.IsChildOf(nativeSlots.SettingsPage);
    private (Mounted Window,string Key)? NativeBack()
    {
        if(nativeSlots.SettingsPage==null)return null;
        (Mounted,string)? Target(Mounted? window)
        {
            if(window==null||!views.IsCurrent(window.Instance))return null;
            var root=window.Instance.Root;
            string? key=window.Instance.OpenField?.Children[0].Key??(root.Kind==ComponentKind.SettingsColumns&&root.Resource.Length!=0?root.Resource:root.DetailBackKey??window.Definition.BackKey);
            return key!=null&&window.Instance.Components.TryGetValue(key,out var button)&&(button.Kind==ComponentKind.Button||button.Kind==ComponentKind.Search&&button.Text.Length>0)&&button.Enabled&&!button.Waiting?(window,key):null;
        }
        return Target(settingsDetail)??Target(settingsDirectory);
    }
    private void SettingsSearchShortcut()
    {
        if(Keyboard.current?.slashKey.wasPressedThisFrame!=true||choiceMenu!=null||modal!=null||overlayOwnsInput||NativeFieldFocused()||
           nativeSlots.SettingsPage==null||settingsDirectory==null)return;
        var field=settingsDirectory.Widgets.Values.FirstOrDefault(w=>w.Data.Kind==ComponentKind.Search)?.Object.GetComponent<TMP_InputField>();
        if(field!=null&&field.isActiveAndEnabled){field.Select();field.ActivateInputField();}
    }
}

/// <summary>Restore only after Unity has laid out the rows. The scroll identity and target are independent of their display text.</summary>
internal sealed class SettingsListPosition : MonoBehaviour
{
    private ScrollRect scroll=null!;
    private NativeSettingsTab? session;
    private long generation;
    private string key="",target="";
    private float restore;
    internal Func<bool>? CanFocus;
    internal void Bind(NativeSettingsTab? host,ScrollRect list,string identity)
    {
        session=host;scroll=list;key=identity;
        if(host==null){restore=1;return;}
        generation=host.Session;
        restore=host.ScrollPositions.TryGetValue(key,out var saved)?saved:1;
        scroll.onValueChanged.AddListener(_=>{
            if(!enabled&&generation==host.Session&&gameObject.activeInHierarchy)
                host.ScrollPositions[key]=scroll.verticalNormalizedPosition;
        });
    }
    internal void Locate(string value)
    {
        if(!enabled)restore=scroll.verticalNormalizedPosition;
        target=value;enabled=true;
    }
    private void LateUpdate()
    {
        if(session!=null&&generation!=session.Session||scroll.content==null){enabled=false;return;}
        Canvas.ForceUpdateCanvases();
        scroll.verticalNormalizedPosition=restore;
        if(target.Length!=0)
        {
            RectTransform? row=null;
            Selectable? exact=null;
            // Actions can live in a grid tile, a table row or an expanded card. Never
            // move an inner list on behalf of the outer list.
            foreach(var child in scroll.content.GetComponentsInChildren<RectTransform>())
            {
                if(child==scroll.content||child.name!=target||child.GetComponentInParent<ScrollRect>()!=scroll)continue;
                row=child;
                exact=child.GetComponent<Selectable>();
                break;
            }
            if(row==null&&scroll.GetComponentInParent<DetailLayout>() is {} frame)
                exact=frame.GetComponentsInChildren<Selectable>().FirstOrDefault(c=>c.name==target&&
                    !c.GetComponentInParent<ScrollRect>()&&c.IsInteractable());
            if(row!=null)
            {
                var viewport=scroll.viewport;
                float height=scroll.content.rect.height-viewport.rect.height;
                var center=viewport.InverseTransformPoint(row.TransformPoint(row.rect.center));
                if(height>0&&(center.y-row.rect.height*.5f<viewport.rect.yMin||center.y+row.rect.height*.5f>viewport.rect.yMax))
                    scroll.verticalNormalizedPosition=Mathf.Clamp01(restore+(center.y-viewport.rect.center.y)/height);
            }
            if(row!=null||exact!=null)
            {
                var control=exact!=null&&exact.IsInteractable()?exact:row?.GetComponentsInChildren<Selectable>().FirstOrDefault(c=>c.IsInteractable());
                // A result list may scroll back to the current item after ×. Keep editing in the live field.
                var selected=EventSystem.current?.currentSelectedGameObject;
                bool editing=selected!=null&&selected.activeInHierarchy&&selected.TryGetComponent<TMP_InputField>(out var input)&&input.IsInteractable();
                if(!editing&&control!=null&&CanFocus?.Invoke()==true)EventSystem.current?.SetSelectedGameObject(control.gameObject);
            }
        }
        enabled=false;
        if(session!=null)session.ScrollPositions[key]=scroll.verticalNormalizedPosition;
    }
}
