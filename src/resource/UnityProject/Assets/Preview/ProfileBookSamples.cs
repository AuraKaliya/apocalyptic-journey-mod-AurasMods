#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public sealed partial class CharacterBookPreview
    {
        [Tooltip("角色档案的书签序号，从 0 开始。")]
        [Range(0,2)] public int chapter;
        [Serializable] sealed class ProductFiles { public ProductResource[] resources=null; }
        [Serializable] sealed class ProductResource { public string source="",target=""; }
        static Dictionary<string,string> IllustrationPaths()
        {
            // Editor previews resolve the package's display slots to authored files, even after source moves.
            var root=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../.."));
            var file=Path.Combine(root,"src/Mods/Terrias/Package/Product.json");
            var product=JsonUtility.FromJson<ProductFiles>(File.ReadAllText(file));
            var paths=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            const string prefix="ModResource/Images/";
            foreach(var row in product.resources)
                if(row.target.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                    paths[row.target.Substring(prefix.Length)]=Path.Combine(root,row.source);
            return paths;
        }
        [Serializable] sealed class ArchiveText { public Entry[] entries=null; }
        [Serializable] sealed class Entry { public EntryText fields=null; }
        [Serializable] sealed class EntryText { public string Background=""; }

        public void DrawProfile(int index)
        {
            Clear();
            foreach(var t in book.GetComponentsInChildren<TMP_Text>(true))if(!t.font)t.enabled=false;
            ImageAt(book,Path.Combine(Town,"书籍底面.png"),null,true,true);
            var pages=book.Find("Pages");
            var page=pages.GetChild(Mathf.Clamp(index,0,pages.childCount-1));
            foreach(Transform p in pages)
            {
                var mark=book.Find("Bookmarks/"+p.name);
                mark.Find("Selected").gameObject.SetActive(p==page);
                mark.Find("Paper").gameObject.SetActive(p!=page);
                p.gameObject.SetActive(p==page);
            }
            var left=page.Find("Left");
            var right=page.Find("Right");
            captions[left.Find("Tools/SearchBar/Search/Viewport/Hint")]="搜索魔女";
            var grid=left.Find("Grid");
            var rows=(RectTransform)grid.Find("Viewport/Rows");
            foreach(string id in new[]{"Up","Down","Bar"})grid.Find(id).gameObject.SetActive(false);
            var files=IllustrationPaths();
            string Required(string slot)
            {
                if(!files.TryGetValue(slot,out string path)||!File.Exists(path))throw new FileNotFoundException(slot);
                return path;
            }
            string[] faces={"WuNa","Loneer","Columbina","Olimya"};
            string[] labels={"乌娜","洛奈尔","哥伦比娅","奥莉米娅"};
            for(int i=0;i<faces.Length;i++)
            {
                var cell=rows.Find("Cell"+i);
                string icon=Required("Icon/"+faces[i]+".png");
                ImageAt(cell.Find("Clip/Portrait"),icon);
                if(i==0)ImageAt(right.Find("Mount/Art.Avatar"),icon);
                captions[cell.Find("Caption")]=labels[i];
                cell.Find("Selected").gameObject.SetActive(i==0);
            }
            ImageAt(right.Find("Showcase/Art.0"),Required("Character/WuNa1.png"));
            var values=new Dictionary<string,string>
            {
                ["Name"]="乌娜",["Note"]="曜日魔女",["Count"]="共 4 项",
                ["Description"]="特瑞厄斯毁灭之后残存的火焰，白曜圣庭旧日圣女，灾难与灰烬的魔女。",
                ["Skills"]="主动　白曜圣祷　　CD 5\n获得一张0费的“日耀：授冕”，附着焚毁和凝滞。随后给己方全体的所有手牌添加焚毁和白曜。\n\n主动　圣庭墓曲　　CD 4\n余烬大于30时可用。消耗所有余烬，使全体获得余烬/2层数的灼烧，自身获得1层烬衣，然后立刻触发一次灼烧。\n\n被动　于灰烬中重生\n每回合一次，当敌方灼烧总层数增加时，获得1层日耀，日耀上限扩展至15层。回合开始时，获得全体灼烧总层数一半的余烬。当消耗余烬时，恢复消耗的余烬层数百分比的最大血量，并提高余烬层数等量的血量上限。"
            };
            if(page.name=="Story")
            {
                string path=Path.Combine(Application.dataPath,"../../Terrias/Archive/witches.json");
                if(File.Exists(path))values["Story"]=JsonUtility.FromJson<ArchiveText>(File.ReadAllText(path)).entries[0].fields.Background;
            }
            foreach(var label in page.GetComponentsInChildren<TMP_Text>(true))
                if(label.name.StartsWith("Value.") && values.TryGetValue(label.name.Substring(6),out string text))
                    captions[label.transform]=text;
            foreach(var scroll in right.GetComponentsInChildren<ScrollRect>(true))
            {
                bool longText=page.name=="Story" || page.name=="Skills";
                scroll.verticalScrollbar.gameObject.SetActive(longText);
                if(longText)scroll.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,page.name=="Story"?4000:610);
            }
            DrawLabels(right);
        }
    }
}
#endif
