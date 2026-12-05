using System;
using System.IO;
using Aura.Core.Api.Records;

namespace Aura.Core.Replay.LegacyV17.Movies;

// A cancelled worker may finish its last disk read after its owning session has already left.
internal sealed class V17MoviePin:IDisposable
{
    private readonly object gate=new();
    private FileStream? file;
    private bool closed;
    internal bool Verify(V17MovieStore store,HistoricalReplayMovie item)
    {
        var verified=store.Open(item);
        lock(gate)
        {
            if(closed){verified.Dispose();throw new OperationCanceledException();}
            file=verified;return true;
        }
    }
    internal FileStream Take()
    {
        lock(gate)
        {
            var result=file??throw new OperationCanceledException();file=null;return result;
        }
    }
    public void Dispose()
    {
        lock(gate){closed=true;file?.Dispose();file=null;}
    }
}
