using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.GUI;

/// <summary>Palette choices live inside an editor and do not change the active application tab.</summary>
public static class DiagramControls
{
    public static ViewComponent Group(string key,string text,bool expanded) =>
        new ViewComponent(key,ComponentKind.Button,text,resource:"diagram.group")
            .WithAction(GuiActionRole.Choice,expanded,size:GuiControlSize.Compact);

    public static ViewComponent Item(string key,string text,string category,bool enabled=true,bool selected=false) =>
        new ViewComponent(key,ComponentKind.Button,text,resource:"diagram.item/"+category,enabled:enabled)
            .WithAction(GuiActionRole.Choice,selected,size:GuiControlSize.Compact);

    /// <summary>Type identity is independent of the library command and the translated label.</summary>
    public static ViewComponent Template(string key,string text,string category,string typeId,bool enabled) =>
        Item(key,text,category+"|"+typeId,enabled);
}
