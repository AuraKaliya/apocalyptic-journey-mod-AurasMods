using System;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    internal Func<bool>? DrawerEnabled;
    internal Action<string>? ManageSkin;
    private sealed partial class Api
    {
        public Result<IDisposable> RegisterDressingRoom(Func<bool> enabled,Action<string> manage)
        {
            var guard=actor.CheckControl();if(!guard.IsSuccess)return Result<IDisposable>.Failure(guard.Error);
            if(world.ManageSkin!=null||enabled==null||manage==null)return Fail<IDisposable>(CoreErrorCode.Conflict,"备战换装入口已登记。");
            world.DrawerEnabled=enabled;world.ManageSkin=manage;
            void Close()
            {
                if(world.ManageSkin!=manage)return;
                world.ManageSkin=null;world.DrawerEnabled=null;world.signals?.UpdateDrawers();
            }
            actor.OnClose(Close);world.signals?.UpdateDrawers();
            return Result<IDisposable>.Success(new ReleaseAction(Close));
        }
    }
    internal Outfit TryOn(ScopeRef scope,CharacterAppearance request,PresentationOption? preview)
    {
        if(preview==null)return ResolveOutfit(scope,request);
        if(preview.Id==OriginalCardStyle)return new Outfit(this,request,Array.Empty<Asset>());
        var allowed=OptionsFor(scope,PresentationSlot.RoleSkin,request.Subject,preview.Id,true,true,out _);
        var asset=allowed.Any(x=>x.Available&&x.Id==preview.Id&&x.Version==preview.Version&&x.Sha256==preview.Sha256&&x.Resource==preview.Resource)
            ?Resolve(PresentationSlot.RoleSkin,preview.Id,preview.Resource,3,scope,request.Subject):null;
        return asset?.IsSuccess==true?new Outfit(this,request,new[]{asset.Value}):ResolveOutfit(scope,request);
    }
    internal Result<Unit> Wear(ScopeRef scope,PresentationChoices before,string? option)
    {
        if(!scope.Equals(NativeScope())||DrawerEnabled?.Invoke()!=true)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"请重新选择角色。");
        var api=operations.Bind(owner);
        var start=api.BeginOperation(new OperationRequest(scope,Guid.NewGuid().ToString("N"),owner.LocalPlayer,"Core.ChangeOutfit"));
        if(!start.IsSuccess)return Result<Unit>.Failure(start.Error);
        var tx=start.Value.Transaction!;
        var staged=Bind(owner).SetPreference(tx,before,option);
        if(!staged.IsSuccess){api.Cancel(tx,CancelReason.Requested);return Result<Unit>.Failure(staged.Error);}
        var done=api.Commit(tx);
        return !done.IsSuccess?Result<Unit>.Failure(done.Error):done.Value.Status==OperationStatus.Committed?Ok():
            Result<Unit>.Failure(CoreErrorCode.Conflict,done.Value.Reason);
    }
}

