using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    internal bool IsConnectedRoom=>network.CurrentMembership.Connected;
    private readonly Dictionary<PresentationSlot,string> personalSwitches = new();
    private readonly Dictionary<PresentationSlot,string> syncPolicies = new();
    private static readonly string[] ShareSyncChoices = { "Local", "Shareable", "FollowDeclaration" };
    private static readonly string[] LocalSyncChoices = { "Local" };

    private void RegisterAudioSwitches()
    {
        var rows = new[] {
            (PresentationSlot.RoleSkin,"使用个人角色动作皮肤"),
            (PresentationSlot.CardFrame,"使用个人卡牌视觉"),
            (PresentationSlot.BattleMusic,"使用个人战斗背景音乐"),
            (PresentationSlot.CardSound,"播放个人出牌音效"),
            (PresentationSlot.Voice,"播放个人角色语音"),
            (PresentationSlot.SkillScene,"启用角色 CG"),
            (PresentationSlot.MealScene,"播放角色美餐 CG"),
            (PresentationSlot.LowHealthScene,"播放角色低血量 CG"),
            (PresentationSlot.CardScene,"播放出牌 CG") };
        foreach (var row in rows)
        {
            var result=preferences.RegisterSetting(new SettingSpec("Media."+row.Item1+".Enabled",row.Item2,SettingValueKind.Boolean,"true"));
            if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
            personalSwitches.Add(row.Item1,result.Value);
        }

        var skill=preferences.RegisterSetting(new SettingSpec("Media.SkillScene.Trigger","播放角色技能 CG",SettingValueKind.Boolean,"true"));
        if(!skill.IsSuccess)throw new InvalidOperationException(skill.Error.Message);
        skillTrigger=skill.Value;
        var reduced=preferences.RegisterSetting(new SettingSpec("Media.SkillScene.ReducedMotion","减弱技能 CG 动效",SettingValueKind.Boolean,"false"));
        if(!reduced.IsSuccess)throw new InvalidOperationException(reduced.Error.Message);
        reducedSkillMotion=reduced.Value;
        var syncRows = new[] {
            (PresentationSlot.RoleSkin,"角色皮肤联机同步策略",PresentationSlotSyncPolicy.Shareable,ShareSyncChoices),
            (PresentationSlot.CardFrame,"卡牌视觉联机同步策略",PresentationSlotSyncPolicy.Local,LocalSyncChoices),
            (PresentationSlot.BattleMusic,"战斗背景音乐联机同步策略",PresentationSlotSyncPolicy.Local,LocalSyncChoices),
            (PresentationSlot.CardSound,"出牌音效联机同步策略",PresentationSlotSyncPolicy.Local,ShareSyncChoices),
            (PresentationSlot.Voice,"角色语音联机同步策略",PresentationSlotSyncPolicy.FollowDeclaration,ShareSyncChoices),
            (PresentationSlot.SkillScene,"技能 CG 联机同步策略（角色 CG 总控）",PresentationSlotSyncPolicy.Shareable,ShareSyncChoices),
            (PresentationSlot.MealScene,"美餐 CG 联机同步策略",PresentationSlotSyncPolicy.Shareable,ShareSyncChoices),
            (PresentationSlot.LowHealthScene,"低血量 CG 联机同步策略",PresentationSlotSyncPolicy.Shareable,ShareSyncChoices),
            (PresentationSlot.CardScene,"出牌 CG 联机同步策略",PresentationSlotSyncPolicy.FollowDeclaration,ShareSyncChoices) };
        foreach (var row in syncRows)
        {
            var result=preferences.RegisterSetting(new SettingSpec("Media."+row.Item1+".Sync",row.Item2,SettingValueKind.Text,
                JsonConvert.SerializeObject(row.Item3.ToString()),choices:row.Item4));
            if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
            syncPolicies.Add(row.Item1,result.Value);
        }
    }

    private string skillTrigger="",reducedSkillMotion="";
    private bool ReducedSkillMotion(ScopeRef scope)=>
        preferences.GetEffectiveSetting(reducedSkillMotion,scope) is {IsSuccess:true} field&&field.Value.EffectiveJson=="true";
    private string FirstResource(PresentationDefinition spec,ScopeRef scope)=>
        spec.ReducedMotionResource is {} soft&&ReducedSkillMotion(scope)?soft:spec.Resource;
    private bool SkillTriggerEnabled(ScopeRef scope)
    {
        var setting=preferences.GetEffectiveSetting(skillTrigger,scope);
        return setting.IsSuccess&&setting.Value.EffectiveJson=="true";
    }

    private bool IsSwitchEnabled(ScopeRef scope,PresentationSlot slot)
    {
        if(!personalSwitches.TryGetValue(slot,out string key))return true;
        var prefs=preferences.GetEffectiveSetting(key,scope);
        return prefs.IsSuccess && prefs.Value.EffectiveJson!="false";
    }

    internal bool PersonalSlotEnabled(ScopeRef scope,PresentationSlot slot) => slot switch
    {
        PresentationSlot.RouteStory => false,
        PresentationSlot.CardFrame or PresentationSlot.CardMaterial or PresentationSlot.CardArtwork =>
            IsSwitchEnabled(scope,PresentationSlot.CardFrame),
        PresentationSlot.SkillScene => IsSwitchEnabled(scope,PresentationSlot.SkillScene)&&SkillTriggerEnabled(scope),
        PresentationSlot.MealScene =>
            IsSwitchEnabled(scope,PresentationSlot.SkillScene) && IsSwitchEnabled(scope,PresentationSlot.MealScene),
        PresentationSlot.LowHealthScene =>
            IsSwitchEnabled(scope,PresentationSlot.SkillScene) && IsSwitchEnabled(scope,PresentationSlot.LowHealthScene),
        _ => IsSwitchEnabled(scope,slot)
    };

    private static PresentationSlot CanonicalSyncSlot(PresentationSlot slot) => slot switch
    {
        PresentationSlot.CardFrame or PresentationSlot.CardMaterial or PresentationSlot.CardArtwork => PresentationSlot.CardFrame,
        _ => slot
    };

    private static bool IsFixedLocalSyncSlot(PresentationSlot slot) => slot is not (
        PresentationSlot.RoleSkin or PresentationSlot.SkillScene or PresentationSlot.MealScene or
        PresentationSlot.LowHealthScene or PresentationSlot.CardSound or PresentationSlot.Voice or PresentationSlot.CardScene);

    private PresentationSlotSyncPolicy ReadSyncSetting(string key,ScopeRef scope,out SettingSource source)
    {
        var prefs=preferences.GetEffectiveSetting(key,scope);
        if(!prefs.IsSuccess||prefs.Value.EffectiveJson==null)
        {source=SettingSource.Unavailable;return PresentationSlotSyncPolicy.Local;}
        source=prefs.Value.Source;
        try
        {
            string? value=(string?)JToken.Parse(prefs.Value.EffectiveJson);
            return Enum.TryParse<PresentationSlotSyncPolicy>(value,out var policy)&&Enum.IsDefined(typeof(PresentationSlotSyncPolicy),policy)
                ?policy:PresentationSlotSyncPolicy.Local;
        }
        catch(JsonException){return PresentationSlotSyncPolicy.Local;}
    }

    internal PresentationSlotSyncPolicy ResolveSlotSyncPolicy(ScopeRef scope,PresentationSlot slot,out SettingSource source,out string syncKey)
    {
        var canonical=CanonicalSyncSlot(slot);
        syncKey=syncPolicies.TryGetValue(canonical,out var found)?found:"";
        source=SettingSource.ProviderDefault;
        if(IsFixedLocalSyncSlot(canonical)||syncKey.Length==0)return PresentationSlotSyncPolicy.Local;
        if(canonical is PresentationSlot.MealScene or PresentationSlot.LowHealthScene &&
            syncPolicies.TryGetValue(PresentationSlot.SkillScene,out var masterKey))
        {
            var master=ReadSyncSetting(masterKey,scope,out var masterSource);
            if(master==PresentationSlotSyncPolicy.Local){source=masterSource;return PresentationSlotSyncPolicy.Local;}
        }
        return ReadSyncSetting(syncKey,scope,out source);
    }

    internal bool CanShareOption(ScopeRef scope,PresentationSlot slot,string? optionId,bool allowWildcardWhenNull=false)
    {
        if(!PersonalSlotEnabled(scope,slot)||IsFixedLocalSyncSlot(slot))return false;
        var mode=ResolveSlotSyncPolicy(scope,slot,out var source,out _);
        if(mode==PresentationSlotSyncPolicy.Local)return false;
        if(optionId==null)return allowWildcardWhenNull;
        if(optionId=="native"||optionId==OriginalCardStyle||optionId.StartsWith(Workshop.PersonalPictureStore.Prefix,StringComparison.Ordinal))return false;
        var declPolicy=definitions.TryGetValue(optionId,out var decl)?decl.Spec.SyncPolicy:PresentationSyncPolicy.Inherit;
        // A local costume has no room representation, even with an explicit share override.
        if(decl?.Spec.LocalCostume==true)return false;
        return mode switch
        {
            PresentationSlotSyncPolicy.FollowDeclaration => declPolicy==PresentationSyncPolicy.Shareable,
            PresentationSlotSyncPolicy.Shareable => source is SettingSource.PlayerOverride or SettingSource.DefaultOverride
                || declPolicy!=PresentationSyncPolicy.Local,
            _ => false
        };
    }
}
