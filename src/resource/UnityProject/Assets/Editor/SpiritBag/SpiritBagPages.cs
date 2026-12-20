using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static partial class Bag
        {
            static GameObject StatBox()
            {
                var r=Root("BattleValue",114,117);
                Frame(r);
                Art(r,"Icon",13,11,22,22);
                Label(r,"Name","",38,6,72,32,19);
                Label(r,"Value","",1,33,112,48,35,Honey,false,true);
                Label(r,"Gain","",2,80,110,31,18,Mint);
                return r.gameObject;
            }
            static GameObject Source()
            {
                var r=Root("SourceRow",588,76);
                Fill(r,Panel);
                Art(r,"Art",12,10,56,56);
                Label(r,"Name","",79,1,187,74,20,Honey,true,true,true);
                Label(r,"Values","",264,1,310,74,19,Mint,false,false,true).alignment=TMPro.TextAlignmentOptions.MidlineRight;
                return r.gameObject;
            }
            static GameObject Attributes()
            {
                var stat=Part("BattleValue",StatBox);
                var row=Part("SourceRow",Source);
                var pane=Pane("Attributes",out var head,out _);
                for(int i=0;i<5;i++)Place(head,"Stat"+i,stat,i*125,0);
                var body=Body(pane);
                var graph=Box(body,"Origins",0,0,588,434);
                Title(graph,"Heading","四项本源","",0,360);
                Fill(Box(graph,"CurrentLine",371,21,30,3),Mint);
                Label(graph,"Current","当前",409,0,51,44,19,Mint,true);
                for(int j=0;j<3;j++)Fill(Box(graph,"BaseDash"+j,473+11*j,21,7,3),Honey);
                Label(graph,"Base","未穿戴",513,0,73,44,19,Honey,true);
                Art(graph,"Chart",154,82,280,184);
                int[] x={196,411,196,0},y={44,153,260,153};
                for(int i=0;i<4;i++)
                {
                    Label(graph,"Axis"+i,"",x[i],y[i],i%2==0?196:177,39,24,Honey,false,true);
                    var cell=Box(graph,"Value"+i,i%2*300,315+i/2*56,288,49);
                    Fill(cell,Panel);
                    Label(cell,"Key","",14,0,78,49,21,Cream,true);
                    Label(cell,"Sum","",91,0,185,49,21,Mint);
                }
                var read=Box(body,"Details",0,0,588,298);
                read.gameObject.SetActive(false);
                Title(read,"Heading","出战值来源","预计出战",0);
                var eq=Box(read,"Equation",0,49,588,111);Fill(eq,Panel);
                for(int k=0;k<3;k++)
                {
                    int left=k*209;
                    Label(eq,"Label"+k,new[]{"未穿戴","装备影响","穿戴后"}[k],left,9,170,39,20,Soft);
                    Label(eq,"Value"+k,"",left,46,170,54,34,k==0?Cream:k==1?Mint:Honey,false,true);
                    if(k<2)Label(eq,"Sign"+k,k==0?"＋":"＝",left+167,30,39,50,25,Honey);
                }
                Title(read,"Related","相关本源","未穿戴 + 装备加成",169);
                for(int j=0;j<3;j++)
                {
                    var entry=Box(read,"Origin"+j,198*j,218,190,78);Fill(entry,Panel);
                    Label(entry,"Title","",1,2,188,34,20,Soft);
                    Label(entry,"Sum","",1,35,188,37,21,Mint);
                }
                var sources=Box(body,"Sources",0,444,588,730);
                Title(sources,"Heading","装备来源","本源按种族规则折算为出战值",0);
                Label(sources,"Empty","",0,57,588,59,21,Soft);
                for(int j=0;j<7;j++)Place(sources,"Item"+j,row,0,50+83*j);
                return pane.gameObject;
            }
            static void Medallion(Transform p,int x,int y,int w)
            {
                var r=Box(p,"Seal",x,y,w,w);
                Fill(r,Color.clear);
                int d=w/6;
                Art(r,"Icon",d,d,w-2*d,w-2*d);
            }
            static GameObject IntentCard()
            {
                var r=Root("IntentCard",188,326);
                Frame(r);
                Label(r,"Index","",12,8,42,31,20,Honey);
                Label(r,"Kind","",103,8,75,31,19,Mint);
                Medallion(r,53,47,82);
                Label(r,"Name","",4,134,180,43,23,Honey,false,true);
                Label(r,"Effect","",10,176,168,98,20,Cream,false,false,true);
                Fill(Box(r,"Line",13,275,162,1),C("756987"));
                Label(r,"Cost","",5,281,178,39,18,Soft);
                return r.gameObject;
            }
            static void InherentElement(Transform head)
            {
                var el=Box(head,"Element",396,0,218,117);
                Fill(Box(el,"Rule",4,22,1,73),C("6C5B77"));
                Art(el,"Icon",25,34,49,49);
                Label(el,"Caption","固有元素",95,18,108,33,19,Soft,true);
                Label(el,"Name","",95,51,112,48,23,Mint,true,true);
            }
            static GameObject Abilities()
            {
                var card=Part("IntentCard",IntentCard);
                var pane=Pane("Abilities",out var head,out _);
                var passive=Tile(head,"Passive",0,0,384,117);
                Medallion(passive,14,22,73);
                Label(passive,"Caption","当前被动",100,15,244,34,19,Soft,true);
                Label(passive,"Name","",100,46,250,57,22,Honey,true,true,true);
                Label(passive,"Arrow","›",349,31,28,55,31,Honey);
                InherentElement(head);
                var body=Body(pane);
                Title(body,"Heading","行动意图","魔能消耗 / 冷却回合",0);
                for(int i=0;i<3;i++)Place(body,"Intent"+i,card,200*i,51);
                Title(body,"PassiveHeading","被动效果","",385);
                var effect=Tile(body,"Passive",0,436,588,135);
                Medallion(effect,18,31,73);
                Label(effect,"Name","",106,10,454,36,22,Honey,true,true);
                Label(effect,"Effect","",106,48,452,77,20,Cream,true,false,true);
                return pane.gameObject;
            }
            static GameObject Choice()
            {
                var r=Root("AbilityChoice",288,94);Frame(r);
                Medallion(r,12,15,64);
                Label(r,"Name","",82,8,187,45,21,Honey,true,true,true);
                Label(r,"Cost","",82,51,194,35,18,Soft,true);
                Skin(Box(r,"Check",258,6,24,24),"Indicators/SelectedLozenge");
                return r.gameObject;
            }
            static GameObject Badge()
            {
                var r=Root("AbilityBadge",188,164);Frame(r);
                Medallion(r,58,16,72);
                Label(r,"Name","",7,89,174,48,21,Honey,false,true,true);
                Label(r,"Cost","",5,129,178,30,17,Soft);
                Skin(Box(r,"Check",154,6,24,24),"Indicators/SelectedLozenge");
                return r.gameObject;
            }
            static GameObject Comparison()
            {
                var item=Part("AbilityChoice",Choice);
                var pane=Pane("Comparison",out var head,out _);
                var body=Body(pane);
                Label(head,"Arrow","›",292,30,30,55,31,Honey);
                Title(body,"Heading","可选意图","0 项",0);
                for(int i=0;i<6;i++)Place(body,"Candidate"+i,item,i%2*300,50+i/2*104);
                var badge=Part("AbilityBadge",Badge);
                for(int i=0;i<6;i++)
                {
                    var slot=Place(body,"Badge"+i,badge,i%3*200,50+i/3*175);
                    slot.gameObject.SetActive(false);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(slot.gameObject);
                }
                var compare=Box(body,"Compare",0,267,588,201);
                Title(compare,"Heading","效果对比","",0);
                for(int k=0;k<2;k++)
                {
                    var h=Tile(head,"Skill"+k,323*k,0,291,117,false);
                    Medallion(h,10,26,64);
                    Label(h,"Caption","",83,8,204,30,18,Soft,true);
                    Label(h,"Name","",83,36,201,48,21,Honey,true,true,true);
                    Label(h,"Cost","",83,81,202,28,18,Soft,true);
                    var e=Box(compare,"Side"+k,k*300,49,288,146);
                    Fill(e,Panel);
                    Fill(Box(e,"Accent",0,0,4,146),Honey);
                    Label(e,"Label","",14,7,262,38,20,Honey,true,true);
                    Label(e,"Effect","",14,46,262,93,20,Cream,true,false,true);
                }
                return pane.gameObject;
            }
            static GameObject GearTile()
            {
                var r=Root("GearTile",89,86);
                Frame(r);
                Art(r,"Icon",10,2,69,67);
                var level=Box(r,"Level",54,2,33,23);
                Fill(level,C("131026EF"));
                Label(level,"Text","",0,0,33,23,17,Cream,false,true);
                Label(r,"Grade","",1,63,87,22,17,Honey);
                Skin(Box(r,"Mark",1,1,24,24),"Indicators/SelectedLozenge");
                return r.gameObject;
            }
            static void PageButton(Transform parent,string id,int x,bool next)
            {
                var button=Box(parent,id,x,1,48,42);
                Skin(button,next?"Inputs/StepRight":"Inputs/StepLeft").raycastTarget=true;
                ButtonAt(button);
                var arrow=Skin(Box(button,"Arrow",next?10:38,7,28,28),"Icons/ToolEntry");
                if(!next)arrow.rectTransform.localScale=new Vector3(-1,1,1);
            }
            static GameObject Equipment()
            {
                var grid=Part("GearTile",GearTile);
                var pane=Pane("Equipment",out var head,out _);
                var body=Body(pane);
                for(int i=0;i<2;i++)
                {
                    var box=Tile(head,"Gear"+i,i*322,0,292,117,false);
                    Art(box,"Art",8,11,79,79);
                    Label(box,"Grade","",0,87,98,26,16,Honey);
                    Label(box,"Caption","",98,6,185,26,18,Soft,true);
                    Label(box,"Name","",98,31,190,30,21,Honey,true,true);
                    Label(box,"Set","",98,60,188,24,17,Soft,true);
                    Label(box,"Primary","",98,83,190,28,20,Mint,true,true);
                }
                Label(head,"Arrow","›",292,29,30,56,31,Honey);
                Command(head,"Remove","卸下",497,34,101,50);
                Title(body,"Heading","可选装备","0 件",0,360);
                PageButton(body,"Previous",406,false);
                var page=Box(body,"Page",454,1,86,42);
                Skin(page,"Inputs/StepWell");
                Label(page,"Text","",0,0,86,42,20,Honey);
                PageButton(body,"Next",540,true);
                Label(body,"Empty","暂无其他可穿戴的装备",0,51,587,72,21,Soft);
                for(int i=0;i<12;i++)Place(body,"Item"+i,grid,i%6*99,50+i/6*96);
                var rolls=Box(body,"Rolls",0,243,588,190);
                for(int k=0;k<2;k++)
                {
                    var col=Box(rolls,"Group"+k,301*k,0,287,190);
                    Title(col,"Heading",k==0?"当前副属性":"候选副属性","",0,287);
                    for(int i=0;i<4;i++)
                    {
                        var entry=Box(col,"Roll"+i,0,45+i*36,287,32);
                        Fill(entry,k==0?Panel:C("302340"));
                        Label(entry,"Key","",10,0,194,32,19,Soft,true);
                        Label(entry,"Value","",197,0,80,32,19,Mint,false,true);
                    }
                }
                var detail=Box(body,"Report",0,445,588,680);
                Title(detail,"Heading","穿戴预览","下次出战生效",0);
                for(int n=0;n<10;n++)
                {
                    var cell=Box(detail,"Stat"+n,n%2*300,51+n/2*54,288,47);Fill(cell,Panel);
                    Label(cell,"Key","",12,0,114,47,20,Cream,true);
                    Label(cell,"Change","",125,0,155,47,21,Mint,false,true);
                }
                var sets=Box(detail,"Sets",0,230,588,460);
                Title(sets,"Heading","套装效果","点选查看完整效果",0);
                for(int n=0;n<5;n++)
                {
                    var entry=Tile(sets,"Set"+n,0,50+110*n,588,102);
                    Label(entry,"Name","",13,6,556,31,21,Honey,true,true);
                    Label(entry,"Description","",13,38,556,60,19,Cream,true,false,true);
                }
                return pane.gameObject;
            }
        }
    }
}
