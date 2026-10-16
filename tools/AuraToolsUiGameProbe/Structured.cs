using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraGameData.Shared.GameApi;
using AuraToolsExp.Dll.Features.CustomCards;
using AuraToolsExp.Dll.Features.CardVisual;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UI;
using Witch.UI.Window;

namespace AuraToolsUiProbe;

public sealed partial class Probe
{
    private static object? Field(object instance,string name) => instance.GetType().GetField(name,All)!.GetValue(instance);
    private static void Set(object instance,string name,object value) => instance.GetType().GetField(name,All)!.SetValue(instance,value);
    private static object? Invoke(object instance,string name,params object[] args) => instance.GetType().GetMethod(name,All)!.Invoke(instance,args);
    private static Vector2 ScreenCorner(RectTransform rect)
    {
        var canvas=rect.GetComponentInParent<Canvas>().rootCanvas;
        return RectTransformUtility.WorldToScreenPoint(canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera,
            rect.TransformPoint(new Vector2(rect.rect.xMin,rect.rect.yMax)));
    }
    private static void ValidateStructuredLayout(Transform window,string id)
    {
        var axes=new Dictionary<string,float>();
        foreach(var row in window.GetComponentsInChildren<MonoBehaviour>().Where(c=>c.GetType().Name=="ToolboxFormRow"))
        {
            var sheet=row.transform.parent;
            while(sheet.parent!=null&&!sheet.name.StartsWith("FormSheet-",StringComparison.Ordinal))sheet=sheet.parent;
            string key=sheet.GetInstanceID()+"/"+Field(row,"LabelWidth");
            float x=ScreenCorner((RectTransform)row.transform.GetChild(1)).x;
            if(axes.TryGetValue(key,out var previous)&&Mathf.Abs(x-previous)>1.1f)throw new Exception("Form value columns diverged: "+id+" / "+row.name+" "+x+" vs "+previous);
            axes[key]=x;
        }
        foreach(var slot in window.GetComponentsInChildren<MonoBehaviour>().Where(c=>c.GetType().Name=="ToolboxFieldSlot"))
        {
            float maximum=(float)Field(slot,"Maximum")!;
            foreach(Transform child in slot.transform)
            {
                if(!child.gameObject.activeInHierarchy||child.GetComponent<LayoutElement>()?.ignoreLayout==true)continue;
                if(((RectTransform)child).rect.width>maximum+1.1f)throw new Exception("Declared field width exceeded: "+id+" / "+slot.name+" / "+child.name);
            }
        }
        var tables=new Dictionary<string,float[]>();
        foreach(var row in window.GetComponentsInChildren<MonoBehaviour>().Where(c=>c.GetType().Name=="ToolboxDataRowLayout"))
        {
            var columns=(float[])Field(row,"Columns")!;
            var key=row.transform.parent.GetInstanceID()+"/"+string.Join(",",columns);
            var x=row.transform.Cast<Transform>().Where(t=>t.gameObject.activeInHierarchy&&t.GetComponent<LayoutElement>()?.ignoreLayout!=true)
                .Select(t=>ScreenCorner((RectTransform)t).x).ToArray();
            if(tables.TryGetValue(key,out var previous))
                for(int i=0;i<Math.Min(x.Length,previous.Length);i++)if(Mathf.Abs(x[i]-previous[i])>1.1f)throw new Exception("Record columns diverged: "+id+" / "+row.name);
            tables[key]=x;
        }
    }

