using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Core.Simulation;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;
using Aura.Core.Workshop;

namespace Aura.Services.Tests;

internal sealed class WorkshopContext : IDisposable
{
    private readonly SessionAccess access;
    private readonly ContentCatalog catalog;
    private readonly WorkshopService service;
    internal OwnerRef Author => access.LocalPlayer;
    internal IWorkshopApi Api { get; }
    internal IWorkshopEditHistoryApi History => (IWorkshopEditHistoryApi)Api;
    internal IWorkshopExchangeApi Exchange => (IWorkshopExchangeApi)Api;
    internal IOperationApi Operations { get; }
    internal IContentApi Content { get; }
    internal IResourceApi Resources { get; }
    internal ScopeRef Runtime => access.Runtime;
    internal PublishedSprite? RecordWorkImage(string address,string card)=>catalog.RecordWorkImage(address,card);
    internal bool MatchesWorkImage(string address,PublishedSprite recorded)=>catalog.MatchesWorkImage(address,recorded);
    internal bool HasWorkshopImage(string address) => catalog.HasWorkshopImage(address);

    internal WorkshopContext(string root, string author = "A")
    {
        var scopes = new ScopeCatalog("workshop", 1, Console.WriteLine)
        {
            LocalPlayer = new OwnerRef(OwnerKind.Player, author)
        };
        access = new SessionAccess(scopes, "AuraTools", "Workshop", Console.WriteLine);
        var coordinator = new OperationCoordinator(root, Console.WriteLine);
        Operations = coordinator.Bind(access);
        catalog = new ContentCatalog(root, Console.WriteLine);
        catalog.AddPackage(access.Provider.Value, new Version(1, 0, 0), root, new Dictionary<string, PublishedFile>());
        Content = catalog.Bind(access);
        Resources = catalog.BindResources(access);
        service = new WorkshopService(root, scopes, catalog, new SystemFileStore(root, coordinator),
            coordinator, new SimulationService(scopes), Console.WriteLine);
        Api = service.Bind(access);
        service.RecoverProfile();
    }

    public void Dispose()
    {
        access.Close();
        service.Close();
        catalog.Close();
    }
}
