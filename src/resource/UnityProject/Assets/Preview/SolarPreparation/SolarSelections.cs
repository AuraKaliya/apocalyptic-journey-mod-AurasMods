#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public sealed partial class SolarPreparationPreview
    {
        void Pager(Transform p,int size,int count,ref int index,Action<int> change,string text,string hint)
        {
            int pages=Math.Max(1,(count+size-1)/size);
            index=Math.Clamp(index,0,pages-1);
            var nav=At(p,"Pages");
            Write(nav,"Total",text);
            Write(nav,"Hint",hint);
            Write(nav,"Number",$"{index+1} / {pages}");
            Active(nav,"Number",pages>1);
            Active(nav,"Prev",pages>1);
            Active(nav,"Next",pages>1);
            Write(nav,"Prev/Label","‹",index>0?Gold:Hue("82788D"));
            Write(nav,"Next/Label","›",index+1<pages?Gold:Hue("82788D"));
            Click(nav,"Prev",()=>change(-1),index>0);
            Click(nav,"Next",()=>change(1),index+1<pages);
        }
        void Quantity(Choice item,int delta)
        {
            if(item.copies+delta<0||Cards+delta>11)return;
            lastCard=item;item.copies+=delta;Paint();
        }
        void PaintDeck()
        {
            var r=At(window,"Deck");
            Active(r,"Search/Clear",search.text.Length>0);
            Command(r,"Pack",packFilter!=null);
            Write(r,"Pack/Label",packFilter?.name??"全部卡包",packFilter==null?Ivory:Gold);
            for(int i=0;i<5;i++)
            {
                int ix=i;
                string key="Costs/Item"+i;
                Command(r,key,i==filter);
                Click(r,key,()=>{filter=ix;page=0;PaintDeck();});
            }
            var matches=data.cards.Where(c=>(packFilter==null||packFilter.id==c.pack)
                &&(filter==0||Math.Min(c.cost,3)==filter-1)
                &&c.name.IndexOf(search.text.Trim(),StringComparison.OrdinalIgnoreCase)>=0).ToArray();
            Pager(r,10,matches.Length,ref page,d=>{page+=d;PaintDeck();},$"共 {matches.Length} 种卡牌",PackHint());
            Active(r,"Empty",matches.Length==0);
            for(int i=0;i<10;i++)
            {
                var tile=At(r,"Card"+i);
                var item=matches.ElementAtOrDefault(page*10+i);
                tile.gameObject.SetActive(item!=null);
                visible.Remove(tile);
                if(item==null)continue;
                visible[tile]=item;
                TileFace(tile,item,lastCard==item);
                Click(r,tile.name,()=>{if(Cards==11)Details(item,tile.gameObject);else Quantity(item,1);});
            }
            var basket=At(r,"Selection");
            Write(basket,"Heading/Count",$"{Cards} / 11 张",Cards==11?Green:Gold);
            var totals=Enumerable.Range(0,4).Select(k=>data.cards.Where(c=>Math.Min(c.cost,3)==k).Sum(c=>c.copies)).ToArray();
            for(int i=0;i<4;i++)
            {
                var root=At(basket,"Costs/Fee"+i);
                int height=Mathf.RoundToInt(27f*totals[i]/Math.Max(totals.Max(),1));
                var bar=At(root,"Bar");
                bar.anchoredPosition=new Vector2(19,height-54);Height(bar,height);
                var t=Write(root,"Count",totals[i],totals[i]>0?Ivory:Muted);
                t.rectTransform.anchoredPosition=new Vector2(0,height-24);
            }
            var chosenCards=data.cards.Where(c=>c.copies>0).ToArray();
            Active(basket,"EmptyArt",Cards==0);Active(basket,"Empty",Cards==0);
            if(Cards==0)Show(basket,"EmptyArt",Core("Decorations/Sprites/AstralDial")).color=Hue("FFD99C84");
            for(int i=0;i<11;i++)
            {
                var row=At(basket,"Row"+i);
                row.gameObject.SetActive(i<chosenCards.Length);
                if(!row.gameObject.activeSelf)continue;
                var c=chosenCards[i];
                Active(row,"Selected",lastCard==c);
                Show(row,"Info/Icon",CardArt(c));
                Write(row,"Info/Name",c.name);
                Write(row,"Info/Cost",c.cost+" 费");
                Write(row,"Number",c.copies);
                Click(row,"Info",()=>Details(c,row.Find("Info").gameObject));
                Click(row,"Minus",()=>Quantity(c,-1));
                Click(row,"Plus",()=>Quantity(c,1),Cards<11);
                Write(row,"Plus/Label","＋",Cards<11?Gold:Hue("82788D"));
            }
        }
        void PaintOrigins()
        {
            var root=At(window,"Origins");
            var block=At(root,"Distribution");
            Write(root,"Figure/Caption","主本源  魔力　　副本源  感知");
            Write(block,"Heading/Count",$"剩余 {50-Points} / 50 点",Points==50?Green:Gold);
            Click(block,"Reset",()=>{foreach(var o in data.origins)o.add=0;Paint();},Points!=0);
            for(int i=0;i<4;i++)
            {
                int index=i;
                var origin=data.origins[i];
                var row=At(block,"Row"+i);var info=At(row,"Details");
                var track=At(info,"Track");
                var color=Hue(origin.color);
                Show(info,"Icon",Blessing(origin.milestones[0]));
                Write(info,"Title",origin.name,selected==i?Gold:Ivory);
                Write(info,"Base","初始 "+origin.value);
                Write(info,"Bonus","＋"+origin.add);
                Write(info,"Value",origin.Total+" / "+origin.max);
                var add=At(track,"Added");
                add.GetComponent<Image>().color=color;
                add.sizeDelta=new Vector2(660f*origin.Total/origin.max,11);
                At(track,"Current").sizeDelta=new Vector2(660f*origin.value/origin.max,11);
                for(int j=0;j<4;j++)
                {
                    int threshold=10*(j+1);
                    var mark=At(track,"Threshold"+j);
                    mark.gameObject.SetActive(threshold<=origin.max);
                    if(!mark.gameObject.activeSelf)continue;
                    mark.anchoredPosition=new Vector2(660f*threshold/origin.max-9,3);
                    var tint=origin.Total>=threshold?Gold:Hue("8F89AD");
                    Write(mark,"Point",threshold,tint);
                    mark.Find("Gem").GetComponent<Image>().color=tint;
                }
                void Change(int amount)
                {
                    selected=index;
                    origin.add+=Math.Clamp(amount,-origin.add,Math.Min(origin.max-origin.Total,50-Points));
                    Paint();
                }
                Click(row,"Details",()=>{selected=index;PaintOrigins();});
                bool more=origin.Total<origin.max&&Points<50;
                Click(row,"Minus",()=>Change(-1),origin.add>0);
                Click(row,"Plus",()=>Change(1),more);
                Click(row,"More",()=>Change(5),more);
                Write(row,"Minus/Label","－1",origin.add>0?Gold:Muted);
                Write(row,"Plus/Label","＋1",more?Gold:Muted);
                Write(row,"More/Label","＋5",more?Gold:Muted);
            }
            var rewards=At(block,"Rewards");
            var stat=data.origins[selected];
            Write(rewards,"Note",stat.name+"达到对应数值时获得，不占开局祝福名额。");
            for(int i=0;i<4;i++)
            {
                var bonus=At(rewards,"Bonus"+i);
                bonus.gameObject.SetActive(i<stat.milestones.Length);
                if(!bonus.gameObject.activeSelf)continue;
                int need=(i+1)*10;
                bool earned=stat.Total>=need;
                Show(bonus,"Icon",Blessing(stat.milestones[i])).color=earned?Color.white:Hue("8E82A8AC");
                Write(bonus,"Name",stat.milestones[i],earned?Ivory:Muted);
                Write(bonus,"Condition",need+" 点"+(earned?" · 已达到":" · 未达到"),earned?Green:Muted);
            }
        }
        void PaintGifts()
        {
            var r=At(window,"Blessings");
            var side=At(r,"Selection");
            Write(side,"Heading/Count",$"{Gifts} / 15 份",Gifts==15?Green:Gold);
            for(int i=0;i<4;i++)
            {
                int ix=i;
                string key="Tiers/Item"+i;
                Command(r,key,rank==i);
                Write(r,key+"/Label",$"{Tier[i]}　{Chosen(i)} / {Limits[i]}",rank==i?Gold:Ivory);
                Click(r,key,()=>{rank=ix;blessingPage=0;Paint();});
                var tier=At(side,"Tier"+i);
                Write(tier,"Count",$"{Chosen(i)} / {Limits[i]}",Chosen(i)==Limits[i]?Green:Muted);
                var list=GiftsAt(i).SelectMany(c=>Enumerable.Repeat(c,c.copies)).ToArray();
                for(int j=0;j<Limits[i];j++)
                {
                    var slot=At(tier,"Slot"+j);
                    var item=list.ElementAtOrDefault(j);
                    Active(slot,"Art",item!=null);
                    if(item!=null)Show(slot,"Art",Blessing(item.name));
                    Write(slot,"Name",item?.name??"待选",item==null?Muted:Ivory);
                    Click(tier,slot.name,()=>{rank=ix;blessingPage=0;if(item!=null)item.copies--;Paint();});
                }
            }
            var pool=GiftsAt(rank).ToArray();
            Pager(r,8,pool.Length,ref blessingPage,d=>{blessingPage+=d;PaintGifts();},$"共 {pool.Length} 种{Tier[rank]}祝福","右键查看详情");
            for(int i=0;i<8;i++)
            {
                var tile=At(r,"Gift"+i);
                visible.Remove(tile);
                var c=pool.ElementAtOrDefault(blessingPage*8+i);
                tile.gameObject.SetActive(c!=null);
                if(c==null)continue;
                visible[tile]=c;
                Select(r,tile.name,c.copies>0);
                Show(tile,"Art",Blessing(c.name));
                Write(tile,"Name",c.name);
                Write(tile,"Count",c.copies==0?"":"已选 ×"+c.copies);
                Write(tile,"Description",c.text);
                Click(r,tile.name,()=>{if(Chosen(rank)<Limits[rank]){c.copies++;Paint();}else Details(c,tile.gameObject);});
            }
        }
        void PaintReview()
        {
            var r=At(window,"Review");
            for(int i=0;i<3;i++)
            {
                int ix=i;
                Active(r,Pages[i]+"/Edit",!Frozen);
                Click(r,Pages[i]+"/Edit",()=>Go(ix),!Frozen);
            }
            Write(r,"Origins/Heading/Count",Points+" 点",Green);
            Write(r,"Deck/Heading/Count",Cards+" 张",Green);
            Write(r,"Blessings/Heading/Count",Gifts+" 份",Green);
            for(int i=0;i<4;i++)
            {
                var row=At(r,"Origins/Row"+i);
                var origin=data.origins[i];
                Show(row,"Icon",Blessing(origin.milestones[0]));
                Write(row,"Name",origin.name);
                Write(row,"Delta","＋"+origin.add);
                Write(row,"Value",origin.Total+" / "+origin.max);
                var chosen=GiftsAt(i).SelectMany(c=>Enumerable.Repeat(c,c.copies)).ToArray();
                for(int j=0;j<Limits[i];j++)
                {
                    var slot=At(r,"Blessings/Tier"+i+"/Slot"+j);
                    slot.gameObject.SetActive(j<chosen.Length);
                    if(j>=chosen.Length)continue;
                    Show(slot,"Icon",Blessing(chosen[j].name));Write(slot,"Name",chosen[j].name);
                }
            }
            var cards=data.cards.Where(c=>c.copies>0).ToArray();
            for(int i=0;i<11;i++)
            {
                var row=At(r,"Deck/Row"+i);
                row.gameObject.SetActive(i<cards.Length);
                if(i>=cards.Length)continue;
                var c=cards[i];
                Show(row,"Icon",CardArt(c));
                Write(row,"Cost",c.cost+" 费");Write(row,"Name",c.name);Write(row,"Copies","× "+c.copies);
            }
        }
    }
}
#endif
