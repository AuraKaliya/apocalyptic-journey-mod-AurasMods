using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Presentation;
using Aura.Gui.Preview;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        // Rebind the same released instance using the exact commands and resolved addresses from the host test.
        static void CaptureHousePanel(Canvas canvas,FamiliarHousePreview demo)
        {
            var folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/FamiliarHouseLive"));
            var frames=JsonUtility.FromJson<BagFrames>(File.ReadAllText(Path.Combine(folder,"views.json"))).frames;
            var bytes=File.ReadAllBytes(HousePackage);
            CheckHousePackage(bytes);
            var bundle=AssetBundle.LoadFromMemory(bytes);
            GameObject view=null;
            try
            {
                demo.window.gameObject.SetActive(false);
                var symbols=bundle.LoadAssetWithSubAssets<Sprite>(HousePalette).ToDictionary(s=>s.name);
                var drawings=Illustrations();
                var placements=bundle.LoadAsset<TextAsset>(HouseBounds);
                view=Object.Instantiate(bundle.LoadAsset<GameObject>(HouseMaster),canvas.transform,false);
                demo.LocalLabels(view.transform);
                var surface=view.AddComponent<PanelSurface>();
                surface.Initialize(null,_=>{},placements,true,s=>throw new InvalidDataException(s));
                Sprite SpriteAt(string path)
                {
                    var sprite=demo.LiveArtwork(path);
                    if(!sprite)throw new InvalidDataException("Missing house artwork "+path);
                    return sprite;
                }
                Sprite Resource(string address)=>SpriteAt(address switch{
                    "Terrias/Archive.StarClayTrait"=>Path.Combine(BagSource,"ModResource/Images/Buff/Loneer/renkui_1.png"),
                    "Terrias/Archive.DuskTrait"=>Path.Combine(BagSource,"ModResource/Images/Buff/Terrias/huanghun_1.png"),
                    "Terrias/Archive.SandroneCatTrait"=>Path.Combine(BagSource,"ModResource/Images/Buff/GenshinImpact/哥！伦！比！娅！.png"),
                    _=>Path.Combine(HostReference.Assets,"GameResources",address+".png")
                });
                foreach(var frame in frames)
                {
                    if(frame.prefab!=HouseMaster)throw new InvalidDataException(frame.prefab);
                    var poses=frame.poses.ToDictionary(p=>p.key,p=>p.subject);
                    PanelPose PoseOf(string key)
                    {
                        if(poses[key]=="")return new PanelPose(new[]{symbols["Glyph8"]});
                        var sprite=demo.LivePortrait(drawings[poses[key]],poses[key].StartsWith("game:",StringComparison.Ordinal));
                        return PanelPose.Illustration(poses[key],sprite);
                    }
                    void Capture(int width,int height)
                    {
                        string name=frame.name+(width==1600?"":"-"+width+"x"+height);
                        Render(canvas,width,height,"FamiliarHouseLive/"+name,()=>{
                            canvas.scaleFactor=Mathf.Min(width/1850f,height/1020f);
                            Canvas.ForceUpdateCanvases();
                            string clicked=null;
                            surface.Bind(frame.parts,key=>symbols[key],Resource,PoseOf,(_,key)=>clicked=key,change:(key,value)=>clicked=key);
                            Canvas.ForceUpdateCanvases();
                            CheckPanelTags(view,frame.parts);
                            foreach(var t in view.GetComponentsInChildren<TMP_Text>(true))
                            {
                                var label=t.transform.Find("LocalFont").GetComponent<Text>();
                                label.supportRichText=t.richText;
                                label.text=t.richText?t.text.Replace("<nobr>","").Replace("</nobr>",""):t.text;
                                label.color=t.color;
                                if(t.name is "Story" or "Description" or "Effect" or "Text" or "Body")
                                {label.resizeTextForBestFit=false;label.lineSpacing=1.07f;}
                                if(t.GetComponentInParent<TMP_InputField>(true) is {} field)
                                {
                                    label.resizeTextForBestFit=false;label.fontSize=Mathf.RoundToInt(t.fontSize);
                                    label.alignment=TextAnchor.MiddleLeft;label.horizontalOverflow=HorizontalWrapMode.Overflow;
                                    label.text=field.textComponent==t?field.text:field.text.Length==0?t.text:"";
                                }
                            }
                            foreach(var part in frame.parts.Where(p=>p.Type==PanelSheet.Kind.Portrait))
                            {
                                var area=view.transform.Find(part.Path);
                                var sprite=area.Find("BoundPortrait").GetComponent<Image>();
                                if(!sprite.sprite||!sprite.enabled||!area.GetComponent<RectMask2D>())
                                    throw new InvalidDataException(name+" missing portrait at "+part.Path);
                                if(part.Path.StartsWith("Selection/Room/",StringComparison.Ordinal)&&poses[part.Key].Length!=0)
                                {
                                    bool native=poses[part.Key].StartsWith("game:",StringComparison.Ordinal);
                                    if(native&&sprite.sprite.rect.width>=sprite.sprite.texture.width)
                                        throw new InvalidDataException("Expected a native preparation slice "+part.Key);
                                    bool fade=native&&part.Key!="Partner_10004";
                                    if((sprite.TryGetComponent<PlatformFade>(out var soft)&&soft.enabled)!=fade)
                                        throw new InvalidDataException("Wrong platform fade "+part.Key);
                                }
                            }
                            foreach(var scroll in view.GetComponentsInChildren<ScrollRect>())
                            {
                                if(!scroll.viewport.GetComponent<RectMask2D>()||scroll.content.rect.width>scroll.viewport.rect.width+1)
                                    throw new InvalidDataException(name+" unbounded viewport "+scroll.name);
                                if(scroll.content.rect.height>scroll.viewport.rect.height+2&&scroll.verticalScrollbar&&
                                   !scroll.verticalScrollbar.gameObject.activeSelf)throw new InvalidDataException(name+" missing scroll handle");
                            }
                            bool modal=view.transform.Find("Overlay").gameObject.activeInHierarchy;
                            if(frame.name=="Guide")
                            {
                                var list=view.transform.Find("Overlay/Guide/List/Scroll").GetComponent<ScrollRect>();
                                var chosen=list.content.Cast<Transform>().Single(t=>t.gameObject.activeInHierarchy&&
                                    t.GetComponent<Image>().sprite==symbols["CandidateSelected"]);
                                var area=(RectTransform)chosen;
                                var center=list.viewport.InverseTransformPoint(area.TransformPoint(area.rect.center));
                                if(!list.viewport.rect.Contains(center))throw new InvalidDataException("Selected blessing outside viewport");
                            }
                            if(frame.name=="PagedRoom")
                            {
                                foreach(var key in new[]{"Previous","Next"})
                                {
                                    var tab=(RectTransform)view.transform.Find("Selection/"+key);
                                    if(((RectTransform)tab.Find("Rim")).rect.width>tab.rect.width+1)
                                        throw new InvalidDataException("Pager border overlaps "+key);
                                }
                            }
                            if(view.transform.Find("Title/Close").GetComponent<Button>().IsInteractable()==modal)
                                throw new InvalidDataException(name+" modal did not own input");
                            foreach(var part in frame.parts.Where(p=>p.Type==PanelSheet.Kind.Button&&p.Enabled))
                            {
                                if(modal!=part.Path.StartsWith("Overlay/",StringComparison.Ordinal))continue;
                                var button=view.transform.Find(part.Path).GetComponent<Button>();
                                if(!button.isActiveAndEnabled||!button.IsInteractable()||!button.targetGraphic.raycastTarget)
                                    throw new InvalidDataException(name+" disabled "+part.Path);
                                clicked=null;button.onClick.Invoke();
                                if(clicked!=part.Key)throw new InvalidDataException(name+" stale command "+part.Key);
                            }
                        });
                    }
                    Capture(1600,900);
                    if(frame.name is "Home" or "Roster" or "Blessings")Capture(1262,704);
                    if(frame.name=="Guide")Capture(1024,768);
                    if(frame.name=="Rebirth")Capture(2520,1080);
                }
                Debug.Log("[LibraryGUI] FamiliarHouse released panel and "+frames.Length+" runtime states passed.");
            }
            finally{if(view)Object.DestroyImmediate(view);bundle.Unload(true);}
        }
    }
}
