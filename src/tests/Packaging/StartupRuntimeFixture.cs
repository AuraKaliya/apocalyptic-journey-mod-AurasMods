using System;
using System.Collections.Generic;
using System.Globalization;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

// Compiled separately for each isolated product. The host selects the API before loading this file.
namespace HostingPackageFixtures
{
    public sealed class StartupModule : ICoreModule
    {
        private ICoreSession session;
        private IModuleLifecycle lifecycle;
        private string identity;

        private static void Report(string row)
        {
            var calls = (List<string>)AppDomain.CurrentDomain.GetData("Aura.Hosting.Tests.ProductCallbacks");
            calls.Add(row);
        }

        public Result<Unit> Activate(ICoreSession active)
        {
            if (session != null || GetType().Assembly.GetName().Name != active.Provider.Value + ".Runtime")
                throw new InvalidOperationException("Wrong product assembly or reused module instance.");
            session = active;
            lifecycle = active.GetService<IModuleLifecycle>().Value;
            var scope = active.GetScope(ScopeKind.Runtime, null, OwnerRef.System).Value;
            if (!lifecycle.IsActive || !lifecycle.HasCapability("Hosting.ModuleLifecycle") ||
                scope.InstanceId != lifecycle.RuntimeId || scope.Generation != lifecycle.Generation)
                throw new InvalidOperationException("Invalid injected runtime scope.");
            identity = lifecycle.Generation.ToString(CultureInfo.InvariantCulture) + "/" + active.Provider.Value + "/" + active.Module.Value;
            Report("open/" + identity);
            return Result<Unit>.Success(Unit.Value);
        }

        public void Deactivate(ModuleStopReason reason)
        {
            if (reason != ModuleStopReason.Reload || lifecycle.IsActive ||
                session.GetService<IModuleLifecycle>().Error.Code != CoreErrorCode.ScopeClosed)
                throw new InvalidOperationException("The old generation remained accessible during teardown.");
            Report("close/" + identity);
        }
    }
}
