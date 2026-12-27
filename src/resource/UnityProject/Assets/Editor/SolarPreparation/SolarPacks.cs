using UnityEngine;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static partial class Bag
        {
            internal static partial class Solar
            {
                const int SearchWidth=258,CostX=558,CostsWidth=590;
                static void PackFilter(Transform deck)
                {
                    var r=Command(deck,"Pack","全部卡包",270,0,276,58);
                    var label=(RectTransform)r.Find("Label");
                    label.anchoredPosition=new Vector2(12,-1);
                    label.sizeDelta=new Vector2(222,56);
                    Label(r,"Arrow","▾",230,0,36,56,23,Amber);
                }
                static GameObject PackPicker()
                {
                    var root=Root("PackPicker",1896,1056);
                    Fill(root,C("030318CF")).raycastTarget=true;
                    var panel=Box(root,"Dialog",416,158,1064,740);
                    Skin(panel,"Surfaces/WindowField").raycastTarget=true;
                    Add(panel,"Frame",0,0,1064,740,"Frames/WindowFrame");
                    Heading(panel,"筛选卡包",50,33,796);
                    Command(panel,"Close","返回",873,32,142,54);
                    Left(panel,"Note","只筛选可选卡牌，保留右侧已选牌组。",53,87,936,44,21,Dim);
                    for(int i=0;i<8;i++)
                    {
                        var tile=Tile(panel,"Item"+i,50+i%2*492,150+i/2*127,472,113);
                        Icon(tile,"Cover",16,11,93,91);
                        Left(tile,"Name","",125,13,324,45,26,Light,true);
                        Left(tile,"Source","",125,58,209,40,20,Dim);
                        Right(tile,"Count","",338,58,109,40,21,Amber);
                    }
                    Pager(panel,663,964);
                    ((RectTransform)panel.Find("Pages")).anchoredPosition=new Vector2(50,-663);
                    return root.gameObject;
                }
                static void AddPicker(Transform window)=>Hide(Place(window,"PackPicker",Piece("PackPicker",PackPicker),0,0));
            }
        }
    }
}
