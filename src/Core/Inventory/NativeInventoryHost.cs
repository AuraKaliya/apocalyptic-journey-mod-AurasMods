using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Inventory;
using Aura.Core.Api.Operations;
using Data.Save;
using UnityEngine;
using Witch;
using HarmonyLib;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Inventory
{
    internal sealed partial class NativeInventoryHost : IInventoryHost, IDisposable
    {
        private static NativeInventoryHost? active;
        private readonly Dictionary<int,(string Identity,bool Deferred)> eatenThisFrame = new();
        private int foodFrame = -1;
        private DataConfig? moving;
        private Action<string>? recordIdentity;
        private readonly FieldInfo incomingCards = VaultList("InCardList"), outgoingCards = VaultList("OutCardList");
        private readonly FieldInfo incomingRelics = VaultList("InRelicList"), outgoingRelics = VaultList("OutRelicList");

        private Func<FoodItem,bool>? localBite;
        private Func<bool>? hasMealPolicy;
        private Action<string>? log;
        internal static NativeInventoryHost Attach(Func<FoodItem,bool> localBite,Func<bool> hasMealPolicy,Action<string> log)
        {
            var host = new NativeInventoryHost { localBite=localBite,hasMealPolicy=hasMealPolicy,log=log };
            ModHookRegistry.AddAfter("DataConfig.ReSetVars", OnIdentityReset);
            host.AttachMapVault();
            host.mealAudio=new Harmony(MealAudioPatch);
            // A Rougamo after-hook cannot start another EatFood without suppressing observers.
            host.mealAudio.Patch(AccessTools.Method(typeof(FoodItem),nameof(FoodItem.EatFood)),
                prefix:new HarmonyMethod(typeof(NativeInventoryHost),nameof(BeginBite)),
                postfix:new HarmonyMethod(typeof(NativeInventoryHost),nameof(OnEaten)){priority=Priority.First},
                finalizer:new HarmonyMethod(typeof(NativeInventoryHost),nameof(EndBite)));
            host.mealAudio.Patch(AccessTools.Method(typeof(UIManager),nameof(UIManager.ShowPopUpText),
                new[]{typeof(string),typeof(string),typeof(Vector2)}),
                prefix:new HarmonyMethod(typeof(NativeInventoryHost),nameof(CollectHealing)));
            host.mealAudio.Patch(AccessTools.Method(typeof(AudioManager),nameof(AudioManager.PlayEffect),new[]{typeof(string)}),
                prefix:new HarmonyMethod(typeof(NativeInventoryHost),nameof(AllowEffect)));
            active = host;
            return host;
        }
        public void Dispose()
        {
            CloseMapVault(null);
            localBite=null;
            if(!ReferenceEquals(active,this))return;
            Hosting.FrameWork.Cancel(MapVaultPatchId);
            mealAudio?.UnpatchAll(MealAudioPatch);mealAudio=null;
            active=null;vaultPatches?.UnpatchAll(MapVaultPatchId);vaultPatches=null;
        }
        private static FieldInfo VaultList(string name) => typeof(SafeBoxUI).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingFieldException(typeof(SafeBoxUI).FullName, name);
        private static IEnumerable<DataConfig> ReadList(FieldInfo field) => (List<DataConfig>)field.GetValue(null)!;
        private static SafeBoxUI? OpenVault()
        {
            var ui = UIManager.Instance?.GetUI<SafeBoxUI>("SafeBoxUI");
            return ui != null && ui.isActiveAndEnabled ? ui : null;
        }
        private sealed class MealFeedback
        {
            internal int Healing;
            internal Vector2 Position;
            internal UIManager? Screen;
        }
        [ThreadStatic] private static MealFeedback? feedback;
        private static void BeginBite(FoodItem __instance,out MealFeedback? __state)
        {
            __state=null;
            if(feedback!=null||InventoryService.Dining.HasValue||active?.hasMealPolicy?.Invoke()!=true)return;
            var rest=GameApp.Instance?.breakObj;
            if(rest!=null&&rest.activeInHierarchy&&__instance!=null&&__instance.transform.IsChildOf(rest.transform))
                __state=feedback=new MealFeedback();
        }
        private static bool CollectHealing(UIManager __instance,string __0,string __1,Vector2 __2)
        {
            if(feedback is not {} batch||__0!="HealDamageText"||!int.TryParse(__1,out int amount)||amount<=0)return true;
            batch.Screen=__instance;batch.Healing+=amount;batch.Position=__2;
            return false;
        }
        private static void OnEaten(FoodItem __instance)
        {
            if(active is not {} host||__instance==null||__instance.dataConfig==null)return;
            bool deferred=!InventoryService.Dining.HasValue&&host.localBite?.Invoke(__instance)==true;
            host.MarkEaten(__instance,deferred);
        }
        private static void EndBite(MealFeedback? __state)
        {
            if(__state==null||!ReferenceEquals(__state,feedback))return;
            feedback=null;
            if(__state.Screen!=null&&__state.Healing>0)
                __state.Screen.ShowPopUpText("HealDamageText",__state.Healing.ToString(),__state.Position).Forget();
        }
        private static void OnIdentityReset(ModHookContext context)
        {
            var host = active;
            if (host?.moving != null && ReferenceEquals(context.Target, host.moving))
                host.recordIdentity?.Invoke(host.moving.InstanceID);
        }
        private void FreshFrame()
        {
            if (foodFrame == Time.frameCount) return;
            foodFrame = Time.frameCount; eatenThisFrame.Clear();
        }
        private const string MealAudioPatch="Aura.Core.Inventory.Meal";
        private Harmony? mealAudio;
        [ThreadStatic] private static bool suppressBite;
        private static bool AllowEffect(string __0)=>!suppressBite||__0!="Sounds/NewSounds/7月/点击吃食物声(回血)";
        internal static void Consume(FoodItem food,bool quiet=false)
        {
            // Destroy is deferred until end of frame. Stop a second event reaching
            // the food during that window, including a click queued before this slice.
            var button=food.button;
            bool clickable=button!=null&&button.interactable;
            if(clickable)button!.interactable=false;
            bool prior=suppressBite;
            suppressBite=quiet||InventoryService.ContinuingMeal;
            try { food.EatFood(); }
            catch { if(clickable&&button!=null)button.interactable=true;throw; }
            finally { suppressBite=prior; }
        }
        private void MarkEaten(FoodItem food,bool deferred=false)
        {
            FreshFrame();
            if(food.button!=null)food.button.interactable=false;
            eatenThisFrame[food.GetInstanceID()] = (food.dataConfig.InstanceID,deferred);
        }
        internal static bool DefersMeal(FoodItem food)=>active is {} host&&host.foodFrame==Time.frameCount&&
            host.eatenThisFrame.TryGetValue(food.GetInstanceID(),out var entry)&&entry.Deferred&&entry.Identity==food.dataConfig.InstanceID;
        internal bool AlreadyEaten(FoodItem food)
        {
            FreshFrame();
            return eatenThisFrame.TryGetValue(food.GetInstanceID(),out var consumed)&&consumed.Identity==food.dataConfig.InstanceID;
        }
        // The scene's food buttons can receive a real click before the curtain unregisters.
        // Only the synchronous continuation of that click may run while the room is being revealed.
        internal static bool MealAllowed(bool closing,bool curtain,bool revealing,bool afterBite) =>
            !closing&&(!curtain||afterBite&&revealing);
        internal static bool CanEatIn(GameObject rest,bool afterBite,out bool revealing)
        {
            revealing=false;
            if(rest==null||!rest.activeInHierarchy||!ReferenceEquals(GameApp.Instance?.breakObj,rest)||
                !rest.TryGetComponent<BreaksUI>(out var room)||!room.isActiveAndEnabled||UIManager.Instance==null)return false;
            var curtain=UIManager.Instance.GetUI<CurtainTurnUI>("CurtainTurnUI");
            bool activeCurtain=curtain!=null&&curtain.isActiveAndEnabled;
            revealing=activeCurtain&&curtain!.OpenAnimation!=null&&curtain.OpenAnimation.isActiveAndEnabled&&
                (curtain.CloseAnimation==null||!curtain.CloseAnimation.isActiveAndEnabled);
            return MealAllowed(room.IsClosing,activeCurtain,revealing,afterBite);
        }
        internal bool Edible(FoodItem food,GameObject rest)
        {
            if(food==null||!food.isActiveAndEnabled||food.dataConfig==null||string.IsNullOrEmpty(food.dataConfig.InstanceID)||
                food.button==null||!food.button.isActiveAndEnabled||!food.button.IsInteractable()||AlreadyEaten(food))return false;
            return food.transform.IsChildOf(rest.transform);
        }
        private FoodItem[] Foods()
        {
            FreshFrame();
            var rest=GameApp.Instance?.breakObj;
            if(rest==null||!CanEatIn(rest,false,out _))return Array.Empty<FoodItem>();
            return rest.GetComponentsInChildren<FoodItem>(false)
                .Where(food=>Edible(food,rest))
                .OrderBy(f => f.dataConfig.InstanceID, StringComparer.Ordinal).ToArray();
        }

        public Result<InventoryReading> Read()
        {
            if (RoleTable.Instance == null || GameRuntimeData.Instance == null || MapManager.Instance?.ModeMapManager == null)
                return Result<InventoryReading>.Failure(CoreErrorCode.SourceUnavailable, "No local adventure inventory is active.");
            var save = GameSaveManager.GetNowSave();
            if (save == null || string.IsNullOrEmpty(save.Name) || string.IsNullOrEmpty(save.CreatedTime))
                return Result<InventoryReading>.Failure(CoreErrorCode.SourceUnavailable, "The current save identity is unavailable.");
            var role = RoleTable.Instance;
            var profile = GameRuntimeData.Instance;
            var items = new List<InventoryItem>();
            var dlc=GameConfigManager.Instance?.Dlc;
            void Add(IEnumerable<DataConfig> list, InventoryContainer container, bool pending = false)
            {
                foreach (var config in list)
                {
                    if (config?.data == null || string.IsNullOrEmpty(config.InstanceID)||dlc==null||dlc.IsBlockedItem(config)) continue;
                    config.data.TryGetValue("Id", out string definition);
                    string label = config.data.Localize("Name");
                    items.Add(new InventoryItem(config.InstanceID, definition ?? "", label ?? definition ?? "", container, pending));
                }
            }
            void AddVault(IEnumerable<DataConfig> committed, FieldInfo entering, FieldInfo leaving, InventoryContainer container)
            {
                var removed = new HashSet<string>(ReadList(leaving).Select(c => c.InstanceID), StringComparer.Ordinal);
                Add(committed.Where(c => c != null && !removed.Contains(c.InstanceID)), container);
                Add(ReadList(entering), container, true);
            }
            Add(role.cardList, InventoryContainer.Deck);
            Add(role.UnCardList, InventoryContainer.UnequippedCards);
            Add(role.relicList, InventoryContainer.EquippedRelics);
            Add(role.WithoutArmedRelicList, InventoryContainer.UnequippedRelics);
            AddVault(profile.CardData, incomingCards, outgoingCards, InventoryContainer.VaultCards);
            AddVault(profile.RelicData, incomingRelics, outgoingRelics, InventoryContainer.VaultRelics);
            Add(Foods().Select(f => f.dataConfig), InventoryContainer.LocalFood);
            var balances = new InventoryBalances((int)role.Money, profile.Money, role.San, role.MaxSan, role.isDead,
                role.SafeBoxCardCount, role.SafeBoxRelicCount, role.GetCardInBack, role.GetRelic,
                role.SafeBoxSaveMoneyCount, role.SafeBoxGetMoneyCount);
            var vault = OpenVault();
            string conditions = string.Join("/", MapManager.Instance.ModeMapManager.Level, role.CardBottomCount,
                role.CardTopCount, role.MaxAlCardCount, role.MoneyMultiplier);
            return Result<InventoryReading>.Success(new InventoryReading(InventoryJournal.Key(save.Name, save.CreatedTime), role.Id,
                items, balances, vault != null ? vault.GetInstanceID() : 0, conditions));
        }

        public Result<Unit> Apply(InventoryAction action, InventoryContainer? from, string item, Action<string> identityChanged)
        {
            if (action == InventoryAction.Eat)
            {
                var food = Foods().SingleOrDefault(f => f.dataConfig.InstanceID == item);
                if (food == null) return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "This local food is no longer present.");
                Consume(food);
                // Destroy is deferred until the end of the frame. Subsequent batch items must see the committed consumption.
                MarkEaten(food);
                return Result<Unit>.Success(Unit.Value);
            }
            var vault = OpenVault();
            if (vault == null) return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "Open the native vault to move an item.");
            if (action == InventoryAction.DepositMoney) { vault.RetainMoney(); return Result<Unit>.Success(Unit.Value); }
            if (action == InventoryAction.WithdrawMoney) { vault.ChangeMoney(); return Result<Unit>.Success(Unit.Value); }
            bool withdraw = from == InventoryContainer.VaultCards || from == InventoryContainer.VaultRelics;
            var rows = vault.GetComponentsInChildren<SafeBoxItem>(true).Where(row =>
                row != null && row.gameObject.activeSelf && row.safeBoxUI == vault && row.dataConfig?.InstanceID == item &&
                (row.transform.IsChildOf(vault.cardBox) || row.transform.IsChildOf(vault.relicBox)) == withdraw).ToArray();
            if (rows.Length != 1)
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "The native vault does not have one bound row for this source instance.");
            if (moving != null) return Result<Unit>.Failure(CoreErrorCode.Conflict, "A native vault transfer is already in progress.");
            var exact = rows[0].dataConfig;
            moving = exact;programmaticRow=rows[0].gameObject;transferRefusal=null;
            recordIdentity = identityChanged;
            try
            {
                if (withdraw) vault.PutItBack(rows[0].gameObject);
                else vault.PutIntoStore(rows[0].gameObject);
                if(transferRefusal!=null)return Result<Unit>.Failure(CoreErrorCode.Conflict,transferRefusal);
                identityChanged(exact.InstanceID);
            }
            finally { moving = null; recordIdentity = null; programmaticRow=null;transferRefusal=null; }
            return Result<Unit>.Success(Unit.Value);
        }
    }
}
