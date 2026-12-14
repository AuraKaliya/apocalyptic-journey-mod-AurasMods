using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;

namespace Terrias.Presentation;

internal static class WitchArchiveResources
{
    internal static readonly IReadOnlyList<ResourceDescriptor> All=new ResourceDescriptor[]
    {
        new ResourceDescriptor("Archive.WunaPortrait",ResourceKind.Image,new Version(1,0,0),"ModResource/Images/Character/WuNa1.png",
            "e8b0ac1b5ef549a9c3b6d7b5e8ee3ec87b008f89079b4a805561442dc388fa78",ResourceSyncPolicy.SyncFromHost)
            .WithUsage(ResourceUse.ArchivePortrait,"Terrias_wuna_wuna",ResourceVisibility.Internal),
        new ResourceDescriptor("Archive.WunaAvatar",ResourceKind.Image,new Version(1,0,0),"ModResource/Images/Icon/WuNa.png",
            "de649fa8dab1a7bead5a078d09c364e31a8cb3aa062305b138bf8c3463503f2d",ResourceSyncPolicy.SyncFromHost)
            .WithUsage(ResourceUse.ChoiceIcon,"Terrias_wuna_wuna",ResourceVisibility.Internal),
        new ResourceDescriptor("Archive.LoneerPortrait",ResourceKind.Image,new Version(1,0,0),"ModResource/Images/Character/Loneer1.png",
            "432a048ac5489aedc876555fd2f37bf3917ec8a12d720eb08fda7272a9b672ef",ResourceSyncPolicy.SyncFromHost)
            .WithUsage(ResourceUse.ArchivePortrait,"Terrias_loneer_loneer",ResourceVisibility.Internal),
        new ResourceDescriptor("Archive.LoneerAvatar",ResourceKind.Image,new Version(1,0,0),"ModResource/Images/Icon/Loneer.png",
            "37e02c04249cf478d93aa74f79a2c260c9928c3117c12cd09970c4336bf26933",ResourceSyncPolicy.SyncFromHost)
            .WithUsage(ResourceUse.ChoiceIcon,"Terrias_loneer_loneer",ResourceVisibility.Internal),
        new ResourceDescriptor("Archive.ColumbinaPortrait",ResourceKind.Image,new Version(1,0,0),"ModResource/Images/Character/Columbina2.png",
            "3ff26d299835f1aac781588d8143ebb5f8c9891fb0c9bc9588f9e865ae221e99",ResourceSyncPolicy.SyncFromHost)
            .WithUsage(ResourceUse.ArchivePortrait,"Terrias_columbina_columbina",ResourceVisibility.Internal),
        new ResourceDescriptor("Archive.ColumbinaAvatar",ResourceKind.Image,new Version(1,0,0),"ModResource/Images/Icon/Columbina.png",
            "72fb54bc7d1143d3a6922f7e8dcc1f6eb12a07ba6ed8c4d948a75c1c96b97948",ResourceSyncPolicy.SyncFromHost)
            .WithUsage(ResourceUse.ChoiceIcon,"Terrias_columbina_columbina",ResourceVisibility.Internal),
        new ResourceDescriptor("Archive.OlimyaPortrait",ResourceKind.Image,new Version(1,0,0),"ModResource/Images/Character/Olimya1.png",
            "b75f0b0be62f184a16491e75a4eacac1d9d7788e1e909e5fa078b1bb9d2971bf",ResourceSyncPolicy.SyncFromHost)
            .WithUsage(ResourceUse.ArchivePortrait,"Terrias_olimya_olimya",ResourceVisibility.Internal),
        new ResourceDescriptor("Archive.OlimyaAvatar",ResourceKind.Image,new Version(1,0,0),"ModResource/Images/Icon/Olimya.png",
            "6b12aca66fb8e0cad96a543e6cbde83704e4cf9278ceec078fd49e88933ac01a",ResourceSyncPolicy.SyncFromHost)
            .WithUsage(ResourceUse.ChoiceIcon,"Terrias_olimya_olimya",ResourceVisibility.Internal),
        new ResourceDescriptor("WitchArchiveText",ResourceKind.Text,new Version(1,0,0),RegisteredJson.WitchArchivePath,
            RegisteredJson.WitchArchiveSha256,ResourceSyncPolicy.SyncFromHost),
    };
}
