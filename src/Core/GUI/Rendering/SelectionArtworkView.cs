using System;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;
using Aura.Core.GUI;
using Aura.Core.Hosting;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    // A preview borrows table art. Creating a live card here would execute its initialization.
    private void DrawSelectionArt(GameObject obj,TMP_Text text,LayoutElement size,SelectionArtwork artwork,Widget? widget)
    {
        var choice=widget==null?choices.Active:null;
        var owner=widget?.Binding.Owner??choice?.Owner;
        if(owner==null)return;
        var scope=widget?.Binding.Context.Scope??choice!.Parent;
        var tree=widget==null?null:mounted[(widget.Binding.View.Id,scope)];
        if(tree!=null)tree.Illustrated=true;
        // Images disappear with their specific row on a page turn. The shared pool deduplicates leases.
        var images=widget==null?(choiceArt??=new GuiResourceSet<string,Sprite>()):
            (widget.SelectionArt??=new GuiResourceSet<string,Sprite>());
        bool Current()=>obj!=null&&(widget==null?modal!=null&&choice==choices.Active&&choiceArt==images:
            !widget.Retired&&tree!.Widgets.TryGetValue(widget.Data.Key,out var live)&&live==widget);
        bool Load()
        {
            if(!Current())return true;
            try
            {
                Sprite? sprite;
                if(artwork.Kind is ContentKind.Career or ContentKind.Partner)
                {
                    var use=artwork.Kind==ContentKind.Career?ResourceUse.Avatar:ResourceUse.FamiliarAvatar;
                    var result=appearances.ResolveAppearance(owner,scope,new CharacterAppearance(artwork.Definition,use));
                    if(!result.IsSuccess||result.Value.Image is not {} name)return true;
                    var source=resource(owner,name,scope);
                    if(!source.IsSuccess)return true;
                    sprite=images.Get("portrait/"+name,_=>appearances.Resources.Sprite(source.Value));
                }
                else
                {
                    var type=artwork.Kind switch{ContentKind.Card=>DataType.Card,ContentKind.Relic=>DataType.Relic,_=>DataType.Bless};
                    var row=GameConfigManager.Instance?.GetTable(type)?.GetOneById(artwork.Definition);
                    if(row==null||!row.TryGetValue("Icon",out var icon)||string.IsNullOrWhiteSpace(icon))return true;
                    sprite=images.Get("icon/"+icon,_=>appearances.Resources.TableSprite(icon));
                }
                if(sprite==null||!Current())return true;
                var part=Node("Illustration",obj.transform);
                var rect=(RectTransform)part.transform;
                rect.anchorMin=rect.anchorMax=new Vector2(0,.5f);
                rect.pivot=new Vector2(0,.5f);rect.anchoredPosition=new Vector2(12,0);rect.sizeDelta=new Vector2(52,52);
                var image=part.AddComponent<Image>();image.raycastTarget=false;image.preserveAspect=true;image.sprite=sprite;
                text.margin=new Vector4(72,4,widget?.Data.Waiting==true?32:12,4);
                LayoutRebuilder.MarkLayoutForRebuild((RectTransform)obj.transform);
            }
            catch(Exception error)
            {Diag.For(log,"gui.selection.image")?.Write(("subject",artwork.Definition),("reason",error.GetBaseException()));}
            return true;
        }
        size.minHeight=Mathf.Max(size.minHeight,66);
        text.alignment=TextAlignmentOptions.MidlineLeft;
        FrameWork.Enqueue("gui.selection/"+obj.GetInstanceID(),Load,Current);
    }
}