    private IEnumerator StructuredCardCases(Transform window,Vector2Int size)
    {
        var controller=window.GetComponents<MonoBehaviour>().First(c=>c.GetType().Name=="CustomCardWorkshopController");
        if(!(bool)Field(controller,"hasDocument")!)
        {
            Click(Buttons(window).First(button=>Label(button)=="新建蓝图"));yield return Settle();
        }
        var document=(CustomCardDocument)Field(controller,"doc")!;
        string originalIcon=document.Artwork.TemplateIcon;
        bool originalPixels=document.Artwork.UsePixels;
        Invoke(controller,"Navigate",1);yield return Settle();
        var step=window.GetComponentsInChildren<RectTransform>().First(r=>r.name=="CostStepper");
        if(step.rect.width>161)throw new Exception("Property stepper expanded beyond 160.");
        var name=window.GetComponentsInChildren<TMP_InputField>().First(i=>i.text==document.Name);
        if(((RectTransform)name.transform).rect.width>481)throw new Exception("Property name exceeded 480.");
        CaptureCase(window,"gameplay.custom-cards.properties",size);
        var catalogEvent=typeof(AuraGameData.Shared.AuraGameDataCatalogRuntime).GetField("SnapshotChanged",All)!;
        int Subscribers()=>((Delegate?)catalogEvent.GetValue(null))?.GetInvocationList().Length??0;
        int initialSubscribers=Subscribers();
        Set(controller,"showGameArtwork",true);
        Invoke(controller,"Navigate",2);yield return Settle();
        for(int i=0;i<32;i++)yield return null;
        var browser=window.GetComponentsInChildren<MonoBehaviour>().First(c=>c.GetType().Name=="CustomCardArtworkBrowser");
        var snap=Field(browser,"snapshot")!;
        var entries=((IEnumerable)Field(snap,"Entries")!).Cast<object>().ToArray();
        var keys=entries.Select(e=>(string)Field(e,"Key")!).ToHashSet(StringComparer.Ordinal);
        var nativeKeys=Addressables.ResourceLocators.SelectMany(l=>l.Keys.OfType<string>()).Where(k=>k.StartsWith("Icon/Card/",StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        var cardKeys=AuraGameDataHostApi.Table(DataType.Card).Select(c=>c.Fields.TryGetValue("Icon",out var icon)?icon:"").Where(k=>k.Length>0).ToHashSet(StringComparer.Ordinal);
        if(keys.Count!=entries.Length||nativeKeys.Any(k=>!keys.Contains(k))||cardKeys.Any(k=>!keys.Contains(k)))throw new Exception("Artwork directory is incomplete or contains duplicate keys.");
        if(keys.Count<=3)throw new Exception("Artwork directory still contains only templates.");
        var tileCount=window.GetComponentsInChildren<MonoBehaviour>(true).Count(c=>c.GetType().Name=="CustomCardArtworkTile");
        if(tileCount>60||tileCount>=keys.Count)throw new Exception("Artwork grid eagerly materialized the whole catalog.");
        CaptureCase(window,"gameplay.custom-cards.artwork",size);
        if(((Button)Field(browser,"openPreview")!).gameObject.activeInHierarchy)
        {
            Click(Buttons(window).First(b=>Label(b)=="卡面预览"));yield return Settle();
            if(!((Transform)Field(browser,"dock")!).gameObject.activeInHierarchy)throw new Exception("Narrow artwork preview failed to open.");
            var original=(GameObject)Field(browser,"original")!;
            var previewScroll=(ScrollRect)Field(browser,"previewScroll")!;
            if(((RectTransform)original.transform).rect.height>previewScroll.viewport.rect.height+1)throw new Exception("Narrow original artwork does not fit its viewport.");
            CaptureCase(window,"gameplay.custom-cards.artwork-preview",size);
            var close=(Button)Field(browser,"closePreview")!;Click(close);yield return Settle();
        }
        if(size.x==1600)
        {
            var search=browser.GetComponentsInChildren<TMP_InputField>().First();
            var checks=new List<object>();
            var candidates=new[]{nativeKeys.Where(k=>k!="Icon/Card/元素升华"&&k!="Icon/Card/双刃剑盾"&&k!="Icon/Card/禁果").OrderBy(k=>k,StringComparer.Ordinal).Skip(3).First(),
                "Icon/Card/思维交换",nativeKeys.OrderBy(k=>k,StringComparer.Ordinal).Last()};
            foreach(var key in candidates)
            {
                search.text=key;yield return Settle();for(int i=0;i<6;i++)yield return null;
                var tile=browser.GetComponentsInChildren<MonoBehaviour>().First(c=>c.GetType().Name=="CustomCardArtworkTile"&&(string)Field(Field(c,"Entry")!,"Key")! == key);
                Click((Button)Field(tile,"Button")!);yield return Settle();
                var image=(Image)Field(browser,"image")!;
                var expectedSprite=ResourceLoader.Load<Sprite>(key,true);
                if(document.Artwork.TemplateIcon!=originalIcon||document.Artwork.UsePixels!=originalPixels||image.sprite==null||!image.enabled||image.sprite!=expectedSprite)throw new Exception("Material selection changed canvas data or did not show the requested native sprite: "+key);
                checks.Add(new{key,loaded=true,unreferenced=((IEnumerable)Field(Field(tile,"Entry")!,"CardIds")!).Cast<object>().Count()==0});
            }
            Invoke(browser,"SetPreview",1);yield return Settle();
            if(browser.GetComponentsInChildren<DictionaryShowItem>().Length!=1)throw new Exception("Artwork full-card preview is absent.");
            CaptureCase(window,"gameplay.custom-cards.artwork-native-card",size);
            Invoke(browser,"SetPreview",0);yield return Settle();
            string beforeMissing=document.Artwork.TemplateIcon;
            search.text="Icon/Card/智慧之证4";yield return Settle();
            var missing=browser.GetComponentsInChildren<MonoBehaviour>().FirstOrDefault(c=>c.GetType().Name=="CustomCardArtworkTile");
            if(missing!=null&&ResourceLoader.Load<Sprite>("Icon/Card/智慧之证4",true)==null)
            {
                Click((Button)Field(missing,"Button")!);yield return Settle();
                if(document.Artwork.TemplateIcon!=beforeMissing||((Image)Field(browser,"image")!).sprite!=null)throw new Exception("Unavailable artwork replaced the draft or showed the previous image.");
                checks.Add(new{key="Icon/Card/智慧之证4",loaded=false,preservedDraft=true});
                CaptureCase(window,"gameplay.custom-cards.artwork-missing",size);
            }
            search.text="__no_matching_artwork__";yield return Settle();
            if(((Array)Field(browser,"filtered")!).Length!=0||document.Artwork.TemplateIcon!=beforeMissing)throw new Exception("Search mutated the current artwork.");
            File.WriteAllText(Path.Combine(Output,"artwork-catalog.json"),JsonConvert.SerializeObject(new{nativeCount=nativeKeys.Count,cardReferenceCount=cardKeys.Count,mergedCount=keys.Count,viewCount=tileCount,checks},Formatting.Indented));
        }
        Set(controller,"showGameArtwork",false);Invoke(Field(controller,"history")!,"Clear");Set(controller,"dirty",false);
        if(size.x==1600){Invoke(controller,"Navigate",6);yield return Settle();CaptureCase(window,"gameplay.custom-cards.library",size);}
        Invoke(controller,"Navigate",0);yield return Settle();
        if(Subscribers()!=initialSubscribers)throw new Exception("Artwork catalog listener survived page teardown.");
    }

    private IEnumerator StructuredVisualCases(Transform window,Vector2Int size)
    {
        var type=typeof(AuraToolsCardVisualEditor);
        var card=AuraGameDataHostApi.Table(DataType.Card).First(c=>c.Fields.TryGetValue("Icon",out var icon)&&icon=="Icon/Card/元素升华");
        string chosenTarget=string.IsNullOrWhiteSpace(card.OwnerModId)?card.Id:card.OwnerModId+":"+card.Id;
        type.GetField("target",All)!.SetValue(null,chosenTarget);
        type.GetMethod("RefreshContent",All)!.Invoke(null,null);yield return Settle();
        foreach(int task in new[]{0,1,2})
        {
            type.GetField("task",All)!.SetValue(null,task);type.GetMethod("RefreshContent",All)!.Invoke(null,null);yield return Settle();
            CaptureCase(window,"presentation.card-visual.task-"+task,size);
            if(task==1)
                foreach(var slider in window.GetComponentsInChildren<Slider>())
                    if(slider.handleRect.rect.height>16)throw new Exception("Range thumb stretched with the value row.");
            var responsive=window.GetComponentsInChildren<MonoBehaviour>().First(c=>c.GetType().Name=="CardVisualDockLayout");
            if(task==0&&((GameObject)Field(responsive,"Dock")!).activeInHierarchy&&window.GetComponentsInChildren<DictionaryShowItem>().Length!=1)throw new Exception("Card visual has no native target preview.");
            if(task==0&&((Button)Field(responsive,"Open")!).gameObject.activeInHierarchy)
            {
                Click((Button)Field(responsive,"Open")!);yield return Settle();
                var child=TopWindow();
                if(child==window||child.GetComponentsInChildren<DictionaryShowItem>().Length!=1)throw new Exception("Narrow card visual preview failed.");
                CaptureCase(child,"presentation.card-visual.preview",size);Click(CloseButton(child));yield return Settle();
            }
            if(task!=2&&(string)type.GetField("target",All)!.GetValue(null)! != chosenTarget)throw new Exception("Target selection was lost while rebuilding task tabs.");
        }
        type.GetField("target",All)!.SetValue(null,"");type.GetField("task",All)!.SetValue(null,0);type.GetMethod("RefreshContent",All)!.Invoke(null,null);
        yield return Settle();
    }

    private IEnumerator ExpandedSettingsCases(Transform window,string id,Vector2Int size)
    {
        var opened=new List<Button>();
        for(int pass=0;pass<4;pass++)
        {
            var folded=Buttons(window).Where(b=>Label(b)=="展开"&&b.IsInteractable()).ToArray();
            if(folded.Length==0)break;
            foreach(var button in folded){button.onClick.Invoke();opened.Add(button);}
            yield return Settle();
        }
        if(opened.Count>0)CaptureCase(window,id+".expanded",size);
        foreach(var button in opened)if(button!=null&&Label(button)=="收起")button.onClick.Invoke();
        yield return Settle();
    }
}
