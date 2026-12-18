using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation.Media;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    // A lease per visible slot, not per definition. The resource pool owns the pixels.
    private sealed class CardLayers : IDisposable
    {
        private readonly CardDisplay display;
        private ResourceLease<Sprite>? frame,paper,effect;
        private Action? release;

        internal CardLayers(CardDisplay display){this.display=display;}
        internal void Bind(MediaService media,ScopeRef scope,string subject,Api.GUI.InventoryCell cell,Action<Exception> problem)
        {
            if(cell.Style=="Mini")return;
            foreach(var option in media.PersonalAssets(scope,PresentationSlot.CardFrame,subject))
            {
                try
                {
                    if(media.LayeredFrame(option))
                    {
                        var back=media.FrameBackground(scope,option);
                        if(!back.IsSuccess)continue;
                        if(back.Value!=null)paper=media.Resources.Sprite(back.Value.Path);
                    }
                    frame=media.Resources.Sprite(option.Path);
                    if(frame.Value)break;
                    Clear();
                }
                catch(Exception ex){Clear();problem(ex);}
            }
            if(frame==null)
            {
                var metal=cell.Curse?"银卡":cell.Rank==3?"彩卡":cell.Rank==2?"金卡":"铜卡";
                try{frame=media.Resources.TableSprite("Icon/CardTemplate/NewTemplate/"+metal);}
                catch(Exception ex){problem(ex);}
            }
            display.SetFrame(frame?.Value,paper?.Value);
            if(!cell.Inspecting)return;
            foreach(var option in media.PersonalAssets(scope,PresentationSlot.CardMaterial,subject))
            {
                var style=media.MaterialStyle(option);
                if(style==null)continue;
                try
                {
                    var target=display.transform.Find(style.Layer==CardMaterialLayer.Frame?"Frame":"Paper").GetComponent<Image>();
                    if(!target.sprite)continue;
                    effect=media.Resources.Sprite(option.Path);
                    release=media.ApplyCardMaterial(scope,subject,option,target,effect.Value);
                    if(release!=null)break;
                }
                catch(Exception ex){problem(ex);}
                effect?.Dispose();effect=null;
            }
        }
        private void Clear()
        {
            frame?.Dispose();frame=null;
            paper?.Dispose();paper=null;
        }
        public void Dispose()=>Dispose(true);
        internal void Dispose(bool reset)
        {
            try{release?.Invoke();}
            finally
            {
                release=null;
                if(reset&&display)display.SetFrame(null,null);
                effect?.Dispose();effect=null;Clear();
            }
        }
    }
}
