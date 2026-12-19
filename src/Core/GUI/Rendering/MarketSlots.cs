using System;
using System.Collections.Generic;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation.Media;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private sealed partial class MarketRenderer
    {
        private readonly Dictionary<Image,(string Key,long Revision,ResourceLease<Sprite> Lease)> images=new();
        private readonly Dictionary<CardDisplay,(InventoryCell Model,long Resources,long Visual,CardLayers Layers)> frames=new();

        // Each visible slot keeps its own lease. Validate the object before even a warm rebind.
        public void Paint(Image target,string path,MarketSheet.Lot? item=null)
        {
            string id=item?.Card??"";
            if(id!=""&&GameConfigManager.Instance.AllowedRow(DataType.Card,id)==null){id="";path="";}
            if(id!=""&&item?.Back==true)id=VisualScope.BackArt(id);
            string key=(id.Length==0?"":host.appearances.CardVisualRevision+"/"+id)+"\n"+path;
            if(images.TryGetValue(target,out var old)&&old.Key==key&&old.Revision==revision&&
                old.Lease.Active&&old.Lease.Value)return;
            ResourceLease<Sprite>? lease=null;
            Sprite? sprite=null;
            try
            {
                if(path=="@coin")sprite=Native(path);
                else if(id!="")
                    lease=host.CardArt(widget.Binding.Context.Scope,id,path)??
                        host.appearances.Resources.TableSprite("Icon/Card/卡面占位");
                else if(path!="")lease=host.appearances.Resources.TableSprite(path);
                if(lease!=null)sprite=lease.Value;
            }
            catch(Exception error){Unavailable(path,error);}
            target.sprite=sprite;target.enabled=sprite!=null;
            target.color=Color.white;target.preserveAspect=true;
            if(lease==null)images.Remove(target);
            else images[target]=(key,revision,lease);
            old.Lease?.Dispose();
        }
        public void Frame(CardDisplay display,InventoryCell? cell)
        {
            if(cell!=null&&GameConfigManager.Instance.AllowedRow(DataType.Card,cell.Art)==null)cell=null;
            long visual=host.appearances.CardVisualRevision;
            if(frames.TryGetValue(display,out var old))
            {
                if(cell!=null&&old.Resources==revision&&old.Visual==visual&&old.Model.SameTarget(cell)&&
                    old.Model.Curse==cell.Curse&&old.Model.Rank==cell.Rank)return;
                frames.Remove(display);old.Layers.Dispose();
            }
            if(cell==null)return;
            var layers=new CardLayers(display);
            frames.Add(display,(cell,revision,visual,layers));
            try{layers.Bind(host.appearances,widget.Binding.Context.Scope,cell.Art,cell,ex=>Unavailable(cell.Art,ex));}
            catch(Exception error){Unavailable(cell.Art,error);}
        }
        public void Dispose()
        {
            if(ReferenceEquals(host.openMarket,Surface))host.openMarket=null;
            foreach(var slot in frames.Values)slot.Layers.Dispose();
            foreach(var value in images.Values)value.Lease.Dispose();
            images.Clear();frames.Clear();
        }
    }
}
