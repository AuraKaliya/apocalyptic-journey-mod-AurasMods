using System;
using System.Threading;
using Aura.Core.Api.Operations;

namespace Aura.Core.Hosting.Modules
{
    // Flow restrictions across async continuations too. A captured callback context never becomes a writable caller.
    internal static class ExecutionGuard
    {
        private static readonly AsyncLocal<Frame?> Current = new AsyncLocal<Frame?>();

        internal static IDisposable Restrict(SessionAccess access, IStagingContext? staging = null)
        {
            var frame = new Frame(Current.Value, access, staging);
            Current.Value = frame;
            return frame;
        }

        internal static Result<Unit> CheckControl() => Current.Value == null
            ? Result<Unit>.Success(Unit.Value)
            : Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "This callback cannot begin or submit a separate write.");

        internal static Result<Unit> CheckStaging(SessionAccess access, IStagingContext staging)
        {
            var frame = Current.Value;
            if (frame == null || (frame.Open && ReferenceEquals(frame.Access, access) && ReferenceEquals(frame.Staging, staging)))
                return Result<Unit>.Success(Unit.Value);
            return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "This staging context was not issued to the current callback.");
        }

        private sealed class Frame : IDisposable
        {
            private readonly Frame? parent;
            internal readonly SessionAccess Access;
            internal readonly IStagingContext? Staging;
            internal bool Open = true;
            internal Frame(Frame? parent, SessionAccess access, IStagingContext? staging)
            {
                this.parent = parent;
                Access = access;
                Staging = staging;
            }
            public void Dispose()
            {
                if (!Open) return;
                Open = false;
                if (ReferenceEquals(Current.Value, this)) Current.Value = parent;
            }
        }
    }
}
