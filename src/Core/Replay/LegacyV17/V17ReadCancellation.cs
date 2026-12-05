using System;
using System.Threading;

namespace Aura.Core.Replay.LegacyV17;

internal static class V17ReadCancellation
{
    [ThreadStatic] private static CancellationToken current;

    internal static T Read<T>(CancellationToken token,Func<T> read)
    {
        var previous=current;
        try
        {
            current=token;Check();T result=read();Check();return result;
        }
        finally{current=previous;}
    }

    internal static void Check()=>current.ThrowIfCancellationRequested();
}
