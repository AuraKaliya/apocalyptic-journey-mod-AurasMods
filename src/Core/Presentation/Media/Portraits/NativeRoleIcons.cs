using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;
using UnityEngine;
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
        Hook(typeof(Witch.TopStatusItem),"$Rougamo_CareerInit",nameof(BeforeMemberAvatar),nameof(MemberCareerReady));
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
    private static void TopAvatarReady(TopBarUI __instance)=>Guard(h=>h.OfferTopAvatar(__instance));
    private void OfferTopAvatar(TopBarUI bar)
    {
        var role=RoleTable.Instance;
        if(role!=null)ObserveIcon(TopAvatar(bar),role.Career,ResourceUse.Avatar,role.Id);
    }
    private static void BeforeMemberAvatar(Witch.TopStatusItem __instance)=>ForgetIcon(__instance.transform.Find("Avatar"));
    private static void MemberAvatarReady(Witch.TopStatusItem __instance)=>Guard(h=>{
        if(IsOwnRole(__instance.roleTable?.Id))h.OfferTopMember(__instance);
    });
    private static void MemberCareerReady(Witch.TopStatusItem __instance,StatusUIData __0)=>Guard(h=>{
        if(IsOwnRole(__instance.roleTable?.Id)&&IsOwnRole(__0.instanceId))h.OfferTopMember(__instance);
    });
    private void OfferTopMember(Witch.TopStatusItem item)=>ObserveIcon(item.transform.Find("Avatar"),
        RoleTable.Instance?.Career,ResourceUse.Avatar,item.roleTable.Id);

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
