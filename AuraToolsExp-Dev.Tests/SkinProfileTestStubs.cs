using System;
using System.Collections.Generic;
using AuraShared.Core;
using AuraToolsExp.Dll.Modules;
namespace AuraShared.Core {public static class AuraSharedSystems {public const string Skin="Skin";}}
namespace AuraToolsExp.Dll.Config
{
    public static partial class AuraToolsConfigService
    {
        private static AuraToolModuleConfigStore skinStore=new();
        public static AuraToolsSkinSettings Skin {get;set;}=new();
        public static void ResetSkinTestStore()
        {
            skinStore=new();Skin=skinStore.Load(AuraToolModuleIds.Skin,new AuraToolsSkinSettings(),out _);
        }
        public static void SaveSkin()
        {
            Skin.Normalize();
            if(!skinStore.Save(AuraToolModuleIds.Skin,Skin,out var revision))throw new System.IO.IOException("Skin settings write failed");
            AuraToolConfigChangeBus.Publish(AuraToolModuleIds.Skin,revision);
        }
    }
}
namespace AuraSkin.Shared.GameApi
{
    public static class CareerConfigApi {public static string NormalizeId(string? id)=>AuraSharedIdentity.NormalizeCareerId(id);}
}
namespace AuraSkin.Shared.Infrastructure
{
    public static class SkinLog {public static void Warn(string message){} public static void Error(string message,Exception error){} }
}
namespace AuraSkin.Shared.Services
{
    public static class SkinRegistry
    {
        public static Models.SkinDefinition? ResolveReference(string career,string reference,bool effectiveOnly=true)=>null;
    }
}
namespace AuraToolsExp.Dll.Features.Skin
{
    public static class AuraToolsSkinRuntime {public static IReadOnlyList<string> CandidateCareerIds()=>new[]{"career_1","career_17"};}
}
