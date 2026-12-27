using System;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Hosting.Modules;

// The loader assigns the provider and module when it creates the session.
// Only the reviewed UI dependency module of the tools product can publish icons.
internal static class ProviderRoles
{
    internal const string Tools = "AuraTools";
    // Delivery and conversion of persisted personal choices only.
    internal const string ThemePackage="Terrias";
    internal static readonly string FormerRulesLibrary=ThemePackage+"/Rules";
    internal static bool ShipsSharedGui(string id)=>id==Tools||id==ThemePackage;
    internal static bool IsTool(this SessionAccess access)=>access.Provider.Value==Tools;
    internal static bool ToolRuntime(this SessionAccess access)=>access.IsTool() && access.Module.Value=="Runtime";
    internal static bool CanDeclare(this SessionAccess access,object value)
    {
        if(!access.IsTool())return true;
        if(access.Module.Value!="Bundled.GuiIcons")return false;
        return value switch
        {
            ResourceDescriptor r => r.Kind==ResourceKind.Image && r.Dependencies.Count==0 &&
                r.LocalId.StartsWith("Gui.",StringComparison.Ordinal) &&
                r.PackagePath=="Resources/GUI/Icons/"+r.LocalId.Substring(4)+".png" &&
                r.Usages.Count==1 && r.Usages.All(u=>u.Use==ResourceUse.GuiEntryIcon &&
                    u.Visibility==ResourceVisibility.Internal && u.Subject==(r.LocalId=="Gui.mod-sync"?"Core/RoomSync":Tools+"/"+r.LocalId)),
            PresentationDefinition p => p.Slot==PresentationSlot.GuiEntryIcon && p.Subject=="Core/RoomSync" &&
                p.LocalId=="Gui.RoomCheck" && p.Resource==Tools+"/Gui.mod-sync" && p.AlternativeResources.Count==0,
            _=>false
        };
    }
}
