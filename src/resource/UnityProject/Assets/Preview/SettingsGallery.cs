#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{

public sealed partial class ComponentPreview
{
    [Serializable] private sealed class DirectoryData {public string initial="";public Category[] categories=Array.Empty<Category>();}
    [Serializable] private sealed class Category {public string id="",title="",icon="";public Group[] groups=Array.Empty<Group>();}
    [Serializable] private sealed class Group {public string title="";public Entry[] items=Array.Empty<Entry>();}
    [Serializable] private sealed class Entry {public string key="",title="";}
    private GameObject settingsPage;
    private Font settingsFont;

    private void ShowSettings()
    {
        string source=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../Mods/AuraTools/Tools/Settings/Directory.json"));
        var data=JsonUtility.FromJson<DirectoryData>(File.ReadAllText(source));
        string key=sample==Sample.AdventureSettings?"adventure":sample==Sample.DiagnosticSettings?"advanced":data.initial;
        var current=data.categories.First(c=>c.id==key);
        if(!settingsFont)settingsFont=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","SimHei"},36);
        var gold=new Color32(232,214,162,255);
        var dark=new Color32(13,11,50,255);
        var fill=new Color32(32,28,56,255);
        RectTransform Box(Transform parent,string id,int x,int y,int width,int height)
        {
            var obj=new GameObject(id,typeof(RectTransform)){hideFlags=HideFlags.DontSave};
            var rect=(RectTransform)obj.transform;rect.SetParent(parent,false);rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
            rect.anchoredPosition=new Vector2(x,-y);rect.sizeDelta=new Vector2(width,height);return rect;
        }
        void Paint(RectTransform rect,Color color)=>rect.gameObject.AddComponent<Image>().color=color;
        void Caption(RectTransform parent,string text,int size,Color color)
        {
            var rect=Box(parent,"Label",8,0,(int)parent.rect.width-16,(int)parent.rect.height);
            var label=rect.gameObject.AddComponent<Text>();label.font=settingsFont;label.text=text;label.color=color;label.fontSize=size;
            label.alignment=TextAnchor.MiddleLeft;label.raycastTarget=false;
        }
        var root=Box(transform,"Settings",0,0,962,874);settingsPage=root.gameObject;
        root.anchorMin=root.anchorMax=root.pivot=new Vector2(.5f,.5f);root.anchoredPosition=Vector2.zero;
        Paint(root,gold);Paint(Box(root,"Surface",3,3,956,868),dark);
        Caption(Box(root,"Categories",17,18,233,45),"工具分类",22,gold);
        int y=70;
        foreach(var category in data.categories)
        {
            var row=Box(root,category.id,17,y,235,48);
            if(category==current)Paint(row,fill);
            var icon=Box(row,"Icon",7,12,24,24).gameObject.AddComponent<RawImage>();
            const string provider="AuraTools/Gui.";
            string file=category.icon.StartsWith(provider,StringComparison.Ordinal)
                ?"Assets/AuraTools/GUI/Icons/"+category.icon.Substring(provider.Length)
                :"Assets/Core/GUI/Settings/Icons/"+category.icon;
            icon.texture=AssetDatabase.LoadAssetAtPath<Texture2D>(file+".png");icon.color=gold;
            Caption(Box(row,"Name",35,0,198,48),category.title,22,gold);y+=57;
        }
        Caption(Box(root,"Title",275,18,659,49),current.title,34,gold);
        var search=Box(root,"Search",275,76,659,52);Paint(search,fill);Caption(search,"搜索全部分类",22,Color.white);
        y=150;
        foreach(var group in current.groups)
        {
            if(y>730)break;
            Caption(Box(root,group.title,275,y,659,43),group.title,22,gold);y+=47;
            foreach(var entry in group.items.Where(i=>!string.IsNullOrEmpty(i.title)).Take(4))
            {
                if(y>755)break;
                var row=Box(root,entry.key,275,y,659,64);Paint(row,fill);
                Caption(Box(row,"Name",6,0,490,64),entry.title,22,Color.white);
                Caption(Box(row,"Control",500,0,152,64),entry.key.StartsWith("field:")?"当前值":"打开  ›",20,gold);
                y+=69;
            }
        }
    }
}
}
#endif
