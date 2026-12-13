#if BUILD_MISSING_REFERENCE
namespace VerificationMissing
{
    public sealed class Item { }
}
#else
using System;
using System.Reflection;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

[assembly: AssemblyVersion("0.1.0.0")]

namespace Terrias.Presentation
{
    public sealed class WitchArchiveModule : HostingPackageFixtures.ModuleBase<int> { }
}

namespace HostingPackageFixtures
{
    public interface IModuleExtension : ICoreModule { }

    public abstract class ModuleBase<T> : IModuleExtension
    {
        public Result<Unit> Activate(ICoreSession session) => Result<Unit>.Success(Unit.Value);
        public void Deactivate(ModuleStopReason reason) { }
    }

    public sealed class InheritedModule : ModuleBase<int>
    {
        static InheritedModule() => throw new InvalidOperationException("Package verifier executed a type initializer.");
        public InheritedModule() => throw new InvalidOperationException("Package verifier instantiated a module.");
#if USE_MISSING_REFERENCE
        public VerificationMissing.Item Dependency { get; }
#endif
    }

    public sealed class NoContract { }
    public abstract class AbstractModule : ModuleBase<int> { }
    internal sealed class InternalModule : ModuleBase<int> { }
    public sealed class OpenModule<T> : ModuleBase<T> { }
    public sealed class RequiresArgument : ModuleBase<int>
    {
        public RequiresArgument(int value) { }
    }
    internal class InternalContainer
    {
        public sealed class NestedModule : ModuleBase<int> { }
    }
}
#endif
