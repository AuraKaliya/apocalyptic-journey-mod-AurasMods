using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Content.Catalog;
using Data.Save;

namespace Aura.Core.Companions;

/// <summary>Native FightScript and InitScript entry points. Only an issued original can open a seat.</summary>
public static class EntryCardScript
{
    internal static CompanionProjectionService? Current;
    public static void Blessing(object value)
    {
        if(value is ScriptExecutor executor)Current?.ListenForEntry(executor);
    }
    public static void Initialize(object value)
    {
        if(value is ScriptExecutor executor)Current?.InitializeEntry(executor);
    }
}

internal sealed partial class CompanionProjectionService
{
    private DataConfig? initializingTemplate;

    private static bool Held(RoleTable? role,string id)=>
        role?.blessingConfigs?.Any(row=>AdventureInventory.Id(row)==id)==true;

    private static bool HasOpeningBlessing(string player,string id)
    {
        if(player==RoleTable.Instance?.Id)return Held(RoleTable.Instance,id);
        var save=GameSaveManager.GetNowSave();
        return save?.roleTable!=null&&save.roleTable.TryGetValue(player,out var role)&&Held(role,id);
    }

    internal void ListenForEntry(ScriptExecutor script)
    {
        var role=RoleTable.Instance;var owner=script.Self;
        if(role==null||owner==null||script.dataConfig is not DataConfig grant||
           !role.blessingConfigs.Any(item=>ReferenceEquals(item,grant)))return;
        string? id=AdventureInventory.Id(grant);
        if(id==null)return;
        var templates=cardRules.Values.Where(row=>row.Spec.OpeningBlessing==id).Select(row=>row.Spec.CardDefinition).ToArray();
        if(templates.Length==0)return;
        script.SetStatus("Self");
        script.AddEvent("FightStart",(Action)(()=>
        {
            if(closed||!ReferenceEquals(EntryCardScript.Current,this)||!ReferenceEquals(owner,FightPlayer.Instance?.Status)||
                !ReferenceEquals(role,RoleTable.Instance)||!role.blessingConfigs.Contains(grant)||FightManager.Instance?.IsFake!=false)return;
            foreach(string template in templates)
            {
                if(!cardRules.TryGetValue(template,out var row)||row.Spec.OpeningBlessing!=id)continue;
                var previous=initializingTemplate;
                try
                {
                    var card=new DataConfig(template,DataType.Card);
                    initializingTemplate=card;
                    card.scriptExecutor.Self=owner;
                    card.scriptExecutor.RunScript("InitScript");
                }
                catch(Exception error){Diag.For(log,"companion.entry-init-failed")?.Write(("template",template),("reason",error.GetBaseException()));}
                finally{initializingTemplate=previous;}
            }
        }));
    }

    // InitScript runs again for previews and when a full hand sends the issued original back
    // to the pile. Never resolve a fresh party or open another seat on such a redraw.
    internal void InitializeEntry(ScriptExecutor script)
    {
        if(script.dataConfig is not DataConfig raw||!ReferenceEquals(raw,initializingTemplate)||
            !ReferenceEquals(raw.scriptExecutor,script)||!ReferenceEquals(script.Self,FightPlayer.Instance?.Status)||
            AdventureInventory.Id(raw) is not string id||!cardRules.TryGetValue(id,out var entry)||
            entry.Spec.OpeningBlessing==null||entry.Spec.DeploymentRule is not string rule)return;
        var battles=scopes.OfKind(ScopeKind.Battle);
        if(battles.Count!=1||Adventure(battles[0]) is not ScopeRef adventure)return;
        var battle=battles[0];
        if(localCarries.ContainsKey((battle,rule)))return;
        var save=AdventureKey(adventure);
        if(!save.IsSuccess||!developmentRules.TryGetValue(rule,out var declaration))return;
        var key=(battle,declaration.Registration.Rule.Collection,rule);
        if(!baselines.TryGetValue(key,out var pinned)||!pinned.Result.IsSuccess||pinned.Owner.Id!=RoleTable.Instance?.Id)return;
        FreezeCarryEntry(battle,save.Value,pinned.Owner,pinned.Result.Value,raw);
        if(localCarries.TryGetValue((battle,rule),out var local))InitializePresentation(battle,local,raw);
    }

    private void InitializePresentation(ScopeRef battle,LocalCarry local,DataConfig raw)
    {
        var fields=new Dictionary<string,string>(raw.data,StringComparer.Ordinal);
        var formats=IssuedEffect(battle,local.Offer.Template,local.Offer.DeploySignature)?.EntryPresentation;
        var species=GameConfigManager.Instance?.GetOne(DataType.Enemy,local.Offer.Load.Species);
        if(species!=null)foreach(string language in new[]{"","_en","_zh-Hant","_ja"})
        {
            string label=species.GetValueOrDefault("Name"+language,"")??"";
            if(string.IsNullOrWhiteSpace(label))label=species.GetValueOrDefault("Name",local.Offer.Load.Species);
            foreach(string prop in new[]{"Name"+language,"Description"+language})
                if(formats!=null&&formats.TryGetValue(prop,out var text))fields[prop]=text.Replace("{name}",label);
        }
        raw.data=fields;
    }
}
