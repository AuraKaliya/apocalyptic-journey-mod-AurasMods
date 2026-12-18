using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        static void CheckDetails(Camera camera,Canvas canvas,string sample,RectTransform root,Dictionary<string,RectTransform> views,bool compact=false)
        {
            void Require(bool pass,string message)
            {
                if(!pass)throw new InvalidDataException(sample+" "+root.rect.size+" "+message);
            }
            void Verify(Texture2D pixels)
            {
                Require(root.childCount>=2,"missing body");
                var panels=root.Cast<RectTransform>().Where(r=>!r.TryGetComponent<LayoutElement>(out var cell)||!cell.ignoreLayout).ToArray();
                var header=panels[0];
                var body=panels[1];
                Require(body.rect.height>240,"insufficient workspace "+body.rect);
                float Bottom(RectTransform r)=>root.InverseTransformPoint(r.TransformPoint(r.rect.min)).y;
                float Top(RectTransform r)=>root.InverseTransformPoint(r.TransformPoint(r.rect.max)).y;
                Require(Bottom(header)>=Top(body)-1,"header overlapped body");
                if(panels.Length==3)Require(Bottom(body)>=Top(panels[2])-1,"footer overlapped body");
                if(OpeningSample(sample))VerifyOpeningSheet(sample,body,views,Require);
                foreach(var panes in root.GetComponentsInChildren<DetailPanes>())
                {
                    var left=(RectTransform)panes.transform.GetChild(0);
                    var right=(RectTransform)panes.transform.GetChild(1);
                    var space=(RectTransform)panes.transform;
                    float gap=space.InverseTransformPoint(right.TransformPoint(right.rect.min)).x-
                        space.InverseTransformPoint(left.TransformPoint(left.rect.max)).x;
                    Require(gap>=15||Bottom(left)>=Top(right)+15,"overlapping panes");
                    if(gap>=15)Require(Math.Abs(left.rect.width-(space.rect.width-panes.Gap)*panes.Ratio)<2,"pane ratio");
                    if(views.TryGetValue("Media",out var media)&&space.rect.width>=840)
                        Require(media.rect.height>320&&media.rect.width>Mathf.Min(left.rect.width,right.rect.width),"preview remained a thumbnail");
                }
                foreach(var grid in root.GetComponentsInChildren<DetailGridLayout>())
                {
                    var tiles=grid.transform.Cast<RectTransform>().Where(r=>r.gameObject.activeSelf).ToArray();
                    var area=(RectTransform)grid.transform;
                    bool checks=grid.GetComponentsInChildren<CommonSkin>().Any(s=>s.Face==ControlFace.Check);
                    Require(tiles.Length>0&&area.rect.height>=(checks?CommonSkin.Standard:160),"empty grid");
                    if(checks)Require(tiles.All(t=>t.rect.height>=CommonSkin.Small),"checkbox hit area");
                    else if(tiles[0].TryGetComponent<DetailCard>(out _)&&root.rect.width>=1400)
                    {
                        var viewport=grid.GetComponentInParent<ScrollRect>().viewport;
                        Require(Bottom(tiles.Last())>=Bottom(viewport)-1,"page cut through a card");
                    }
                    for(int i=0;i<tiles.Length;i++)
                    {
                        var tile=tiles[i];
                        Require(tile.rect.width>=Mathf.Min(grid.Minimum,area.rect.width)-1,"unreadable tile "+tile.rect);
                        Require(Bottom(tile)>=Bottom(area)-1,"grid height clipped a tile");
                        foreach(var cell in tile.GetComponentsInChildren<Image>())
                        {
                            if(!cell.transform.Find("Busy")||!DetailLayout.IsTileAction(cell.transform))continue;
                            Require(cell.sprite==null,"preview applied a second button frame to "+cell.name);
                            if(cell.TryGetComponent<CommonSkin>(out var skin)&&skin.Face==ControlFace.DetailEntry)
                            {
                                Require(Mathf.Abs(cell.rectTransform.rect.width-tile.rect.width)<1&&
                                    Mathf.Abs(cell.rectTransform.rect.height-tile.rect.height)<1,"partial card action");
                                var caption=(RectTransform)cell.transform.Find("Label");
                                var start=caption.anchoredPosition;
                                skin.Paint(skin.Selected,true,false,true,false);
                                Require(caption.anchoredPosition==start,"hover moved the caption");
                                skin.Paint(skin.Selected,false,false,false,false);
                            }
                            var text=cell.GetComponentInChildren<TMPro.TMP_Text>();
                            text.ForceMeshUpdate();
                            Require(text.textBounds.size.y<=cell.rectTransform.rect.height+2&&
                                text.textBounds.size.x<=cell.rectTransform.rect.width+2,"caption overflow "+cell.name);
                        }
                        if(i>0)Require(tile.anchoredPosition.x>tiles[i-1].anchoredPosition.x||
                            Top(tile)<=Bottom(tiles[i-1])-15,"overlapping tiles");
                    }
                }
            }
            foreach(var pixels in new[]{new Vector2Int(1920,1080),new Vector2Int(1280,720),new Vector2Int(2520,1080)})
            {
                if(sample=="CustomStartCards"&&Aura.Core.Api.GUI.InventoryCell.Compact(pixels.x,pixels.y)!=compact)continue;
                float scale=Mathf.Sqrt((pixels.x/1920f)*(pixels.y/1080f));
                canvas.scaleFactor=scale;
                root.sizeDelta=new Vector2(pixels.x,pixels.y)/scale-Vector2.one*28;
                if(views.TryGetValue("ResourceGrid",out var gallery))
                {
                    int capacity=DetailGridLayout.PageSize(root.sizeDelta+Vector2.one*28,false);
                    for(int i=0;i<gallery.childCount;i++)gallery.GetChild(i).gameObject.SetActive(i<capacity);
                    if(views.TryGetValue("ResourcePage",out var page))
                        page.GetComponentInChildren<Text>(true).text="1 / "+Mathf.CeilToInt(24f/capacity);
                }
                Render(camera,canvas,pixels.x==1920?sample:sample+"-"+pixels.x+"x"+pixels.y,pixels.x,pixels.y,Verify);
            }
            // Narrow detached host: force a column-count change without replacing the view.
            root.sizeDelta=new Vector2(780,1080);
            Render(camera,canvas,null,1280,1080,Verify);
        }
    }
}
