using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Versioned bridge state records are not content-definition hashes.</summary>
public static class NativeCaptureSchemas
{
    private static readonly HashSet<string> Records=new(System.StringComparer.Ordinal)
    {
        NativeCollections.List,NativeCollections.Alias,NativeCollections.Array,NativeSkillSelection.SlotDefinition,
        "aura:string-cell/v1","aura:instant-card-context/v1","aura:adventure-reward/v1",
        "aura:adventure-shop-item/v1","aura:adventure-bless-choice/v1","aura:adventure-event-choice/v1","aura:adventure-terminal/v1"
    };
    public static bool IsBridgeRecord(StateEntity entity)=>entity.Kind==EntityKind.StateBlock&&Records.Contains(entity.Definition);
}
