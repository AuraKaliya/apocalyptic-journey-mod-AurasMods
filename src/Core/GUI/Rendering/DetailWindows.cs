using System;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    // The source continues to own availability, revision, scope and return. A native slot is
    // deliberately not a region of the settings UI in which to squeeze another whole page.
    private static bool UsesDetailWindow(ViewHost.Instance instance)
    {
        var definition=instance.View.Definition;
        return definition.Mount.Surface switch
        {
            ViewSurface.SettingsDetail=>true,
            ViewSurface.SettingsPage or ViewSurface.FloatingDetail=>instance.Root.DetailLayout.HasValue,
            ViewSurface.Overlay=>definition.CapturesInput&&
                (instance.Root.DetailLayout.HasValue||definition.Mount.Rect.Equals(GuiControls.DetailBounds)),
            _=>false
        };
    }

    private void StyleDetailPage(ViewComponent node,HorizontalOrVerticalLayoutGroup layout,Image surface)
    {
        var frame=(DetailLayout)layout;
        var body=node.Children[1];
        frame.Configure(node.DetailLayout!.Value.ToString(),body.Children.Count>0&&body.Resource!="gui.inventory"?body.Children[0].Resource:body.Resource,
            body.Kind==ComponentKind.SplitColumns,surface,common.Theme);
    }

    private static void ApplyCell(ViewComponent parent,GameObject item,ViewComponent child,int index)
    {
        if(parent.Resource=="gui.inventory")return;
        if(parent.Resource is "gui.detail-header" or "gui.detail-tools" or "gui.stepper")
        {
            var size=item.GetComponent<LayoutElement>()??item.AddComponent<LayoutElement>();
            if(parent.Resource=="gui.stepper")
            {
                DetailLayout.NumberCell(size,index);
                if(index==1&&item.TryGetComponent<TMPro.TMP_InputField>(out var input))
                    StepLimitDisplay.Set(input,input.textComponent,parent.Children.Count==4&&parent.Children[3].Selected);
            }
            else if(parent.Resource=="gui.detail-tools")DetailLayout.ToolCell(size,index,parent.Children.Count);
            else DetailLayout.HeaderCell(size,index,parent.Children.Count,child.ControlSlot==ViewComponent.Slot.Close);
            return;
        }
        SizePanelChild(parent,item,child,index);
        DetailSurface.Cell(parent.Resource,child.Resource,item,index,child.Selected,child.ActionRole==GuiActionRole.Switch);
        if(parent.DetailLayout.HasValue&&item.activeSelf)
        {
            var size=item.GetComponent<LayoutElement>()??item.AddComponent<LayoutElement>();
            size.layoutPriority=5;
            size.flexibleHeight=index==1?1:0;
            if(index!=1)
            {
                size.minHeight=Math.Max(size.minHeight,index==0?64:56);
                // Use the complete wrapped header or footer height.
                size.preferredHeight=-1;
            }
        }
    }
}
