using Aura.Core.Replay.Contract;
using System;
using TMPro;
using UnityEngine.UI;
using Witch.UI;
using Witch.UI.Component;

namespace Aura.Core.Replay.Native;

internal static class ReplayNativeUiPresentationApi
{
    internal static void SetDigitText(TMP_Text? target, string value)
    {
        if (target != null) target.SetDigitText(value ?? "");
    }
}