internal sealed partial class NativeMediaSignals
{
    private Binding? dressing;
    private GameObject? drawer;
    internal void UpdateDrawers()
    {
        var active=bound.Values.FirstOrDefault(x=>x.CareerDetail&&x.Node&&x.Node.gameObject.activeInHierarchy);
        if(dressing!=null)DetachDrawer(dressing);
        if(active!=null)AttachDrawer(active);
    }
    private void DetachDrawer(Binding b)
    {
        if(dressing!=b)return;
        if(drawer){drawer!.SetActive(false);Object.Destroy(drawer);}
        dressing=null;drawer=null;
        b.Trial=null;
    }
    private void AttachDrawer(Binding b)
    {
        if(dressing!=null)DetachDrawer(dressing);
        if(!b.Node||!b.Node.parent||media.DrawerEnabled?.Invoke()!=true||!owner.HasLocalPlayer||
            !media.PersonalSlotEnabled(b.Scope,PresentationSlot.RoleSkin))return;
        var read=media.Bind(owner).GetPresentationChoices(b.Scope,PresentationSlot.RoleSkin,b.Subject);
        if(!read.IsSuccess)return;
        var before=read.Value;
        var options=before.Options.Where(x=>x.Available).ToArray();
        if(options.Length==0||options.Length<2&&before.Selection==null)return;
        var user=owner.LocalPlayer;
        var page=b.Node.parent;
        var template=page.GetComponentInChildren<TMP_Text>(true);
        if(!template)return;
        dressing=b;
        int index=Math.Max(0,Array.FindIndex(options,o=>o.Id==before.Effective));
        bool reset=false;
        bool Live()=>dressing==b&&b.Node&&b.Node.gameObject.activeInHierarchy&&b.Node.parent==page&&
            owner.HasLocalPlayer&&owner.LocalPlayer.Equals(user)&&scopes.IsLive(b.Scope)&&media.DrawerEnabled?.Invoke()==true&&
            b.Node.TryGetComponent<CareerDetailVisibility>(out var watch)&&ReferenceEquals(watch.Career,b.Definition);
        void Draw(bool expanded,string error="")
        {
            if(drawer){drawer!.SetActive(false);Object.Destroy(drawer);}
            drawer=null;
            if(!Live())return;
            void Select(int step)
            {
                reset=false;index=(index+step+options.Length)%options.Length;b.Trial=options[index];Apply(b);Draw(true);
            }
            void Cancel()
            {
                reset=false;index=Math.Max(0,Array.FindIndex(options,o=>o.Id==before.Effective));
                b.Trial=null;Apply(b);Draw(false);
            }
            void Commit()
            {
                var answer=media.Wear(b.Scope,before,reset?null:options[index].Id);
                if(!answer.IsSuccess){Draw(true,answer.Error.Message);return;}
                if(!Live())return;
                DetachDrawer(b);Apply(b);AttachDrawer(b);
            }
            var root=new GameObject("Aura.Outfit",typeof(RectTransform),typeof(LayoutElement));
            drawer=root;root.GetComponent<LayoutElement>().ignoreLayout=true;root.transform.SetParent(page,false);
            static void Place(RectTransform r,float x,float y,float w,float h)
            {
                r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(w,h);
            }
            Place((RectTransform)root.transform,expanded?36:64,expanded?171:110,expanded?420:211,expanded?432:68);
            var border=root.AddComponent<Image>();border.color=new Color32(181,151,95,255);
            var plate=new GameObject("Panel",typeof(RectTransform),typeof(Image));plate.transform.SetParent(root.transform,false);
            Place((RectTransform)plate.transform,2,2,expanded?416:207,expanded?428:64);
            plate.GetComponent<Image>().color=new Color32(10,8,34,253);
            void Cell(string label,float x,float y,float w,float h,Action? action=null,bool primary=false)
            {
                var box=new GameObject(label,typeof(RectTransform));box.transform.SetParent(plate.transform,false);
                Place((RectTransform)box.transform,x,y,w,h);
                if(action!=null)
                {
                    var image=box.AddComponent<Image>();image.color=primary?new Color32(89,69,60,255):new Color32(37,32,65,255);
                    var button=box.AddComponent<Button>();button.targetGraphic=image;
                    button.onClick.AddListener(()=>{if(Live()&&drawer==root)action();});
                }
                var title=new GameObject("Text",typeof(RectTransform));title.transform.SetParent(box.transform,false);
                Place((RectTransform)title.transform,3,0,w-6,h);
                var text=title.AddComponent<TextMeshProUGUI>();text.font=template.font;text.text=label;text.richText=false;text.raycastTarget=false;
                text.enableAutoSizing=true;text.fontSizeMin=16;text.fontSizeMax=25;text.alignment=TextAlignmentOptions.Center;
                text.color=primary?new Color32(255,222,152,255):new Color32(246,238,219,255);
            }
            if(!expanded){Cell("◇   角色皮肤",0,0,207,64,()=>Draw(true),true);return;}
            Cell("◇    角色皮肤",18,12,242,62,null,true);Cell("×",338,12,56,54,Cancel);
            var portrait=new GameObject("Preview",typeof(RectTransform));
            portrait.transform.SetParent(plate.transform,false);Place((RectTransform)portrait.transform,20,84,120,101);
            var pick=options[index];
            if(pick.Id==VisualScope.Original)
            {
                var art=portrait.AddComponent<Image>();art.sprite=b.Node.GetComponent<Image>()?.sprite;
                art.preserveAspect=true;art.raycastTarget=false;art.enabled=art.sprite!=null;
            }
            else try
            {
                portrait.AddComponent<VisualPoseView>().Bind(media,b.Scope,new VisualPose(PresentationSlot.RoleSkin,b.Subject,pick));
            }
            catch(Exception ex){portrait.SetActive(false);Diag.For(log,"presentation.drawer")?.Write(("reason",ex.GetBaseException().Message));}
            Cell(pick.Title,150,84,225,49,null,true);
            Cell((reset?"恢复默认":pick.Id==before.Effective?"使用中":"试穿中")+"   ·   "+(index+1)+" / "+options.Length,146,130,232,44);
            Cell("‹",22,179,58,56,()=>Select(-1));Cell("›",336,179,58,56,()=>Select(1));
            Cell(error.Length>0?error:b.Definition.data.Localize("Name"),82,177,252,66);
            Cell("恢复默认",22,286,178,55,()=>{index=Math.Max(0,Array.FindIndex(options,o=>o.Id==VisualScope.Original));reset=true;b.Trial=options[index];Apply(b);Draw(true);});
            Cell("管理皮肤",215,286,178,55,()=>{Cancel();media.ManageSkin?.Invoke(b.Subject);});
            Cell("取消",22,355,178,55,Cancel);Cell("应用",215,355,178,55,Commit,true);
        }
        Draw(false);
    }
}
