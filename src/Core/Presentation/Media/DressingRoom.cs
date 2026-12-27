using System;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.GUI;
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
    internal IChoiceApi? DrawerChoices;
    internal bool CanDress=>DrawerChoices?.HasPendingInput!=true&&(DrawerEnabled?.Invoke()??true);
    private sealed partial class Api
    {
        public Result<string> InheritedOutfit(ScopeRef scope,string subject)
        {
            var guard=actor.CheckRead(scope);
            if(!guard.IsSuccess)return Result<string>.Failure(guard.Error);
            if(!actor.HasLocalPlayer||!Subject(subject)||subject=="*")
                return Fail<string>(CoreErrorCode.InvalidInput,"请选择要试穿的角色。");
            return world.InheritedOutfit(scope,subject) is {} id?Result<string>.Success(id):
                Fail<string>(CoreErrorCode.SourceUnavailable,"无法读取继承的皮肤。");
        }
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
    internal string? InheritedOutfit(ScopeRef scope,string subject)
    {
        var inherited=Choices(scope,PresentationSlot.RoleSkin,subject,null,skipLocal:true);
        return inherited.IsSuccess?inherited.Value.Effective??OriginalCardStyle:null;
    }

    internal Outfit TryOn(ScopeRef scope,CharacterAppearance request,PresentationOption? preview)
    {
        if(preview==null)return ResolveOutfit(scope,request);
        if(preview.Id==OriginalCardStyle)return new Outfit(this,scope,request,Array.Empty<Asset>());
        var allowed=OptionsFor(scope,PresentationSlot.RoleSkin,request.Subject,preview.Id,true,true,out _);
        var asset=allowed.Any(x=>x.MatchesSource(preview))
            ?Resolve(PresentationSlot.RoleSkin,preview.Id,preview.Resource,3,scope,request.Subject):null;
        return asset?.IsSuccess==true?new Outfit(this,scope,request,new[]{asset.Value}):ResolveOutfit(scope,request);
    }
    internal Result<Unit> Wear(ScopeRef scope,PresentationChoices before,string? option)
    {
        if(!scope.Equals(NativeScope())||!CanDress)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"请重新选择角色。");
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
    private bool drawerAllowed;
    private bool DrawerVisibilityChanged()
    {
        if(dressing==null&&!bound.Values.Any(b=>b.CareerDetail))return false;
        return drawerAllowed!=media.CanDress;
    }
    internal void UpdateDrawers()
    {
        drawerAllowed=media.CanDress;
        var active=bound.Values.FirstOrDefault(x=>x.CareerDetail&&x.Node&&x.Node.gameObject.activeInHierarchy);
        var trial=dressing?.Trial!=null?dressing:null;
        if(dressing!=null)DetachDrawer(dressing);
        if(trial!=null&&trial.Node&&trial.Node.gameObject.activeInHierarchy&&scopes.IsLive(trial.Scope))Apply(trial);
        if(active!=null)AttachDrawer(active);
    }
    private void DetachDrawer(Binding b)
    {
        if(dressing!=b)return;
        if(drawer){drawer!.SetActive(false);Object.Destroy(drawer);}
        dressing=null;drawer=null;
        if(b.Trial!=null)SetTrial(b,null);
    }
    private void SetTrial(Binding detail,PresentationOption? option)
    {
        detail.Trial=option;
        // Only the preview actor next to RoleBack belongs to this local dressing room.
        if(!detail.Node||!detail.Node.parent)return;
        var node=detail.Node.parent.Find("Content/RoleParent/Role");
        if(!node||!bound.TryGetValue((node.GetInstanceID(),PresentationSlot.RoleSkin),out var actor)||
            !actor.Role||actor.Subject!=detail.Subject||!actor.Scope.Equals(detail.Scope)||
            !ReferenceEquals(actor.Definition,detail.Definition))return;
        actor.Trial=option;
        if(!node.gameObject.activeInHierarchy){Release(actor,true);return;}
        if(current==this&&scopes.IsLive(actor.Scope)&&owner.HasLocalPlayer&&profile==owner.LocalPlayer.Id)Apply(actor);
    }
    private void AttachDrawer(Binding b)
    {
        if(dressing!=null)DetachDrawer(dressing);
        drawerAllowed=media.CanDress;
        if(!b.Node||!b.Node.parent||!drawerAllowed||!owner.HasLocalPlayer||
            !media.PersonalSlotEnabled(b.Scope,PresentationSlot.RoleSkin))return;
        var read=media.Bind(owner).GetPresentationChoices(b.Scope,PresentationSlot.RoleSkin,b.Subject);
        if(!read.IsSuccess)return;
        var before=read.Value;
        var options=before.Options.Where(x=>x.Available).ToArray();
        if(options.Length==0||options.Length<2&&before.Selection==null)return;
        var user=owner.LocalPlayer;
        if(b.Node.parent is not RectTransform page||page.Find("Content/Top/Name")?.GetComponent<TMP_Text>() is not {} name)return;
        dressing=b;
        var root=SceneSurface.Child(page,"Aura.Outfit");
        drawer=root.gameObject;
        drawer.AddComponent<LayoutElement>().ignoreLayout=true;
        root.anchorMin=Vector2.zero;root.anchorMax=Vector2.one;root.offsetMin=root.offsetMax=Vector2.zero;
        bool Live()=>dressing==b&&drawer==root.gameObject&&b.Node&&b.Node.gameObject.activeInHierarchy&&b.Node.parent==page&&
            owner.HasLocalPlayer&&owner.LocalPlayer.Equals(user)&&scopes.IsLive(b.Scope)&&media.CanDress&&
            b.Node.TryGetComponent<CareerDetailVisibility>(out var watch)&&ReferenceEquals(watch.Career,b.Definition);
        int current=Math.Max(0,Array.FindIndex(options,o=>o.Id==(before.Effective??VisualScope.Original)));
        int index=current;
        bool reset=false;
        var view=drawer.AddComponent<CareerWardrobe>();
        void Draw(string error="")
        {
            if(!Live())return;
            string status=reset?"恢复默认":b.Trial==null?"使用中":"试穿中";
            view.Show(SceneSheet.Dressing(options[index].Title,error.Length==0?$"{status}  ·  {index+1} / {options.Length}":error,
                !before.Inherited&&before.Selection!=null&&!reset,b.Trial!=null&&(reset||before.Inherited||options[index].Id!=before.Selection),
                canManage:media.ManageSkin!=null));
        }
        void Act(string key)
        {
            if(!Live())return;
            switch(key)
            {
                case "Open": Draw();return;
                case "Manage":case "Cancel":case "Close":
                    bool changed=b.Trial!=null;
                    reset=false;index=current;if(changed)SetTrial(b,null);view.Hide();
                    if(changed)Apply(b);
                    if(key=="Manage"&&Live())media.ManageSkin?.Invoke(b.Subject);
                    return;
                case "Apply":
                    if(b.Trial==null)return;
                    var answer=media.Wear(b.Scope,before,reset?null:options[index].Id);
                    if(!answer.IsSuccess){Draw(answer.Error.Message);return;}
                    if(Live()){DetachDrawer(b);Apply(b);AttachDrawer(b);}
                    return;
                case "Prev":case "Next":
                    reset=false;index=(index+(key=="Next"?1:-1)+options.Length)%options.Length;break;
                case "Reset":
                    var inherited=media.InheritedOutfit(b.Scope,b.Subject);
                    int next=Array.FindIndex(options,o=>o.Id==inherited);
                    if(next<0){Draw("默认外观已变化，请重新选择角色");return;}
                    reset=true;index=next;break;
                default:return;
            }
            SetTrial(b,options[index]);Apply(b);Draw();
        }
        view.Bind(name,!before.Inherited&&before.Selection!=null,Act);
    }
}
