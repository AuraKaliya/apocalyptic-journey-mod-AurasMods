#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Api.Operations
{
    public enum CoreErrorCode
    {
        InvalidInput,
        NotAuthorized,
        ScopeClosed,
        StaleRevision,
        Conflict,
        SourceUnavailable,
        UnsupportedBoundary,
        NeedsReconciliation,
        CapabilityUnavailable,
        UnsupportedVersion
    }

    public sealed class CoreError
    {
        public CoreErrorCode Code { get; }
        public string Message { get; }
        public string? FieldPath { get; }
        public long? CurrentRevision { get; }
        public IReadOnlyList<string> RelatedIds { get; }

        public CoreError(CoreErrorCode code, string message) : this(code, message, null, null, null) { }

        public CoreError(CoreErrorCode code, string message, string? fieldPath, long? currentRevision,
            IEnumerable<string>? relatedIds)
        {
            Code = code;
            Message = message ?? throw new ArgumentNullException(nameof(message));
            FieldPath = fieldPath;
            CurrentRevision = currentRevision;
            RelatedIds = Array.AsReadOnly(relatedIds?.ToArray() ?? Array.Empty<string>());
        }
    }

    public readonly struct Unit
    {
        public static Unit Value => default;
    }

    public sealed class Result<T>
    {
        private readonly T value;
        private readonly CoreError? error;

        private Result(T value, CoreError? error)
        {
            this.value = value;
            this.error = error;
        }

        public bool IsSuccess => error == null;
        public T Value => IsSuccess ? value : throw new InvalidOperationException(error!.Message);
        public CoreError Error => error ?? throw new InvalidOperationException("A successful operation has no error.");

        public static Result<T> Success(T value) => new Result<T>(value, null);

        public static Result<T> Failure(CoreErrorCode code, string message) =>
            new Result<T>(default!, new CoreError(code, message));

        public static Result<T> Failure(CoreError error) =>
            new Result<T>(default!, error ?? throw new ArgumentNullException(nameof(error)));
    }
}
