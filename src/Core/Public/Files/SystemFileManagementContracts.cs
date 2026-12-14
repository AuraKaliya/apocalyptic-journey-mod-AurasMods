using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.State
{
    /// <summary>Named optional capabilities that advertise extension facets of the system-file service.</summary>
    public static class SystemFileCapabilities
    {
        /// <summary>Declares <see cref="ISystemFileManagementApi"/>. A module must treat it as optional.</summary>
        public const string Management = "State.SystemFileManagement";
    }

    /// <summary>
    /// One stored document of one provider kind and owner. An unreadable entry still reports the identity,
    /// revision and raw byte digest found on disk so the player can understand or remove it.
    /// </summary>
    public sealed class SystemFileEntry
    {
        public string Document { get; }
        public Revision Revision { get; }
        /// <summary>Lowercase SHA-256 hex of the raw stored file bytes. Empty only for a caller-built entry.</summary>
        public string Digest { get; }
        public bool IsReadable { get; }
        /// <summary>Empty when readable; otherwise a short reason from decoding or an unfinished operation.</summary>
        public string Reason { get; }

        public SystemFileEntry(string document, Revision revision, string digest, bool isReadable, string? reason = null)
        {
            Document = document;
            Revision = revision;
            Digest = digest ?? "";
            IsReadable = isReadable;
            Reason = reason ?? "";
        }

        /// <summary>Compatibility overload of the first revision, which had no byte digest.</summary>
        public SystemFileEntry(string document, Revision revision, bool isReadable, string? reason = null)
            : this(document, revision, "", isReadable, reason) { }
    }

    /// <summary>
    /// Optional extension of <see cref="ISystemFileApi"/> for documents the provider already stores for an owner.
    /// Every call is bound to the caller's provider: callers can never enumerate, rename, copy or delete a
    /// document of another provider or of an owner they cannot write.
    /// </summary>
    public interface ISystemFileManagementApi
    {
        /// <summary>Read one persisted identity and digest without enumerating siblings or opening a writer.</summary>
        Result<SystemFileEntry> InspectSystemFile(ScopeRef scope, SystemFileId file);

        /// <summary>Lists the readable and unreadable documents of one kind for one owner the caller may read.</summary>
        Result<IReadOnlyList<SystemFileEntry>> ListSystemFiles(ScopeRef scope, string kind, OwnerRef owner);

        /// <summary>
        /// Copies after verifying the source revision and the raw byte digest under the source writer lease.
        /// The digest is 64 hex characters; an invalid one returns <see cref="CoreErrorCode.InvalidInput"/>.
        /// Any failure keeps both the source and any created target.
        /// </summary>
        Result<Revision> DuplicateSystemFile(ScopeRef scope, SystemFileId source, Revision expected, string sourceDigest, string document);

        /// <summary>
        /// Renames through a durable rename intent stored under the owner root. Both the source revision and the
        /// raw byte digest are verified under the source writer lease. An already existing target is only
        /// completed when an intent bound to this provider, kind, owner, source, target, source revision,
        /// source digest, target write generation and target digest matches exactly; otherwise it returns
        /// <see cref="CoreErrorCode.Conflict"/> and both documents stay untouched. The target bytes are written
        /// with a durable generation, so rebuilding identical content never reproduces the same raw bytes.
        /// </summary>
        Result<Revision> RenameSystemFile(ScopeRef scope, SystemFileId source, Revision expected, string sourceDigest, string document);

        /// <summary>
        /// Deletes after verifying the revision and raw byte digest under the source writer lease. A document
        /// recreated under the same name and revision by another writer is not removed when the digest differs.
        /// The digest is 64 hex characters; an invalid one returns <see cref="CoreErrorCode.InvalidInput"/>.
        /// </summary>
        Result<Unit> DeleteSystemFile(ScopeRef scope, SystemFileId source, Revision expected, string sourceDigest);
    }
}
