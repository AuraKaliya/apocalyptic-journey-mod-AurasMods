using TextCatalog = Terrias.Dll.Infrastructure.TerriasTextCatalog;
using System;
using Terrias.Dll.GameApi;
using Terrias.Dll.Infrastructure;

namespace Terrias.Dll.Scripting;

public static class FamiliarGrowthScripts
{
    public static void OpenPanel()
    {
        try
        {
            FamiliarGrowthApi.OpenPanel();
        }
        catch (Exception ex)
        {
            TerriasLog.Error("Familiar growth panel failed to open", ex);
        }
    }

    public static void GrantActiveExperience(int amount)
    {
        try
        {
            var result = FamiliarGrowthApi.GrantActiveExperience(Math.Max(0, amount));
            if (result == null)
            {
                PlayerApi.ShowCaption(TextCatalog.Text("使魔成长：当前未选择原生使魔。"));
                return;
            }

            PlayerApi.ShowCaption(result.Value.LeveledUp
                ? TextCatalog.Text("使魔成长：{0} Lv.{1}", result.Value.Instance.Name, result.Value.Instance.Level)
                : TextCatalog.Text("使魔成长：经验+{0}", result.Value.GainedExperience));
        }
        catch (Exception ex)
        {
            TerriasLog.Error("Familiar active experience grant failed", ex);
        }
    }

    public static void GrantExperience(string partnerId, int amount)
    {
        try
        {
            FamiliarGrowthApi.GrantExperience(partnerId, Math.Max(0, amount));
        }
        catch (Exception ex)
        {
            TerriasLog.Error("Familiar experience grant failed: " + partnerId, ex);
        }
    }

    public static bool Rebirth(string partnerId)
    {
        try
        {
            return FamiliarGrowthApi.Rebirth(partnerId) != null;
        }
        catch (Exception ex)
        {
            TerriasLog.Error("Familiar rebirth failed: " + partnerId, ex);
            return false;
        }
    }
}
