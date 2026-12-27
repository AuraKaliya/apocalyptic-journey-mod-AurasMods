#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Aura.Gui.Preview
{
    public sealed partial class SolarPreparationPreview
    {
        const int PacksPerPage=8;
        // Only the editor supplies substitute pictures for the formal bindings.
        public Sprite ReferenceArt(string key)
        {
            string id=key.Substring(key.IndexOf('/')+1);
            if(key.StartsWith("CardPack/",StringComparison.Ordinal))return Cover(data.packs.Single(p=>p.id==id));
            if(key.StartsWith("Card/",StringComparison.Ordinal))
                return CardArt(data.cards.Single(c=>c.id==id||"Terrias_terrias_"+c.id==id));
            if(key.StartsWith("Blessing/",StringComparison.Ordinal))return Blessing(id);
            if(key.StartsWith("Career/",StringComparison.Ordinal))return ImageFile(Path.Combine(Art,"Resources/Characters/Wuna/Avatar.png"));
            if(key=="Portrait")return ImageFile(Path.Combine(Art,"Resources/Characters/Wuna/CareerPortrait.png"));
            if(key=="Dialogue")return ImageFile(Path.Combine(Art,"ModResource/Images/Dialogue/WuNa.png"));
            throw new InvalidDataException("Unexpected solar preview image "+key);
        }
        int packPage;
        Pack packFilter;

        // Use the preview's local snapshot. This picker never changes the preparation lobby.
        void LoadPacks(string[] prepared)
        {
            packPage=0;packFilter=null;
            var ids=new[]{data.modePack}.Concat(prepared).Distinct(StringComparer.OrdinalIgnoreCase);
            data.packs=ids.Select(id=>data.packs.FirstOrDefault(p=>string.Equals(p.id,id,StringComparison.OrdinalIgnoreCase)))
                .Where(p=>p!=null).ToArray();
            data.cards=data.cards.Where(c=>data.packs.Any(p=>p.id==c.pack))
                .GroupBy(c=>c.id,StringComparer.Ordinal).Select(g=>g.First()).ToArray();
        }
        string PackHint()
        {
            if(packFilter!=null)return packFilter.id==data.modePack?"日耀回忆默认卡包":"备战已选卡包";
            int more=data.packs.Count(p=>p.id!=data.modePack);
            return more==0?"日耀：烬冠天幕":$"日耀包 ＋ {more} 个备战卡包";
        }
        Sprite Cover(Pack pack)
        {
            if(pack==null)return Core("Decorations/Sprites/AstralDial");
            return ImageFile(pack.id==data.modePack
                ?Path.Combine(Art,"ModResource/Images/CardPack",pack.cover+".png")
                :Path.Combine(GameArt,"Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/卡包封面",pack.cover+".png"));
        }
        void OpenPicker()
        {
            int active=Array.IndexOf(data.packs,packFilter)+1;
            packPage=active/PacksPerPage;
            Overlay("PackPicker");
            PaintPicker();
            EventSystem.current?.SetSelectedGameObject(At(window,"PackPicker/Dialog/Item"+active%PacksPerPage).gameObject);
        }
        void ClosePicker()
        {
            Overlay(null);
            EventSystem.current?.SetSelectedGameObject(At(window,"Deck/Pack").gameObject);
        }
        void PaintPicker()
        {
            var dialog=At(window,"PackPicker/Dialog");
            Pager(dialog,PacksPerPage,data.packs.Length+1,ref packPage,d=>{packPage+=d;PaintPicker();},
                $"共 {data.packs.Length} 个卡包","备战选包保持不变");
            for(int i=0;i<PacksPerPage;i++)
            {
                int index=packPage*PacksPerPage+i;
                var tile=At(dialog,"Item"+i);
                tile.gameObject.SetActive(index<=data.packs.Length);
                if(index>data.packs.Length)continue;
                var pack=index==0?null:data.packs[index-1];
                int count=pack==null?data.cards.Length:data.cards.Count(c=>c.pack==pack.id);
                bool selectedPack=pack==packFilter;
                Select(dialog,tile.name,selectedPack);
                var art=Cover(pack);
                Show(tile,"Cover",art);
                Write(tile,"Name",pack?.name??"全部卡包",selectedPack?Gold:Ivory);
                Write(tile,"Source",pack==null?"合并查看":pack.id==data.modePack?"日耀回忆":"备战已选",Muted);
                Write(tile,"Count",$"{count} 种",selectedPack?Green:Gold);
                Click(dialog,tile.name,()=>{
                    if(pack!=packFilter){packFilter=pack;page=0;PaintDeck();}
                    ClosePicker();
                });
            }
        }
    }
}
#endif
