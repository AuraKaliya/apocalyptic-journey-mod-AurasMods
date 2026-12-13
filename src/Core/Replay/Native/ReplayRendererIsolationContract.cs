using Aura.Core.Replay.Contract;
using System;
using System.Threading;

namespace Aura.Core.Replay.Native;

internal enum ReplayRendererCameraRelease
{
    Released,
    Duplicate,
    ForeignLease
}

internal readonly struct ReplayRendererCameraLeaseToken : IEquatable<ReplayRendererCameraLeaseToken>
{
    internal ReplayRendererCameraLeaseToken(long ownerId, long leaseId, int cameraId)
    {
        OwnerId = ownerId;
        LeaseId = leaseId;
        CameraId = cameraId;
    }

    internal long OwnerId { get; }
    internal long LeaseId { get; }
    internal int CameraId { get; }
    internal bool IsValid => OwnerId > 0 && LeaseId > 0 && CameraId != 0;

    public bool Equals(ReplayRendererCameraLeaseToken other) =>
        OwnerId == other.OwnerId && LeaseId == other.LeaseId && CameraId == other.CameraId;

    public override bool Equals(object? obj) =>
        obj is ReplayRendererCameraLeaseToken other && Equals(other);

    public override int GetHashCode() =>
        unchecked((((int)OwnerId * 397) ^ (int)LeaseId) * 397 ^ CameraId);
}

internal sealed class ReplayRendererIsolationContract
{
    private static long nextOwnerId;
    private readonly long ownerId = Interlocked.Increment(ref nextOwnerId);
    private long nextLeaseId;
    private ReplayRendererCameraLeaseToken active;

    internal bool HasActiveCamera => active.IsValid;

    internal ReplayRendererCameraLeaseToken Acquire(int cameraId)
    {
        if (cameraId == 0) throw new ArgumentOutOfRangeException(nameof(cameraId));
        if (HasActiveCamera)
            throw new InvalidOperationException(
                "The dedicated replay renderer already has an active camera owner.");
        active = new ReplayRendererCameraLeaseToken(ownerId, ++nextLeaseId, cameraId);
        return active;
    }

    internal bool Validate(ReplayRendererCameraLeaseToken token, int cameraId) =>
        HasActiveCamera && active.Equals(token) && token.CameraId == cameraId;

    internal ReplayRendererCameraRelease Release(ReplayRendererCameraLeaseToken token)
    {
        if (!token.IsValid || token.OwnerId != ownerId)
            return ReplayRendererCameraRelease.ForeignLease;
        if (HasActiveCamera)
        {
            if (!active.Equals(token)) return ReplayRendererCameraRelease.ForeignLease;
            active = default;
            return ReplayRendererCameraRelease.Released;
        }
        return token.LeaseId <= nextLeaseId
            ? ReplayRendererCameraRelease.Duplicate
            : ReplayRendererCameraRelease.ForeignLease;
    }
}
