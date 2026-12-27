using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private void InstallRoleIcons()
    {
        Hook(typeof(ShowCareer),"$Rougamo_Init",nameof(BeforeChoiceIcon),nameof(ChoiceIconReady));
        Hook(typeof(ShowCareer),"$Rougamo_InitRandom",nameof(BeforeChoiceIcon),null);
        Hook(typeof(TopBarUI),"$Rougamo_ChangeCareer",nameof(BeforeTopAvatar),nameof(TopAvatarReady));
        Hook(typeof(TopBarUI),"$Rougamo_CreateConnectPlayerStatus",nameof(BeforeTopAvatar),nameof(TopAvatarReady));
        Hook(typeof(Witch.TopStatusItem),"$Rougamo_ShowCareer",nameof(BeforeMemberAvatar),nameof(MemberAvatarReady));
        Hook(typeof(Witch.TopStatusItem),"$Rougamo_CareerInit",nameof(BeforeMemberCareer),nameof(MemberCareerReady));
    }

    private static bool IsOwnRole(string? id)=>!string.IsNullOrEmpty(id)&&id==RoleTable.Instance?.Id;
    private static void BeforeChoiceIcon(ShowCareer __instance)=>ForgetIcon(__instance.transform.Find("Image"));
    private static void ChoiceIconReady(ShowCareer __instance)=>Guard(h=>h.OfferChoiceIcon(__instance));
    private void OfferChoiceIcon(ShowCareer item)
    {
        if(item!=null&&item.belong=="职业选择"&&!item.IsRandom)
            ObserveIcon(item.transform.Find("Image"),item.dataConfig,ResourceUse.ChoiceIcon);
    }

    private static Transform? TopAvatar(TopBarUI bar)=>bar.ConnectMode?
        bar.mainStatus!=null?bar.mainStatus.transform.Find("Avatar"):null:bar.transform.Find("Content/PlayerStatus/Avatar");
    private static void BeforeTopAvatar(TopBarUI __instance)=>ForgetIcon(TopAvatar(__instance));
    private static void TopAvatarReady(TopBarUI __instance)=>Guard(h=>{
        h.OfferTopAvatar(__instance);
        if(h.battle.HasValue&&__instance.ConnectMode&&__instance.IdToStatusItem!=null)
            foreach(var item in __instance.IdToStatusItem.Values)
                if(item!=null&&!IsOwnRole(item.roleTable?.Id))h.OfferTopMember(item);
    });
    private void OfferTopAvatar(TopBarUI bar)
    {
        var role=RoleTable.Instance;
        if(role==null)return;
        var target=TopAvatar(bar);
        if(target!=null&&battle is {} scope&&!bound.ContainsKey((target.GetInstanceID(),PresentationSlot.RoleSkin))&&
            Combat.Careers.CareerScriptBridge.Current?.DisplayedForm(scope,role.Id) is {} shown)
            WriteAvatar(target,shown);
        ObserveIcon(target,role.Career,ResourceUse.Avatar,role.Id);
    }

    // ResetId/ResetAnimator do not re-run StatusBarUI.Init. Rebind both captions
    // to the live career so selection and language changes use the same name.
    internal static void FormChanged(StatusManager body,DataConfig career,bool borrowed,bool projection=false)=>Guard(h=>{
        h.RefreshBindings(MediaRefresh.Roles);
        if(body==null)return;
        if(!projection)Guard(active=>active.ShowFormIdle(body));
        if(body.statusBarObj!=null&&body.statusBarObj.GetComponent<StatusBarUI>() is {} bar&&bar.nameObj!=null)
        {
            string Caption()
            {
                if(body==null)return "";
                string name=career.data.Localize("Name");
                if(string.IsNullOrWhiteSpace(name))name=body.Name;
                if(projection||GameEntryUI.playerCount<=1)return name;
                var player=StatusBarUI.GetDisplayName(body);
                return FormCaption(player,name,body.Name,borrowed);
            }
            foreach(string path in new[]{"Selected/Name","UnSelected/Name"})
                bar.nameObj.transform.Find(path)?.GetComponent<TMP_Text>()?.SetLocalizedText(Caption);
        }
        if(projection||UIManager.Instance?.GetUI<TopBarUI>("TopBarUI") is not {} top)return;
        bool local=IsOwnRole(body.InstanceId);
        Transform? target=local?TopAvatar(top):top.ConnectMode&&top.IdToStatusItem!=null&&
            top.IdToStatusItem.TryGetValue(body.InstanceId,out var item)&&item!=null&&item.roleTable?.Id==body.InstanceId?
            item.transform.Find("Avatar"):null;
        if(target==null)return;
        if(local)ForgetIcon(target);
        WriteAvatar(target,career);
        if(local)h.ObserveIcon(target,career,ResourceUse.Avatar,body.InstanceId);
    });
    private static void WriteAvatar(Transform? target,DataConfig career)
    {
        if(target!=null&&target.TryGetComponent<Image>(out var image)&&career.data.TryGetValue("Avatar",out var avatar)&&
            !string.IsNullOrWhiteSpace(avatar)&&ResourceLoader.Load<Sprite>(avatar) is {} sprite)image.sprite=sprite;
    }
    internal static string FormCaption(string player,string name,string cached,bool borrowed)=>
        string.IsNullOrWhiteSpace(player)||player==cached||player==name?name:borrowed?player+" · "+name:player;
    private static void BeforeMemberAvatar(Witch.TopStatusItem __instance)=>ForgetIcon(__instance.transform.Find("Avatar"));
    internal static bool SameAvatarMember(string? bound,string? incoming)=>
        string.IsNullOrEmpty(bound)||string.IsNullOrEmpty(incoming)||bound==incoming;
    private static bool BeforeMemberCareer(Witch.TopStatusItem __instance,StatusUIData __0)
    {
        if(__instance==null||!SameAvatarMember(__instance.roleTable?.Id,__0.instanceId))return false;
        BeforeMemberAvatar(__instance);
        return true;
    }
    private static void MemberAvatarReady(Witch.TopStatusItem __instance)=>Guard(h=>h.OfferTopMember(__instance));
    private static void MemberCareerReady(Witch.TopStatusItem __instance,StatusUIData __0)=>Guard(h=>{
        if(__instance!=null&&__instance.roleTable?.Id==__0.instanceId)h.OfferTopMember(__instance);
    });
    private void OfferTopMember(Witch.TopStatusItem item)
    {
        if(item.roleTable?.Id is not {} id)return;
        var target=item.transform.Find("Avatar");
        // A backpack query overwrites this image from the persistent career.
        if(battle is {} scope&&Combat.Careers.CareerScriptBridge.Current?.DisplayedForm(scope,id) is {} shown)
            WriteAvatar(target,shown);
        if(IsOwnRole(id))ObserveIcon(target,RoleTable.Instance?.Career,ResourceUse.Avatar,id);
    }

    private void DiscoverRoleIcons(GameEntryUI? entry)
    {
        if(entry!=null&&entry.showCareers!=null)
            foreach(var item in entry.showCareers)OfferChoiceIcon(item);
        var bar=UIManager.Instance?.GetUI<TopBarUI>("TopBarUI");
        if(bar!=null)OfferTopAvatar(bar);
    }

    // Pooled controls can become visible again without a second Init.
    private void ObserveIcon(Transform? target,DataConfig? career,ResourceUse use,string? member=null)
    {
        if(target==null||career==null)return;
        if(!target.TryGetComponent<RoleIconVisibility>(out var watch))watch=target.gameObject.AddComponent<RoleIconVisibility>();
        watch.Use=use;
        watch.Member=member;
        watch.Career=career;
        OfferRoleSkin(target,null,career,use);
    }
    private static void ForgetIcon(Transform? target)=>Guard(h=>{
        if(target==null)return;
        if(target.TryGetComponent<RoleIconVisibility>(out var watch))watch.Career=null;
        h.BeforeVisual(target,PresentationSlot.RoleSkin);
    });
    internal static void IconVisible(RoleIconVisibility watch)=>Guard(h=>{
        if(watch.Use==ResourceUse.Avatar&&!IsOwnRole(watch.Member))return;
        h.OfferRoleSkin(watch.transform,null,watch.Career,watch.Use);
    });
    internal static void IconHidden(Transform target)=>Guard(h=>h.BeforeVisual(target,PresentationSlot.RoleSkin));
}

internal sealed class RoleIconVisibility : MonoBehaviour
{
    internal ResourceUse Use;
    internal DataConfig? Career;
    internal string? Member;
    private void OnEnable(){if(Career!=null)NativeMediaSignals.IconVisible(this);}
    private void OnDisable()=>NativeMediaSignals.IconHidden(transform);
}
