#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Aura.Core.Presentation.Media;
using Aura.Core.Combat.Cards;
using TMPro;
using UnityEngine;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Content.Catalog
{
    /// <summary>Repaints existing native bindings. The shop's DataUpdate reprices and the native card renderer runs InitScript.</summary>
    internal sealed class NativeCardViews
    {
        private long generation;
        private sealed class Binding
        {
            internal readonly WeakReference<MonoBehaviour> Target;
            internal readonly string Id;
            internal long Generation;
            internal readonly WeakReference<KeywordDisplay>? Tip;
            internal readonly Action? Decorate;
            internal string Suffix = "";
            internal bool ProjectTooltip;
            private readonly NativeCardViews owner;
            private ResourceLease<Sprite>? image;
            private WeakReference<NativeCardIconLifetime>? attached;
            internal Binding(MonoBehaviour target,string id,KeywordDisplay? tip,NativeCardViews owner,bool project)
            {
                Target=new WeakReference<MonoBehaviour>(target); Id=id; this.owner=owner; ProjectTooltip=project;
                if (tip == null) return;
                Tip=new WeakReference<KeywordDisplay>(tip);
                Decorate=()=>
                {
                    if (!Target.TryGetTarget(out var current) || current == null || !Tip.TryGetTarget(out var display) || display == null ||
                        !TryBinding(current,out var data,out var face) || !data.data.TryGetValue("Id",out var now) || now != Id) return;
                    // Native dictionary hover rebuilds a generic Item tooltip from its cache just before showing it.
                    if (ProjectTooltip) CurrentMessage(current,data,Icon(current,face,data)).Apply(display);
                    ApplySource(display);
                };
                tip.OnShow += Decorate;
            }
            // Mesh cards have no Image to borrow. Their tooltip reopens on show after pool reuse.
            internal Sprite? Icon(MonoBehaviour target,Transform face,DataConfig data)
            {
                var visible=NativeMediaSignals.OriginalCardIcon(face);
                if (visible!=null||!target.gameObject.activeInHierarchy) { ReleaseImage();return visible; }
                data.data.TryGetValue(data.FaceKey("Icon"),out var key);
                ResourceLease<Sprite>? next=null;
                if (!string.IsNullOrWhiteSpace(key))
                {
                    try
                    {
                        if (attached==null||!attached.TryGetTarget(out var lifetime)||lifetime==null)
                        {
                            lifetime=target.GetComponent<NativeCardIconLifetime>()??target.gameObject.AddComponent<NativeCardIconLifetime>();
                            attached=new WeakReference<NativeCardIconLifetime>(lifetime);
                            lifetime.Release+=ReleaseImage;
                        }
                        next=owner.resources.TableSprite(key!);
                    }
                    catch (Exception e)
                    { Diag.For(owner.log,"content.card-icon-unavailable")?.Write(("id",Id),("reason",e.GetBaseException())); }
                }
                ReleaseImage();
                image=next;
                return image?.Value;
            }
            private void ReleaseImage()
            {
                image?.Dispose();
                image=null;
            }
            internal void ApplySource(KeywordDisplay display)
            {
                string message=display.msg ?? "";
                if (Suffix.Length!=0 && message.EndsWith(Suffix,StringComparison.Ordinal))
                    message=message.Substring(0,message.Length-Suffix.Length);
                string? provider=owner.source(Id);
                Suffix=provider==null?"":"\n"+SourceLabel(Globals.Language)+" "+provider+" · "+Id;
                display.msg=message+Suffix;
            }
            internal void Remove()
            {
                ReleaseImage();
                if (attached!=null && attached.TryGetTarget(out var lifetime) && lifetime!=null)
                    lifetime.Release-=ReleaseImage;
                attached=null;
                if (Tip == null || !Tip.TryGetTarget(out var tip) || tip == null) return;
                tip.OnShow -= Decorate;
                if (Suffix.Length != 0 && tip.msg != null && tip.msg.EndsWith(Suffix,StringComparison.Ordinal))
                    tip.msg = tip.msg.Substring(0,tip.msg.Length-Suffix.Length);
            }
        }

        private readonly Dictionary<int,Binding> bindings = new Dictionary<int,Binding>();
        private readonly Func<string,string?> source;
        private readonly Action<string> log;
        private readonly HashSet<int> ownedDictionaryItems = new HashSet<int>();
        private readonly HashSet<int> pendingDictionaryPages = new HashSet<int>();
        private readonly HashSet<string> projectedCards = new HashSet<string>(StringComparer.Ordinal);
        private readonly Func<string,bool> retainedDetail;
        private readonly MediaResourcePool resources;
        internal NativeCardViews(Func<string,string?> source,Action<string> log,MediaResourcePool resources,Func<string,bool>? retainedDetail=null)
        { this.source=source; this.log=log; this.resources=resources; this.retainedDetail=retainedDetail??(_=>false); }
        internal void AttachExisting()
        {
            foreach (var item in UnityEngine.Resources.FindObjectsOfTypeAll<Item>()) Bind(item);
            foreach (var card in UnityEngine.Resources.FindObjectsOfTypeAll<CardItem>()) Bind(card);
        }
        internal void Bind(object target)
        {
            if (!(target is MonoBehaviour obj) || obj == null || !obj.gameObject.scene.IsValid()) return;
            int key = obj.GetInstanceID();
            if (bindings.TryGetValue(key,out var previous)) { previous.Remove(); bindings.Remove(key); }
            if (!TryBinding(obj,out var data,out var face) || !data.data.TryGetValue("Id",out var id)) return;
            var tip = face.GetComponent<KeywordDisplay>() ?? obj.GetComponent<KeywordDisplay>();
            bindings[key] = new Binding(obj,id,tip,this,projectedCards.Contains(id)){Generation=++generation};
        }
        private static bool OnScreen(Transform face)
        {
            if(face is not RectTransform rect)return false;
            foreach(var group in face.GetComponentsInParent<CanvasGroup>())
            {if(group.alpha<=.01f)return false;if(group.ignoreParentGroups)break;}
            var canvas=face.GetComponentInParent<Canvas>();
            if(canvas==null||!canvas.isActiveAndEnabled)return false;
            var camera=canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera;
            var corners=new Vector3[4];rect.GetWorldCorners(corners);
            var points=corners.Select(c=>RectTransformUtility.WorldToScreenPoint(camera,c)).ToArray();
            var bounds=Rect.MinMaxRect(points.Min(v=>v.x),points.Min(v=>v.y),points.Max(v=>v.x),points.Max(v=>v.y));
            if(!bounds.Overlaps(new Rect(0,0,Screen.width,Screen.height)))return false;
            foreach(var clip in face.GetComponentsInParent<UnityEngine.UI.RectMask2D>())
            {
                if(!clip.isActiveAndEnabled)continue;
                clip.rectTransform.GetWorldCorners(corners);var p=corners.Select(c=>RectTransformUtility.WorldToScreenPoint(camera,c)).ToArray();
                if(!bounds.Overlaps(Rect.MinMaxRect(p.Min(v=>v.x),p.Min(v=>v.y),p.Max(v=>v.x),p.Max(v=>v.y))))return false;
            }
            return true;
        }
        internal IReadOnlyList<Api.Hosting.ViewInspection> Inspect(Api.Hosting.ScopeKind scope,long revision)
        {
            var result=new List<Api.Hosting.ViewInspection>();
            foreach(var pair in bindings)
            {
                var b=pair.Value;
                if(!b.Target.TryGetTarget(out var target)||target==null||!target.isActiveAndEnabled||!target.gameObject.activeInHierarchy||
                    !TryBinding(target,out var data,out var face)||face==null||!face.gameObject.activeInHierarchy||!data.data.TryGetValue("Id",out var id)||id!=b.Id)continue;
                string? surface=null;
                if(target is CardItem card&&scope==Api.Hosting.ScopeKind.Battle&&FightUI.cardItemList.Contains(card)&&
                    card.GetComponentInParent<FightUI>() is FightUI fight&&ReferenceEquals(fight,UIManager.Instance?.GetUI<FightUI>("FightUI")))surface="Hand";
                if(target is DictItem||target is DictionaryShowItem)
                {
                    var dict=target.GetComponentInParent<DictionaryUI>();
                    if(dict!=null&&dict.isActiveAndEnabled&&ReferenceEquals(dict,UIManager.Instance?.GetUI<DictionaryUI>("DictionaryUI")))surface="Codex";
                }
                if(target is ShopItem&&scope==Api.Hosting.ScopeKind.Adventure)
                {
                    var shop=target.GetComponentInParent<ShopUI>();
                    if(shop!=null&&shop.isActiveAndEnabled&&ReferenceEquals(shop,UIManager.Instance?.GetUI<ShopUI>(shop.GetType().Name)))surface="Shop";
                }
                if(surface!=null&&OnScreen(face))result.Add(new Api.Hosting.ViewInspection(source(b.Id)??"Game",b.Id,surface,
                    pair.Key.ToString(CultureInfo.InvariantCulture),b.Generation,revision));
            }
            return result;
        }
        internal void UpdateMembership(string id,bool added)
        {
            foreach (var window in UnityEngine.Resources.FindObjectsOfTypeAll<DictionaryUI>())
            {
                if (window==null || !window.gameObject.scene.IsValid() || window.CardList==null || window.CardItems.Count==0) continue;
                try
                {
                    var existing=window.CardItems.FirstOrDefault(item=>item!=null && item.dataConfig?.data!=null && item.dataConfig.data["Id"]==id);
                    if (added == (existing!=null)) continue;
                    var hidden=window.CardList.parent.parent.Find("UnShowList");
                    if (hidden==null) continue;
                    if (added)
                    {
                        if (Singleton<GameRuntimeData>.Instance.IsLocked(id)) continue;
                        var template=hidden.Find("Item");
                        if (template==null) continue;
                        // This card may be inserted while earlier pooled cards are still referenced in CardItems.
                        var obj=UnityEngine.Object.Instantiate(template.gameObject,hidden);
                        try
                        {
                            var item=obj.GetComponent<DictItem>();
                            var preview=new DataConfig(id,DataType.Card);
                            // DictItem.Init renders through native InitScript. Read-only directory previews own isolated Vars and a no-op renderer.
                            preview.scriptExecutor.ScriptDict["InitScript"]=(Action<ScriptExecutor>)(_=>{});
                            item.dictionaryUI=window; item.ItemType="Card"; obj.SetActive(true); item.Init(preview);
                            window.CardItems.Add(item); ownedDictionaryItems.Add(obj.GetInstanceID());
                        }
                        catch { UnityEngine.Object.Destroy(obj); throw; }
                    }
                    else
                    {
                        var item=existing!;
                        window.CardItems.Remove(item); window.ChooseCardItems.Remove(item);
                        int bindingId=item.GetInstanceID();
                        if (bindings.TryGetValue(bindingId,out var binding)) { binding.Remove(); bindings.Remove(bindingId); }
                        var obj=item.gameObject;
                        if (ownedDictionaryItems.Remove(obj.GetInstanceID()))
                        { obj.SetActive(false); obj.transform.SetParent(hidden); UnityEngine.Object.Destroy(obj); }
                        else { Singleton<ObjectPool>.Instance.Release(obj); obj.transform.SetParent(hidden); }
                    }
                    pendingDictionaryPages.Add(window.GetInstanceID());
                    if (window.gameObject.activeInHierarchy) RedrawDirectory(window,added?null:id);
                    Diag.For(log, "content.dictionary-membership")?.Write(("id", id), ("result", (added?"added":"removed")));
                }
                catch (Exception ex) { Diag.For(log, "content.view-unavailable")?.Write(("id", id), ("consumer", "DictionaryUI"), ("reason", ex.GetBaseException())); }
            }
        }
        internal void DictionaryOpened(DictionaryUI window)
        { if (pendingDictionaryPages.Contains(window.GetInstanceID())) RedrawDirectory(window,null); }
        private void RedrawDirectory(DictionaryUI window,string? removed)
        {
            pendingDictionaryPages.Remove(window.GetInstanceID());
            int page=window.page;
            var overlay=window.CardList.parent.parent.Find("TempList");
            var detail=overlay?.GetComponentInChildren<DictionaryShowItem>(true);
            bool preserve=overlay!=null && overlay.gameObject.activeSelf && detail?.dataConfig?.data!=null &&
                detail.dataConfig.data.TryGetValue("Id",out var id) && (retainedDetail(id) || id!=removed && window.CardItems.Any(item=>
                    item!=null && item.dataConfig?.data!=null && item.dataConfig.data["Id"]==id));
            window.Selected();
            if (page>0) { window.page=page; window.SelectCardByPage(); }
            if (preserve) overlay!.gameObject.SetActive(true);
        }
        internal void Refresh(string id,string[] fields,IReadOnlyDictionary<string,string>? effective)
        {
            if (effective==null) { projectedCards.Remove(id); return; }
            bool messageChanged=fields.Any(f=>f=="Icon" || f=="BackIcon" || IsLocalized(f,"BackName") || IsLocalized(f,"BackDescription") || f=="Expend" || f=="Rarity" || f=="Tag" ||
                IsLocalized(f,"Name") || IsLocalized(f,"Description") || IsLocalized(f,"Tips"));
            if (messageChanged) projectedCards.Add(id);
            var counts = new SortedDictionary<string,int>(StringComparer.Ordinal);
            foreach (var pair in bindings.ToArray())
            {
                var value = pair.Value;
                if (!value.Target.TryGetTarget(out var target) || target == null)
                { value.Remove(); bindings.Remove(pair.Key); continue; }
                if (value.Id != id) continue;
                try
                {
                    if (!TryBinding(target,out var data,out var face) || !data.data.TryGetValue("Id",out var currentId) || currentId!=id) continue;
                    RebindPresentationFields(data,effective,fields);
                    if (messageChanged)
                    {
                        value.ProjectTooltip=true;
                        Redraw(target,data,face,value,fields);
                    }
                    var kind=target.GetType().Name; counts[kind]=counts.TryGetValue(kind,out var count)?count+1:1;
                }
                catch (Exception ex) { Diag.For(log, "content.view-unavailable")?.Write(("id", id), ("consumer", target.GetType().Name), ("reason", ex.GetBaseException())); }
            }
            if (counts.Count != 0) Diag.For(log, "content.views-refreshed")?.Write(("id", id), ("consumers", string.Join(",",counts.Select(x=>x.Key+"="+x.Value))));
        }
        private static bool IsLocalized(string name,string basis) => name==basis || name.StartsWith(basis+"_",StringComparison.Ordinal);
        private static void RebindPresentationFields(DataConfig data,IReadOnlyDictionary<string,string> effective,IEnumerable<string> changes)
        {
            // Normal instances see the edited underlying native row. A previous native cache can still point at a retired row.
            Dictionary<string,string>? fresh=null;
            foreach (var field in changes.Where(f=> f!="Tag" && !f.EndsWith("Script",StringComparison.Ordinal)))
            {
                bool present=effective.TryGetValue(field,out var next);
                bool has=data.data.TryGetValue(field,out var current);
                if (present==has && (!present || current==next)) continue;
                fresh ??= new Dictionary<string,string>(data.data,StringComparer.Ordinal);
                if (present) fresh[field]=next!; else fresh.Remove(field);
            }
            if (fresh!=null) data.data=fresh;
        }
        private static bool TryBinding(MonoBehaviour obj,out DataConfig data,out Transform face)
        {
            data=null!; face=obj.transform;
            if (obj is CardItem card) data=card.dataConfig;
            else if (obj is DictItem || obj is DictionaryShowItem || obj is ShopItem)
            {
                var item=(Item)obj;
                if (obj is ShopItem) { if (item.ItemType != "Card") return false; face=obj.transform.Find("CardItem"); }
                data=item.dataConfig;
            }
            return face != null && data?.data != null && data.Type == DataType.Card &&
                data.Vars != null && !data.Vars.ContainsKey("RawData");
        }
        // Native ICard.SetCardMsg runs InitScript. Read only the values already owned by this instance.
        private sealed class CardMessage
        {
            internal readonly string Name, Description, Cost, Rarity, RarityName, RarityColor, Text;
            internal readonly List<string> Keywords=new List<string>();
            internal readonly Sprite Icon;
            internal CardMessage(MonoBehaviour target,DataConfig data,Sprite? icon,int? quoted=null,string suffix="")
            {
                Name=data.data.Localize(data.FaceKey("Name"));
                Description=data.Description().Highlight(Keywords);
                if (RoleTable.Instance!=null && RoleTable.Instance.enchasedDict.TryGetValue(data.InstanceID,out var enchant) && enchant!=null)
                {
                    string name=enchant.data.Localize("Name");
                    Keywords.Add(name);
                    Description+="<color=yellow>"+name+"</color>";
                }
                Description+=suffix;
                int cost=Number(data.data,"Expend");
                var status=(target as CardItem)?.status;
                if (status!=null) cost=(int)Mathf.Abs(cost*(status.dynamicVariables.TryGetValue("CardCost",out var factor)?factor:1f));
                cost+=Number(data.Vars,"TotalExCost")+Number(data.Vars,"ExCost")+Number(data.Vars,"OnceExCost");
                Cost=(quoted??Math.Max(0,cost)).ToString(CultureInfo.InvariantCulture);
                Rarity=data.data.TryGetValue("Rarity",out var rarity)?rarity:"";
                var names=Singleton<TempDataManager>.Instance;
                RarityName=names.RarityMap.TryGetValue(Rarity,out var nameKey)?nameKey.Localize("Tips"):Rarity;
                RarityColor=nameKey!=null && names.rareColorMap1.TryGetValue(nameKey,out var color)?color:"white";
                Text="<color="+RarityColor+">"+"rarity".Localize("Glossary")+": "+RarityName+"</color>\n";
                if (data.data.ContainsKey("Expend")) Text+="<color=white>"+"power".Localize("Glossary")+": "+Cost+"</color>\n";
                Text+="<color=white>"+"effect".Localize("Glossary")+": "+Description+"</color>\n";
                Text+=ICard.BuildOtherFaceTip(data,Keywords);
                Icon=icon!=null?icon:NativeMediaSource.Sprite("Icon/Card/卡面占位")!;
            }
            internal void Apply(KeywordDisplay display)
            { display.SetText(Name,Text,Keywords,display.msg,Icon,"card".Localize("Glossary")); }
            private static int Number(IDictionary<string,string> source,string field) =>
                source.TryGetValue(field,out var raw) && int.TryParse(raw,out var value)?value:0;
        }
        // SetCardStyle now runs InitScript for a double-sided card. Use the two native
        // render-only branches directly, preserving mesh and image handling on the host.
        private static Action<Transform,DataConfig> Renderer(string name)=>
            (Action<Transform,DataConfig>)typeof(ICard).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Static)!
                .CreateDelegate(typeof(Action<Transform,DataConfig>));
        private static readonly Action<Transform,DataConfig> MeshStyle=Renderer("SetCardStyleMesh"),ImageStyle=Renderer("SetCardStyleImage");
        private static void PaintStyle(Transform face,DataConfig data,bool ownArt=false)
        {
            var paint=face.Find("Front/background")?.GetComponent<MeshRenderer>()!=null?MeshStyle:ImageStyle;
            NativeMediaSignals.PaintReadOnlyCard(face,data,paint,ownArt);
        }
        private static readonly Action<Transform,string> SetCost=
            (Action<Transform,string>)typeof(ICard).GetMethod("SetCardCostVisual",BindingFlags.NonPublic|BindingFlags.Static)!
                .CreateDelegate(typeof(Action<Transform,string>));
        private static readonly FieldInfo? TooltipOwner=typeof(Tooltip).GetField("obj",BindingFlags.NonPublic|BindingFlags.Instance);
        private static void Redraw(MonoBehaviour target,DataConfig data,Transform face,Binding binding,string[] fields)
        {
            if (fields.Contains(data.FaceKey("Icon")) || fields.Contains("Rarity")) PaintStyle(face,data);
            var message=CurrentMessage(target,data,binding.Icon(target,face,data));
            SetCost(face,message.Cost);
            Write(face,"Front/字体/nameTxt",message.Name);
            Write(face,"Front/字体/msgTxt",message.Description);
            var item=target as Item;
            if (item!=null)
            {
                item.itemName=message.Name; item.itemDescription=message.Description; item.keywords=message.Keywords;
                item.itemIcon=message.Icon; item.Rarity=message.Rarity; item.rareLevel=message.RarityName; item.color=message.RarityColor;
            }
            if (binding.Tip==null || !binding.Tip.TryGetTarget(out var display) || display==null) return;
            if (fields.Any(f=>IsLocalized(f,"Tips")))
            {
                display.msg=data.data.Localize("Tips");
                if (item!=null) item.itemTip=display.msg;
            }
            message.Apply(display);
            binding.ApplySource(display);
            RefreshOpenTooltip(display);
        }
        private static CardMessage CurrentMessage(MonoBehaviour target,DataConfig data,Sprite? icon)=>
            target is CardItem hand&&NativeCombatCards.TryBattlePresentation(hand,out var tags,out var suffix)
                ?new CardMessage(target,DisplayTags(data,tags),icon,suffix:suffix):new CardMessage(target,data,icon);
        private static void RefreshOpenTooltip(KeywordDisplay display)
        {
            if (!display.isHover || UIManager.Instance==null) return;
            var tooltip=UIManager.Instance.GetTooltip();
            if (tooltip!=null && tooltip.gameObject.activeInHierarchy && TooltipOwner?.GetValue(tooltip) is Transform owner && owner==display.transform)
                tooltip.Show(owner,display.title,display.text,display.keyWords,display.msg,display.icon,display.type);
        }
        // LocalizeEx.Description reads Vars rather than CardItem.Tags. Project onto a detached
        // view, keeping the real instance, definition, original vars and saved deck unchanged.
        private static DataConfig DisplayTags(DataConfig data,IEnumerable<string> tags)=>
            new DataConfig{data=data.data,Vars=PhysicalTagView.ForDisplay(data.Vars,tags)};

        internal static void ShowBattleMessage(CardItem hand,IEnumerable<string> tags,string suffix)
        {
            var face=hand.transform;
            var tip=face.GetComponent<KeywordDisplay>();
            var parent=hand is DisplayCard&&face.parent!=null?face.parent.GetComponent<KeywordDisplay>():null;
            var icon=tip?.icon??NativeMediaSignals.OriginalCardIcon(face)??parent?.icon;
            var message=new CardMessage(hand,DisplayTags(hand.dataConfig,tags),icon,suffix:suffix);
            Write(face,"Front/字体/msgTxt",message.Description);
            if(tip!=null){message.Apply(tip);RefreshOpenTooltip(tip);}
            if(parent!=null){message.Apply(parent);RefreshOpenTooltip(parent);}
        }

        // DisplayCard.Init runs arbitrary InitScript. Render the native prefab from already computed values.
        internal static void Preview(Transform face,KeywordDisplay tip,DataConfig data,int? cost,IReadOnlyList<string> tags,bool ownArt=false,bool isolated=false)
        {
            data=DisplayTags(data,tags);
            face.Find("Front/Icons/Ench")?.gameObject.SetActive(false);
            if(isolated)ImageStyle(face,data);else PaintStyle(face,data,ownArt);
            var message=new CardMessage(tip,data,NativeMediaSignals.OriginalCardIcon(face),cost);
            Write(face,"Front/字体/nameTxt",message.Name);
            Write(face,"Front/字体/msgTxt",message.Description);
            Aura.Core.Combat.Cards.NativeCombatCards.PaintCost(face,message.Cost);
            message.Apply(tip);
        }
        private static void Write(Transform root,string path,string value)
        { var text=root.Find(path)?.GetComponent<TMP_Text>(); if (text!=null) text.text=value; }
        private static string SourceLabel(string locale) => locale != null && locale.StartsWith("zh",StringComparison.OrdinalIgnoreCase) ? "来源" :
            locale=="ja" ? "出典" : locale=="ko" ? "출처" : "Source";
        internal void Close()
        { foreach (var view in bindings.Values) view.Remove(); bindings.Clear(); pendingDictionaryPages.Clear(); ownedDictionaryItems.Clear(); projectedCards.Clear(); }
    }

    internal sealed class NativeCardIconLifetime : MonoBehaviour
    {
        internal event Action? Release;
        private void OnDisable()=>Release?.Invoke();
        private void OnDestroy(){Release?.Invoke();Release=null;}
    }
}
