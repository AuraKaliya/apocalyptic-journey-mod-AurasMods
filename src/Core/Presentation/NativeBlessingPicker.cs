using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Shop;
using Data.Save;
using Michsky.MUIP;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Witch;
using Witch.UI;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation;

internal static class NativeBlessingPicker
{
    internal static bool Available(ShopBundle bundle,Action<Exception> report)
    {
        try
        {
            foreach(var asset in bundle.Assets)_=new DataConfig(asset.Definition,DataType.Bless);
            return bundle.Assets.Length>0;
        }
        catch(Exception ex){report(ex);return false;}
    }

    internal static void Show(Transform host,ShopBundle[] options,Func<string,bool> submit,Action<Exception> report)
    {
        if(options.Length is <1 or >3)throw new InvalidOperationException("Unexpected blessing option count.");
        var pane=Object.Instantiate((GameObject)ResourceLoader.Load("UI/BlessChoice"),host,false);
        var list=pane.transform.Find("Window Manager/Windows/牌堆/Content/List View Custom/List");
        bool committing=false;
        GameObject? first=null;
        for(int i=0;i<3;i++)
        {
            var slot=list.Find("Blessing"+(i+1));
            slot.gameObject.SetActive(i<options.Length);
            if(i>=options.Length)continue;
            var bundle=options[i];
            var button=slot.Find("button").GetComponent<ButtonManager>();
            try{Populate(slot,bundle,report);}
            catch(Exception ex)
            {
                report(ex);
                button.gameObject.SetActive(false);
                var content=slot.Find("BlessingList");
                foreach(Transform part in content)part.gameObject.SetActive(false);
                var text=content.Find("TextItem");
                var label=text.Find("text/text").GetComponent<TMP_Text>();
                label.richText=false;label.text=bundle.Title+"\n缺少祝福内容，请恢复对应模组后再领取。";
                text.gameObject.SetActive(true);
                continue;
            }
            first??=button.gameObject;
            button.onClick.AddListener(()=>
            {
                if(committing||!pane)return;
                committing=true;
                if(!submit(bundle.Id))committing=false;
            });
        }
        if(first==null)throw new InvalidOperationException("未找到可领取的祝福，请恢复对应模组。");
        pane.SetActive(true);
        EventSystem.current?.SetSelectedGameObject(first);
    }

    private static void Populate(Transform slot,ShopBundle bundle,Action<Exception> report)
    {
        var content=slot.Find("BlessingList");
        var illustrated=content.Find("SampleItem");
        var paired=content.Find("TextItem");
        foreach(string name in new[]{"SampleItem","TextItem","Null"})content.Find(name).gameObject.SetActive(false);
        var data=bundle.Assets.Select(asset=>
        {
            var item=new DataConfig(asset.Definition,DataType.Bless);
            foreach(var pair in asset.Variables)item.Vars[pair.Key]=pair.Value;
            return item;
        }).ToArray();
        var descriptions=data.Select(d=>d.Description()).ToArray();
        var point=slot.GetComponent<PointUse>();
        point.RewardType="Bless";
        point.DesList=string.Join("\n",descriptions);
        var hint=slot.GetComponent<KeywordDisplay>();
        hint.title="Destiny".Localize("BattleRewardUI");
        hint.keyWords=new List<string>();
        hint.text=point.DesList.Highlight(hint.keyWords);
        hint.icon=ResourceLoader.Load<Sprite>("Icon/Item/Rarity4");
        int split=bundle.IllustratedCount??data.Length;
        for(int i=0;i<data.Length;)
        {
            bool icon=i<split;
            var entry=Object.Instantiate(icon?illustrated:paired,content,false);
            var item=data[i];
            string value=descriptions[i].Highlight(new List<string>());
            if(icon)
            {
                value=item.data.Localize("Name")+"："+value;
                try
                {
                    entry.Find("Icon").GetComponent<Image>().sprite=ResourceLoader.Load<Sprite>("Icon/Blessing/"+item.data["Rarity"]+"阶底");
                    entry.Find("Icon/Icon").GetComponent<Image>().sprite=ResourceLoader.Load<Sprite>(item.data["Icon"]);
                }
                catch(Exception ex){report(ex);entry.Find("Icon").gameObject.SetActive(false);}
            }
            else if(i+1<data.Length)value+="    "+descriptions[i+1].Highlight(new List<string>());
            entry.Find("text/text").GetComponent<TMP_Text>().text=value;
            entry.gameObject.SetActive(true);
            if(GameSaveAnalyser.Instance!=null)GameSaveAnalyser.Instance.TryPushNative(item,OperObj.Blessings,OperType.RewardShow);
            i+=icon?1:2;
        }
    }
}
