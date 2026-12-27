using System.Reflection;
using UnityEngine;
using Witch.UI;

namespace Aura.Core.Presentation;

internal static class NativeTooltip
{
    private static readonly FieldInfo? Owner=typeof(Tooltip).GetField("obj",BindingFlags.NonPublic|BindingFlags.Instance);

    // The game shares one tooltip across all hovered objects. A late update must
    // neither reopen a closed tooltip nor replace the contents of another owner.
    internal static void RefreshOpen(KeywordDisplay display)
    {
        if(!display.isHover||UIManager.Instance==null)return;
        var tooltip=UIManager.Instance.GetTooltip();
        if(tooltip!=null&&tooltip.gameObject.activeInHierarchy&&Owner?.GetValue(tooltip) is Transform owner&&owner==display.transform)
            tooltip.Show(owner,display.title,display.text,display.keyWords,display.msg,display.icon,display.type);
    }
}
