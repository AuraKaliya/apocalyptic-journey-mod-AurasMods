using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using Aura.Core.GUI;
using Aura.Core.Presentation.Media;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private void DrawPanel(Mounted frame)
    {
        try
        {
            frame.Illustrated=true;
            frame.Panel=new PanelRenderer(this,frame);
            frame.Panel.Bind();
        }
        catch(Exception error)
        {
            Diag.For(log,"gui.panel.unavailable")?.Write(("provider",frame.Instance.Owner.Provider),
                ("view",frame.Definition.Id),("reason",error.GetBaseException()));
            frame.Panel?.Dispose();frame.Panel=null;
            frame.Instance.Root.PanelUnavailable?.Invoke();
            foreach(Transform child in frame.Root.transform)child.gameObject.SetActive(false);
            var button=Node("Close",frame.Root.transform);
            Rect(button,new ViewRect(.21f,.42f,.79f,.58f));
            var face=button.AddComponent<Image>();face.color=new Color32(25,22,47,255);
            var label=Node("Message",button.transform);Stretch(label);
            Text(label,"界面资源暂不可用，点此返回。",frame.Definition.Theme,true);
            var control=button.AddComponent<Button>();control.targetGraphic=face;
            control.onClick.AddListener(()=>Result(views.Input(frame.Instance,"Close")));
        }
    }

    private bool PanelInteractive(Mounted item)=>item.Definition.WindowKind==GuiWindowKind.MapWindow||item.Definition.Mount.Surface==ViewSurface.Map?
        MapInteractive(item.Instance):item.Root==overlayFocus&&overlayOwnsInput&&modal==null&&views.IsCurrent(item.Instance);

    private void PanelKeys()
    {
        if(!overlayOwnsInput||overlayFocus==null||modal!=null)return;
        var top=mounted.Values.FirstOrDefault(m=>m.Root==overlayFocus);
        if(top?.Panel==null||!views.IsCurrent(top.Instance)||!PanelInteractive(top))return;
        top.Panel.ShowFrame();
        if(!modalArmed||backFrame==Time.frameCount||
           Keyboard.current is not {} keys||SelectedObject?.GetComponentInParent<TMP_InputField>()?.isFocused==true)return;
        if(keys.iKey.wasPressedThisFrame&&SelectedObject?.GetComponent<PanelPress>() is {} press&&press.Alternate!=null)
        {press.Alternate();return;}
        string? key=keys.leftArrowKey.wasPressedThisFrame?"PrevMember":keys.rightArrowKey.wasPressedThisFrame?"NextMember":
            keys.qKey.wasPressedThisFrame?"PrevPage":keys.eKey.wasPressedThisFrame?"NextPage":null;
        int delta=keys.homeKey.wasPressedThisFrame?-2:keys.endKey.wasPressedThisFrame?2:
            keys.pageUpKey.wasPressedThisFrame?-1:keys.pageDownKey.wasPressedThisFrame?1:0;
        if(top.Instance.Root.PanelPlayback!=null)
        {
            var pointer=Mouse.current;
            bool moved=pointer!=null&&pointer.delta.ReadValue().sqrMagnitude>0;
            bool active=moved||pointer?.leftButton.isPressed==true||keys.anyKey.wasPressedThisFrame;
            if(active)top.Panel.Activity=Time.unscaledTime;
            if(!Application.isFocused)key="FocusLost";
            else if(keys.spaceKey.wasPressedThisFrame)key="Space";
            else if(keys.hKey.wasPressedThisFrame)key="ToggleControls";
            else if(key==null&&moved)key="Reveal";
            else if(key==null&&!active&&Time.unscaledTime-top.Panel.Activity>2.25f)key="Idle";
        }
        if(key==null&&delta==0)return;
        if(key==null)top.Panel.Surface.ScrollPage(delta);
        else if(top.Instance.Components.TryGetValue(key,out var control)&&control.Enabled)Result(views.Input(top.Instance,key));
    }

    private sealed class PanelRenderer:IDisposable
    {
        private readonly UnityViewHost host;
        private readonly Mounted frame;
        private readonly PanelSheet original;
        private readonly Dictionary<string,Sprite> palette;
        private readonly GuiResourceSet<string,Sprite> icons=new();
        internal readonly PanelSurface Surface;
        internal float Activity=Time.unscaledTime;
        private RawImage? screen;
        private GameObject? hiddenMapTitle;
        private TMP_Text? notice;
        private string stream="";
        internal void ShowFrame()
        {
            var source=frame.Instance;
            if(source.Root.PanelPlayback is not {} playback)
            {
                if(screen!=null){screen.texture=null;screen.gameObject.SetActive(false);}
                if(notice!=null)notice.gameObject.SetActive(false);
                stream="";
                return;
            }
            if(stream!=playback.Id){Activity=Time.unscaledTime;stream=playback.Id;}
            if(screen==null)
            {
                var parent=Surface.transform.Find(source.Root.PlaybackSlot);
                if(parent==null)throw new InvalidOperationException("Missing playback slot.");
                var picture=Node("PlaybackPicture",parent);
                screen=picture.AddComponent<RawImage>();screen.raycastTarget=false;
                var missing=Node("MissingFrame",parent);
                Rect(missing,new ViewRect(.18f,.4f,.82f,.6f));
                Text(missing,"此处没有可还原的战场画面，可拖动进度条或查看回合记录。",frame.Definition.Theme,true);
                notice=missing.GetComponentInChildren<TMP_Text>(true);
            }
            var target=Replay.ReplayService.Display(source.Owner,playback);
            screen.gameObject.SetActive(target!=null);
            if(notice!=null)notice.gameObject.SetActive(target==null);
            if(screen.texture==target)return;
            screen.texture=target;
            if(target==null)return;
            var r=screen.rectTransform;
            r.anchorMin=r.anchorMax=r.pivot=Vector2.one*.5f;
            r.anchoredPosition=Vector2.zero;
            var size=((RectTransform)r.parent).rect.size;
            r.sizeDelta=new Vector2(target.width,target.height)*Mathf.Min(size.x/target.width,size.y/target.height);
        }

        internal PanelRenderer(UnityViewHost host,Mounted frame)
        {
            this.host=host;this.frame=frame;
            original=frame.Instance.Root.Panel!;
            var assets=host.prefabs.Panel(frame.Instance.Owner.Provider.Value,original);
            palette=assets.Palette;
            var font=frame.Map?.GetComponentInChildren<TMP_Text>(true)?.font??
                host.nativeSlots.SettingsPage?.GetComponentInChildren<TMP_Text>(true)?.font??TMP_Settings.defaultFontAsset;
            var panel=Instantiate(assets.Prefab,frame.Root.transform,false);
            Surface=panel.AddComponent<PanelSurface>();
            if(frame.PanelScroll is {} saved&&saved.Bundle==original.Bundle&&saved.Prefab==original.Prefab)
                Surface.ViewportOffsets=saved.Positions;
            frame.PanelScroll=(original.Bundle,original.Prefab,Surface.ViewportOffsets);
            Surface.Initialize(font,b=>ControlFeedback.Mount(b,log:host.log).Refresh(),assets.Placements,
                frame.Definition.Mount.Surface is ViewSurface.Overlay or ViewSurface.Map,ReportPortrait);
            foreach(var scroll in panel.GetComponentsInChildren<ScrollRect>(true))AdaptiveSettingsRow.TrackFocus(scroll);
        }
        internal bool Matches(PanelSheet other)=>Surface!=null&&other.Bundle==original.Bundle&&
            other.Prefab==original.Prefab&&other.Palette==original.Palette;
        void ReportPortrait(string reason)=>Diag.For(host.log,"gui.panel.portrait-unavailable")?.Write(
            ("provider",frame.Instance.Owner.Provider),("bundle",original.Bundle),("reason",reason));
        internal void Bind()
        {
            var source=frame.Instance;
            Sprite? Resource(string key)
            {
                try
                {
                    if(source.Root.PanelArtwork?.TryGetValue(key,out var art)==true)
                        return icons.Get("catalog/"+art.Kind+"/"+art.Definition+"/"+art.UseTableIcon+"/"+art.CreatorResource,
                            _=>host.AcquireArtwork(source.Owner,source.Context.Scope,art));
                    if(key.StartsWith("Icon/ActionIcon/",StringComparison.Ordinal))
                        return NativeMediaSource.Sprite(key)??palette.GetValueOrDefault("Glyph8");
                    if((key.StartsWith("Icon/Card/",StringComparison.Ordinal)&&host.appearances.Resources.AllowsProofImage(key)||
                        key.StartsWith("Icon/Relic/",StringComparison.Ordinal)||key.StartsWith("Icon/Buff/",StringComparison.Ordinal)||
                        key.StartsWith("Icon/Blessing/",StringComparison.Ordinal))&&
                        NativeMediaSource.Canonical(key))
                        return icons.Get(key,host.appearances.Resources.TableSprite);
                    var path=host.CurrentFile(source,key);
                    return path==null?null:icons.Get(path,p=>host.appearances.Resources.Sprite(p));
                }
                catch(Exception e)
                {
                    Diag.For(host.log,"gui.panel.icon-unavailable")?.Write(("provider",source.Owner.Provider),("key",key),("reason",e.GetBaseException()));
                    return null;
                }
            }
            PanelPose Frames(string key)
            {
                try
                {
                    var frames=ResolveFrames(key);
                    if(frames.Frames?.Length>0)return frames;
                }
                catch(Exception e)
                {
                    Diag.For(host.log,"gui.panel.portrait-unavailable")?.Write(("provider",source.Owner.Provider),("key",key),("reason",e.GetBaseException()));
                }
                return palette.TryGetValue("Glyph8",out var fallback)||palette.TryGetValue("TitleCrest",out fallback)?
                    new PanelPose(new[]{fallback}):default;
            }
            PanelPose ResolveFrames(string key)
            {
                if(!source.Root.PanelPortraits!.TryGetValue(key,out var request))return default;
                var view=host.appearances.ResolveAppearance(source.Owner,source.Context.Scope,request);
                if(!view.IsSuccess)return default;
                if(view.Value.Image is string image)
                {
                    PanelPose Still(Sprite sprite)=>request.Use==ResourceUse.FamiliarPortrait?
                        PanelPose.Illustration(image,sprite):new PanelPose(new[]{sprite});
                    if(GameMedia.TryResolveAddress(image,out _,out var name)&&NativeMediaSource.Canonical(name))
                    {
                        if(icons.Get(image,host.appearances.Resources.Sprite) is Sprite native)return Still(native);
                    }
                    else if(Resource(image) is Sprite still)return Still(still);
                }
                foreach(string folder in view.Value.FrameFolders)
                {
                    bool animate=request.Motion==AppearanceMotion.Frames&&folder.EndsWith("/Idle",StringComparison.Ordinal);
                    long revision=host.resourceRevision();
                    Sprite[] Read(string path)=>frame.Portraits.Borrow(host.appearances,path,revision,host.log,still:!animate);
                    if(request.Use==ResourceUse.SpiritPortrait && folder.EndsWith("/Idle",StringComparison.Ordinal))
                    {
                        var pose=PanelPose.Spirit(folder,animate,Read);
                        if(pose.Frames!=null)return pose;
                        ReportPortrait("Missing spirit pose or layer "+folder);
                        continue;
                    }
                    var frames=Read(folder);
                    if(frames.Length>0)return new PanelPose(frames,animated:animate);
                }
                return default;
            }
            icons.Rebind(()=>Surface.Bind(source.Root.Panel!.Parts,name=>palette[name],
                key=>Resource(key)??palette.GetValueOrDefault("Glyph7")??palette.GetValueOrDefault("TitleCrest"),Frames,(button,key)=>
            {
                if(frame.Root==null||!frame.Root.activeInHierarchy||!host.modalArmed||!host.views.IsCurrent(source)||!host.PanelInteractive(frame))return;
                var feedback=button.GetComponent<ControlFeedback>();
                if(feedback!=null&&!feedback.TryActivate())return;
                var result=host.views.Input(source,key);
                if(feedback!=null)feedback.Complete(result.IsSuccess);
                host.Result(result);
            },(key,value)=>
            {
                if(host.modalArmed&&host.views.IsCurrent(source)&&host.PanelInteractive(frame))
                    host.Result(host.views.Input(source,key,value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            },source.Root.PanelPlayback?.Id??"",(key,value)=>{
                if(host.modalArmed&&host.views.IsCurrent(source)&&host.PanelInteractive(frame))
                    host.Result(host.views.Input(source,key,value));
            },key=>key.StartsWith(source.Owner.Provider.Value+"/",StringComparison.Ordinal)?host.CurrentFile(source,key):null,
            key=>{
                if(!host.views.IsCurrent(source))return true;
                if(!host.PanelInteractive(frame))return false;
                host.Result(host.views.Input(source,key));return true;
            },key=>{
                if(host.modalArmed&&host.views.IsCurrent(source)&&host.PanelInteractive(frame))
                    host.Result(host.views.Input(source,key));
            }));
            // Keep the native title as the fallback until the replacement has bound.
            // Its background artwork lives in a separate sibling and remains visible.
            if(source.Root.ReplacesMapTitle&&frame.Map!=null)
            {
                var label=frame.Map.Find("Title/Text");
                if(label!=null&&label.gameObject.activeSelf)
                {
                    hiddenMapTitle=label.gameObject;
                    hiddenMapTitle.SetActive(false);
                }
            }
            else RestoreMapTitle();
            ShowFrame();
        }
        private void RestoreMapTitle()
        {
            if(hiddenMapTitle!=null)hiddenMapTitle.SetActive(true);
            hiddenMapTitle=null;
        }
        public void Dispose()
        {
            RestoreMapTitle();
            if(Surface!=null){Surface.RememberViewports();Surface.ReleasePlayback();}
            icons.Dispose();
        }
    }
}
