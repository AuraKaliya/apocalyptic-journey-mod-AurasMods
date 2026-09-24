using System.Collections.Generic;
using AuraSkin.Shared.Models;
using AuraSkin.Shared.Services;
using AuraToolsExp.Dll.Infrastructure;

namespace AuraToolsExp.Dll.Features.Skin;

internal static class AuraToolsNativeSkinGroups
{
    internal static void Register() => SkinCharacterRegistry.Register(AuraToolsIds.ModId, new[]
    {
        Group("official.amelia", "阿米莉娅", "career_1", "career_17"),
        Group("official.caroline", "卡洛琳", "career_5", "career_11"),
        Group("official.coco", "可可", "career_7", "career_10"),
        Group("official.emiya", "厄米娅", "career_6", "career_12", "career_18")
    }, new[] { "career_4", "career_13" });

    private static SkinCharacterGroup Group(string id, string name, params string[] careers) => new()
    {
        GroupId = id, Name = name, CareerIds = new List<string>(careers)
    };
}
