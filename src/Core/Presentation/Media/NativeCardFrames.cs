using System;
using System.Linq;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private sealed class CardLayer
    {
        internal Image? Graphic;
        internal MeshRenderer? Mesh;
        internal Material? Material;
        internal Sprite? OriginalImage;
        internal Texture? OriginalTexture;
        internal bool Original=>Graphic!=null?Graphic.sprite==OriginalImage&&(Graphic.overrideSprite==null||Graphic.overrideSprite==Graphic.sprite):
            Mesh!=null&&Material!=null&&CardBaseMaterial(Mesh)==Material&&Material.mainTexture==OriginalTexture;

        internal static CardLayer? Read(Transform? node,bool mesh)
        {
            if(node==null)return null;
            if(mesh)
            {
                var renderer=node.GetComponent<MeshRenderer>();if(renderer==null||renderer.sharedMaterial==null)return null;
                var material=current!=null&&current.activeMaterials.ContainsKey(renderer.GetInstanceID())?CardBaseMaterial(renderer):renderer.material;
                if(material==null)return null;
                return new CardLayer{Mesh=renderer,Material=material,OriginalTexture=material.mainTexture};
            }
            var graphic=node.GetComponent<Image>();
            return graphic==null?null:new CardLayer{Graphic=graphic,OriginalImage=graphic.sprite};
        }
        internal void Write(Sprite image)
        {
            if(Graphic!=null)Graphic.sprite=image;
            else if(Material!=null)Material.mainTexture=image.texture;
            UpdateCardMaterialTexture(Mesh,Graphic);
        }
        internal void Restore(Sprite written)
        {
            if(Graphic!=null){if(Graphic.sprite==written)Graphic.sprite=OriginalImage;}
            else if(Mesh!=null&&Material!=null&&CardBaseMaterial(Mesh)==Material&&Material.mainTexture==written.texture)Material.mainTexture=OriginalTexture;
            UpdateCardMaterialTexture(Mesh,Graphic);
        }
    }
    private long cardStyleRevision=-1;
    internal void AddVisibleCardSubjects(System.Collections.Generic.IDictionary<string,string> targets)
    {
        foreach(var b in bound.Values.Where(b=>b.Slot==PresentationSlot.CardFrame&&b.Node!=null&&b.Node.gameObject.activeInHierarchy&&scopes.IsLive(b.Scope)))
        {
            if(!b.Definition.data.TryGetValue("Name",out var name)||string.IsNullOrWhiteSpace(name))name=b.Subject;
            targets[b.Subject]=name+" · "+b.Subject;
        }
    }
    private static readonly System.Reflection.FieldInfo? PrizeCardDefinition=HarmonyLib.AccessTools.Field(typeof(CardChoiceItem),"dataConfig");
    private static readonly System.Reflection.FieldInfo? SlotCardRoot=HarmonyLib.AccessTools.Field(typeof(Witch.SlotMachSlotItem),"showCardRoot");
    private static bool TryDisplayedCard(MonoBehaviour item,out DataConfig data,out Transform target)
    {
        data=null!;
        target=item.transform;
        switch(item)
        {
            case CardItem card:data=card.dataConfig;break;
            case DictItem dict:data=dict.dataConfig;break;
            case DictionaryShowItem detail:data=detail.dataConfig;break;
            case ShopItem shop when shop.ItemType=="Card":data=shop.dataConfig;target=item.transform.Find("CardItem");break;
            case SafeBoxItem safe when safe.InBackPack&&safe.ItemType!="Relic":data=safe.dataConfig;break;
            case ShowCard owned when !owned.ifEquipped:data=owned.dataConfig;break;
            case EnchCardItem enchanted:data=enchanted.dataConfig;break;
            case WarehouseItem warehouse when warehouse.ItemType=="Card":data=warehouse.dataConfig;target=item.transform.Find("CardItem");break;
            case PackShowItem pack:data=pack.dataConfig;target=item.transform.Find("CardItem");break;
            case CardChoiceItem prize:data=(DataConfig?)PrizeCardDefinition?.GetValue(prize)!;break;
            case Witch.SlotMachSlotItem slot when slot.type=="Card":
                data=slot.GetDataConfig();target=SlotCardRoot?.GetValue(slot) is GameObject own?own.transform:item.transform;
                if(target.Find("Front/background")?.GetComponent<MeshRenderer>()!=null)return false;
                break;
            case Item plain when plain.GetType()==typeof(Item)&&plain.ItemType=="Card":data=plain.dataConfig;break;
            default:return false;
        }
        return target!=null&&data?.Type==DataType.Card&&data.data!=null;
    }
    private void BindCardPage(Transform list)
    {
        foreach(var card in list.GetComponentsInChildren<DictItem>(false))
        {
            if(!card||!card.isActiveAndEnabled||card.dataConfig?.Type!=DataType.Card)continue;
            BeforeCard(card.transform);
            BindCard(card.transform,card.dataConfig,false);
        }
    }
    private void DiscoverVisibleCards(int pass)
    {
        void Offer(MonoBehaviour item)
        {
            if(item==null||!item.isActiveAndEnabled||!item.gameObject.scene.IsValid()||!item.gameObject.scene.isLoaded||
                !TryDisplayedCard(item,out var data,out var target)||!target.gameObject.activeInHierarchy||!data.data.TryGetValue("Id",out var id))return;
            if(Departing(target)||target.GetComponentInParent<CardProofView>())return;
            var icon=target.Find("Front/icon");
            string artwork=data.FaceKey("Icon")=="BackIcon"?VisualScope.BackArt(id):id;
            if(icon&&(!bound.TryGetValue((icon.GetInstanceID(),PresentationSlot.CardArtwork),out var prior)||
                !ReferenceEquals(prior.Definition,data)||prior.Subject!=artwork))
            {
                BeforeVisual(icon,PresentationSlot.CardArtwork);
                Bind(icon,null,data,artwork,PresentationSlot.CardArtwork);
            }
            var frame=target.Find("Front/FrontBack");
            if(frame==null)return;
            foreach(var slot in new[]{PresentationSlot.CardFrame,PresentationSlot.CardMaterial})
            {
                if(bound.TryGetValue((frame.GetInstanceID(),slot),out var boundCard)&&ReferenceEquals(data,boundCard.Definition))continue;
                BeforeVisual(frame,slot);Bind(frame,null,data,id,slot);
            }
        }
        if(pass==0)
        {
            foreach(var item in UnityEngine.Object.FindObjectsByType<Item>(FindObjectsInactive.Exclude,FindObjectsSortMode.None))Offer(item);
            var list=UIManager.Instance?.GetUI<DictionaryUI>("DictionaryUI")?.CardList;
            if(list!=null)foreach(var item in list.GetComponentsInChildren<DictItem>(false))Offer(item);
        }
        if(pass==1)foreach(var item in UnityEngine.Object.FindObjectsByType<CardItem>(FindObjectsInactive.Exclude,FindObjectsSortMode.None))Offer(item);
        if(pass==2)foreach(var item in UnityEngine.Object.FindObjectsByType<CardChoiceItem>(FindObjectsInactive.Exclude,FindObjectsSortMode.None))Offer(item);
        if(pass==3)foreach(var item in UnityEngine.Object.FindObjectsByType<Witch.SlotMachSlotItem>(FindObjectsInactive.Exclude,FindObjectsSortMode.None))Offer(item);
    }
    private string CardInput(Binding b,MediaService.Asset[] candidates)
    {
        if(candidates.Length==0)return string.Empty;
        // Re-resolve eligibility first. Only equal effective content can retain the current lease.
        string Signature(MediaService.Asset asset)
        {
            var value=media.ScenerySignature(asset);
            if(b.Slot==PresentationSlot.CardFrame)
            {
                var paper=media.CardPaper(b.Scope,b.Subject,asset);
                return value+"|"+(asset.PaperOnly?"paper":"frame")+"|"+
                    (!paper.IsSuccess?"unavailable":paper.Value==null?"native":media.ScenerySignature(paper.Value));
            }
            if(b.Slot!=PresentationSlot.CardMaterial)return value;
            var args=media.MaterialValueMap(b.Scope,b.Subject,asset.Id);
            if(!args.IsSuccess)return value+"|unavailable";
            return value+"|"+string.Join(",",args.Value.OrderBy(p=>p.Key,StringComparer.Ordinal)
                .Select(p=>p.Key+"="+p.Value.ToString("R",System.Globalization.CultureInfo.InvariantCulture)));
        }
        return candidates.Length==1?Signature(candidates[0]):string.Join("\n",candidates.Select(Signature));
    }
    private void PrepareCardAppearance(Binding binding,MediaService.Asset chosen,string lease,Func<bool> originalSelection,Action<bool> finished)
    {
        var front=binding.Node.parent;
        if(front==null){finished(false);return;}
        var paper=front.Find("background");
        bool mesh=paper!=null&&paper.GetComponent<MeshRenderer>()!=null;
        var layer=CardLayer.Read(binding.Node,mesh);
        var background=media.CardPaper(binding.Scope,binding.Subject,chosen);
        if(layer==null||!background.IsSuccess){finished(false);return;}
        var backing=background.Value;var paperLayer=backing!=null?CardLayer.Read(paper,mesh):null;
        if(backing!=null&&paperLayer==null){finished(false);return;}
        bool Current()=>binding.Exit==null&&binding.Lease==lease&&binding.Node!=null&&binding.Node.gameObject.activeInHierarchy&&binding.Node.parent==front&&
            owner.HasLocalPlayer&&profile==owner.LocalPlayer.Id&&scopes.IsLive(binding.Scope);
        Sprite? paperSprite=null;Sprite? frameSprite=null;
        int remaining=backing==null||chosen.PaperOnly?1:2;bool failed=false;
        void Ready(bool ok)
        {
            if(!Current()||failed)return;
            if(!ok){failed=true;if(originalSelection())finished(false);return;}
            if(--remaining!=0)return;
            if(!originalSelection())return;
            if(!layer.Original||paperLayer!=null&&!paperLayer.Original){media.Actual(binding.Scope,binding.Slot,binding.Subject,"原牌面已由其他来源更新。");return;}
            if(!chosen.PaperOnly)
            {
                layer.Write(frameSprite!);
                if(layer.Mesh!=null)binding.WrittenTexture=frameSprite!.texture;
            }
            if(paperLayer!=null)paperLayer.Write(paperSprite!);
            binding.Restore=()=>{if(!chosen.PaperOnly)layer.Restore(frameSprite!);if(paperLayer!=null)paperLayer.Restore(paperSprite!);};
            finished(true);
        }
        if(!chosen.PaperOnly)player.Probe(chosen,lease,ok=>{frameSprite=ok?player.SpriteFor(chosen):null;Ready(frameSprite!=null);});
        if(!failed&&Current()&&backing!=null)player.Probe(backing,lease,ok=>{paperSprite=ok?player.SpriteFor(backing):null;Ready(paperSprite!=null);});
    }
}
