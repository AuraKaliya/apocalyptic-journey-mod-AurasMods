using System;
using System.Collections.Generic;
using System.Linq;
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
            foreach(Transform child in frame.Root.transform)child.gameObject.SetActive(false);
            var button=Node("Close",frame.Root.transform);
            Rect(button,new ViewRect(.21f,.42f,.79f,.58f));
            var face=button.AddComponent<Image>();face.color=new Color32(25,22,47,255);
            var label=Node("Message",button.transform);Stretch(label);
            Text(label,"界面资源暂不可用，点此返回地图。",frame.Definition.Theme,true);
            var control=button.AddComponent<Button>();control.targetGraphic=face;
            control.onClick.AddListener(()=>Result(views.Input(frame.Instance,"Close")));
        }
    }

    private void PanelKeys()
    {
        if(!overlayOwnsInput||overlayFocus==null||modal!=null||!modalArmed||backFrame==Time.frameCount||
           Keyboard.current is not {} keys||SelectedObject?.GetComponentInParent<TMP_InputField>()?.isFocused==true)return;
        string? key=keys.leftArrowKey.wasPressedThisFrame?"PrevMember":keys.rightArrowKey.wasPressedThisFrame?"NextMember":
            keys.qKey.wasPressedThisFrame?"PrevPage":keys.eKey.wasPressedThisFrame?"NextPage":null;
        int delta=keys.homeKey.wasPressedThisFrame?-2:keys.endKey.wasPressedThisFrame?2:
            keys.pageUpKey.wasPressedThisFrame?-1:keys.pageDownKey.wasPressedThisFrame?1:0;
        if(key==null&&delta==0)return;
        var top=mounted.Values.FirstOrDefault(m=>m.Root==overlayFocus);
        if(top?.Panel==null||!views.IsCurrent(top.Instance)||!MapInteractive(top.Instance))return;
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

        internal PanelRenderer(UnityViewHost host,Mounted frame)
        {
            this.host=host;this.frame=frame;
            original=frame.Instance.Root.Panel!;
            var assets=host.prefabs.Panel(frame.Instance.Owner.Provider.Value,original);
            palette=assets.Palette;
            var font=frame.Map?.GetComponentInChildren<TMP_Text>(true)?.font??TMP_Settings.defaultFontAsset;
            var panel=Instantiate(assets.Prefab,frame.Root.transform,false);
            Surface=panel.AddComponent<PanelSurface>();
            Surface.Initialize(font,b=>ControlFeedback.Mount(b,log:host.log).Refresh(),assets.Placements);
            foreach(var scroll in panel.GetComponentsInChildren<ScrollRect>(true))AdaptiveSettingsRow.TrackFocus(scroll);
        }
        internal bool Matches(PanelSheet other)=>Surface!=null&&other.Bundle==original.Bundle&&
            other.Prefab==original.Prefab&&other.Palette==original.Palette;
        internal void Bind()
        {
            var source=frame.Instance;
            Sprite? Resource(string key)
            {
                try
                {
                    if(key.StartsWith("Icon/ActionIcon/",StringComparison.Ordinal))
                        return NativeMediaSource.Sprite(key)??palette.GetValueOrDefault("Glyph8");
                    var path=host.CurrentFile(source,key);
                    return path==null?null:icons.Get(path,p=>host.appearances.Resources.Sprite(p));
                }
                catch(Exception e)
                {
                    Diag.For(host.log,"gui.panel.icon-unavailable")?.Write(("provider",source.Owner.Provider),("key",key),("reason",e.GetBaseException()));
                    return null;
                }
            }
            Sprite[] Frames(string key)
            {
                try
                {
                    var frames=ResolveFrames(key);
                    if(frames.Length>0)return frames;
                }
                catch(Exception e)
                {
                    Diag.For(host.log,"gui.panel.portrait-unavailable")?.Write(("provider",source.Owner.Provider),("key",key),("reason",e.GetBaseException()));
                }
                return palette.TryGetValue("Glyph8",out var fallback)?new[]{fallback}:Array.Empty<Sprite>();
            }
            Sprite[] ResolveFrames(string key)
            {
                if(!source.Root.PanelPortraits!.TryGetValue(key,out var request))return Array.Empty<Sprite>();
                var view=host.appearances.ResolveAppearance(source.Owner,source.Context.Scope,request);
                if(!view.IsSuccess)return Array.Empty<Sprite>();
                if(view.Value.Image is string image&&Resource(image) is Sprite still)return new[]{still};
                foreach(string folder in view.Value.FrameFolders)
                {
                    bool animate=request.Motion==AppearanceMotion.Frames&&folder.EndsWith("/Idle",StringComparison.Ordinal);
                    var frames=frame.Portraits.Borrow(host.appearances,folder,host.resourceRevision(),host.log,still:!animate);
                    if(frames.Length>0)return animate?frames:new[]{frames[0]};
                }
                return Array.Empty<Sprite>();
            }
            icons.Rebind(()=>Surface.Bind(source.Root.Panel!.Parts,name=>palette[name],
                key=>Resource(key)??palette.GetValueOrDefault("Glyph7"),Frames,(button,key)=>
            {
                if(frame.Root==null||!frame.Root.activeInHierarchy||!host.modalArmed||!host.views.IsCurrent(source)||!host.MapInteractive(source))return;
                var feedback=button.GetComponent<ControlFeedback>();
                if(feedback!=null&&!feedback.TryActivate())return;
                var result=host.views.Input(source,key);
                if(feedback!=null)feedback.Complete(result.IsSuccess);
                host.Result(result);
            }));
        }
        public void Dispose()=>icons.Dispose();
    }
}
