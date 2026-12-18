using System;
using System.IO;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.State.Files;

internal static class NativeProfileFile
{
    internal static void Replace(GameRuntimeData profile)
    {
        if(!ReferenceEquals(profile,Singleton<GameRuntimeData>.Instance))throw new InvalidOperationException("The original personal profile is unavailable.");
        // The game owns value normalization, the integrity seal, the write lock and backup.
        // Save can return early or reject a write, so acknowledge only the exact persisted data.
        profile.Save();
        string expected=JsonConvert.SerializeObject(profile,Formatting.Indented);
        if(SaveFileStorage.ReadJson(GameRuntimeData.savePath)!=expected)
            throw new IOException("个人存档与提交内容不一致，未确认操作。");
    }
}
