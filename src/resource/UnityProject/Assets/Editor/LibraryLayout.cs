using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string Page = LibraryArtwork.Folder + "/Prefabs/ArchiveSearchPage.prefab";
        const string Tile = LibraryArtwork.Folder + "/Prefabs/ArchiveResultTile.prefab";
        const string Slot = LibraryArtwork.Folder + "/Prefabs/ArchiveTeamSlot.prefab";
        const string Scene = "Assets/Preview/ArchiveLayout.unity";
        const int PageSize = 6, SlotCount = 6;
        static readonly Color Wine = new Color32(120,49,42,255);
        static readonly Color Ivory = new Color32(255,240,197,255);
        static readonly Color Gold = new Color32(230,188,126,255);

        static RectTransform Top(string name,Transform parent,float x,float y,float width,float height)
        {
            var rect=Rect(name,parent,x,-y,width,height);
            rect.anchorMin=rect.anchorMax=rect.pivot=Vector2.up;
            return rect;
        }
        static TextMeshProUGUI Caption(RectTransform rect,string value,int size,Color color,bool left=false)
        {
            var text=Text(rect,value,size,left);
            text.color=color;
            text.enableAutoSizing=true;
            text.fontSizeMax=size;
            text.fontSizeMin=Math.Max(16,size-5);
            text.overflowMode=TextOverflowModes.Ellipsis;
            return text;
        }
        static Image Artwork(RectTransform rect)
        {
            var image=rect.gameObject.AddComponent<Image>();
            image.raycastTarget=false;
            image.preserveAspect=true;
            image.enabled=false;
            return image;
        }
        static void Mount(RectTransform rect)
        {
            Picture(rect,"PortraitMount",true);
            rect.GetComponent<Image>().raycastTarget=false;
        }
        static Button PaperButton(RectTransform rect,string caption,int size)
        {
            Picture(rect,"PaperField",true);
            Caption(Top("Caption",rect,6,0,rect.sizeDelta.x-12,rect.sizeDelta.y),caption,size,Ink);
            return ButtonAt(rect);
        }

        // Create only absent assets. The serialized hierarchy and its nested prefab overrides are authoritative.
        static GameObject EnsurePrefab(string path,Func<GameObject> factory)
        {
            if (!File.Exists(path))
            {
                var instance=factory();
                try
                {
                    PrefabUtility.SaveAsPrefabAsset(instance,path,out bool saved);
                    if(!saved) throw new IOException(path);
                }
                finally { Object.DestroyImmediate(instance); }
            }
            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }
        static RectTransform Nested(GameObject asset,Transform parent,string name,float x,float y)
        {
            var instance=(GameObject)PrefabUtility.InstantiatePrefab(asset,parent);
            var rect=(RectTransform)instance.transform;
            instance.name=name;
            rect.anchoredPosition=new Vector2(x,y);
            instance.SetActive(true);
            PrefabUtility.RecordPrefabInstancePropertyModifications(instance);
            PrefabUtility.RecordPrefabInstancePropertyModifications(rect);
            return rect;
        }
        static GameObject MakeTile()
        {
            var tile=Top("ArchiveResultTile",null,0,0,234,176);
            tile.gameObject.SetActive(false);
            Mount(tile);
            Artwork(Top("Portrait",tile,67,10,100,96));
            Caption(Top("Name",tile,16,104,202,32),"收藏名称",24,Ivory);
            Caption(Top("Detail",tile,22,135,190,26),"",19,Gold);
            return tile.gameObject;
        }
        static GameObject MakeSlot()
        {
            var slot=Top("ArchiveTeamSlot",null,0,0,106,106);
            slot.gameObject.SetActive(false);
            Artwork(Top("Empty",slot,0,0,106,106));
            var filled=Top("Filled",slot,0,0,106,106);
            Mount(filled);
            Artwork(Top("Portrait",filled,12,12,82,82));
            Caption(Top("Fallback",filled,9,26,88,54),"",20,Ivory);
            filled.gameObject.SetActive(false);
            return slot.gameObject;
        }
        static GameObject CreateLayout(GameObject toolbar)
        {
            var tile=EnsurePrefab(Tile,MakeTile);
            var slot=EnsurePrefab(Slot,MakeSlot);
            return EnsurePrefab(Page,()=>
            {
                var page=Rect("ArchiveSearchPage",null,0,-48,736,648);
                page.anchorMin=page.anchorMax=page.pivot=Vector2.one*.5f;
                page.gameObject.SetActive(false);
                Nested(toolbar,page,"ArchiveSearchBar",0,291);
                Caption(Top("Summary",page,5,70,435,44),"全部收藏",22,Wine,true);
                var pager=Top("Pager",page,450,70,286,44);
                PaperButton(Top("Previous",pager,0,0,92,44),"上一页",20);
                Caption(Top("Number",pager,92,0,102,44),"1 / 1",21,Ink);
                PaperButton(Top("Next",pager,194,0,92,44),"下一页",20);
                var grid=Top("Grid",page,0,120,736,362);
                for(int i=0;i<PageSize;i++) Nested(tile,grid,"Result"+i,i%3*251,-(i/3)*186);
                var empty=Caption(Top("EmptyState",page,8,240,720,96),"暂无收藏",26,Ink);
                empty.gameObject.SetActive(false);
                var strip=Top("Strip",page,0,492,736,148);
                Caption(Top("Heading",strip,5,0,720,38),"默认编队",24,Wine,true);
                for(int i=0;i<SlotCount;i++) Nested(slot,strip,"Slot"+i,i*126,-40);

                // Outside-click target belongs to the page. The two menu anchors can be moved independently.
                var options=Top("Options",page,0,68,736,580);
                options.gameObject.AddComponent<Image>().color=Color.clear;
                var dismiss=ButtonAt(options);
                dismiss.transition=Selectable.Transition.None;
                dismiss.navigation=new Navigation{mode=Navigation.Mode.None};
                foreach(var name in new[]{"Filter","Sort"})
                {
                    var list=Top(name,options,name=="Filter"?299:476,0,260,580);
                    var layout=list.gameObject.AddComponent<VerticalLayoutGroup>();
                    layout.childControlHeight=layout.childControlWidth=false;
                    layout.childForceExpandHeight=layout.childForceExpandWidth=false;
                    layout.spacing=2;
                    var template=Top("Choice",list,0,0,260,54);
                    PaperButton(template,"",22);
                    template.gameObject.SetActive(false);
                }
                options.gameObject.SetActive(false);
                return page.gameObject;
            });
        }
        static void ValidatePage(GameObject page)
        {
            if (!page || page.activeSelf || page.GetComponentsInChildren<Component>(true).Any(c=>!c))
                throw new InvalidDataException("Archive page must be inactive and have no missing scripts.");
            T Need<T>(string path) where T:Component
            {
                var t=page.transform.Find(path);
                if (!t || !t.TryGetComponent<T>(out var value)) throw new InvalidDataException(typeof(T).Name+" missing: "+path);
                return value;
            }
            Validate(Need<RectTransform>("ArchiveSearchBar").gameObject);
            foreach(string id in new[]{"Summary","Pager/Number","EmptyState","Strip/Heading"}) Need<TMP_Text>(id);
            foreach(string id in new[]{"Pager/Previous","Pager/Next","Options"}) Need<Button>(id);
            foreach(string id in new[]{"Options/Filter","Options/Sort"})
            {
                Need<VerticalLayoutGroup>(id);
                Need<Button>(id+"/Choice");
                Need<TMP_Text>(id+"/Choice/Caption");
            }
            if (Need<RectTransform>("Grid").childCount!=PageSize) throw new InvalidDataException("Unexpected results per page");
            for(int i=0;i<PageSize;i++)
            {
                var path="Grid/Result"+i;
                if(!Need<Image>(path).sprite) throw new InvalidDataException("Missing portrait mount");
                Need<Image>(path+"/Portrait"); Need<TMP_Text>(path+"/Name"); Need<TMP_Text>(path+"/Detail");
            }
            for(int i=0;i<SlotCount;i++)
            {
                var path="Strip/Slot"+i;
                Need<Image>(path+"/Empty"); Need<Image>(path+"/Filled/Portrait"); Need<TMP_Text>(path+"/Filled/Fallback");
            }
        }

        static void LayoutScene(GameObject asset)
        {
            if (File.Exists(Scene)) return;
            var mode=Application.isBatchMode ? NewSceneMode.Single : NewSceneMode.Additive;
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,mode);
            try
            {
                var canvas=new GameObject("LibraryPreview",typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(canvas,scene);
                canvas.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                var scale=canvas.GetComponent<CanvasScaler>();
                scale.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scale.referenceResolution=new Vector2(1920,1080);
                scale.matchWidthOrHeight=.5f;
                var left=Rect("Left",canvas.transform,0,0,786,827);
                left.anchorMin=left.anchorMax=left.pivot=Vector2.one*.5f;
                left.gameObject.AddComponent<Image>().color=new Color32(230,198,142,255);
                Caption(Top("Title",left,35,20,710,93),"精灵档案",38,Ink,true);
                var page=Nested(asset,left,"ArchiveSearchPage",0,-48);
                var pocket=AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Terrias/GUI/LibraryBook/Sprites/SpiritPocket.png");
                for(int i=0;i<SlotCount;i++)
                {
                    var empty=page.Find("Strip/Slot"+i+"/Empty").GetComponent<Image>();
                    empty.enabled=true;
                    empty.sprite=pocket;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(empty);
                }
                var preview=canvas.AddComponent<Aura.Gui.Preview.ArchiveLayoutPreview>();
                preview.page=page;
                if(!EditorSceneManager.SaveScene(scene,Scene))throw new IOException(Scene);
            }
            finally { if (mode==NewSceneMode.Additive) EditorSceneManager.CloseScene(scene,true); }
        }
    }
}
