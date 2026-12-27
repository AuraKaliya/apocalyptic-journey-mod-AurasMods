using System;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting;
using Aura.Core.Hosting.Modules;
using Data.Save;
using Witch;

namespace Aura.Core.Inventory;

// A frozen batch never grows when a later setting changes. Advancing the
// cursor before the native call also prevents a failed attempt being replayed.
internal sealed class LocalMealCursor
{
    private readonly int portions,limit;
    private int position,eaten;
    private bool done,uncertain;
    // The native click settled the first portion before this cursor was created.
    internal string Feedback()
    {
        int missing=Math.Min(portions,limit)-eaten;
        if(missing<=0)return "";
        int skipped=missing-(uncertain?1:0);
        return "已享用 "+(1+eaten)+" 份"+(skipped>0?"，未执行 "+skipped+" 份":"")+
            (uncertain?"，另有 1 份结果待核对。":"。");
    }
    internal LocalMealCursor(int portions,int limit){this.portions=portions;this.limit=limit;}
    internal bool Advance(int currentLimit,Func<int,bool> eat)
    {
        if(done)return true;
        done=true;
        int maximum=Math.Min(limit,currentLimit);
        while(position<portions&&eaten<maximum)
        {
            try{if(!eat(position++))continue;}
            catch{uncertain=true;throw;}
            eaten++;
        }
        return done=position>=portions||eaten>=maximum;
    }
}

internal sealed partial class InventoryService
{
    private sealed class MealPolicy
    {
        internal readonly SessionAccess Access;
        internal readonly Func<ScopeRef,int> Limit;
        internal MealPolicy(SessionAccess access,Func<ScopeRef,int> limit){Access=access;Limit=limit;}
        internal int Read(ScopeRef scope)
        {
            using (ExecutionGuard.Restrict(Access))return Math.Clamp(Limit(scope),0,128);
        }
    }

    private MealPolicy? mealPolicy;
    private object? currentBatch;
    private Result<IDisposable> RegisterMealBatch(SessionAccess access,Func<ScopeRef,int> portionLimit)
    {
        var check=access.CheckControl();
        if(!check.IsSuccess)return Result<IDisposable>.Failure(check.Error);
        if(portionLimit==null)return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"缺少美餐策略。");
        if(mealPolicy!=null)return Result<IDisposable>.Failure(CoreErrorCode.Conflict,"已有本机美餐策略。");
        var policy=mealPolicy=new MealPolicy(access,portionLimit);
        void Release()
        {
            if(ReferenceEquals(mealPolicy,policy)){mealPolicy=null;currentBatch=null;}
            access.RemoveCleanup(Release);
        }
        access.OnClose(Release);
        return Result<IDisposable>.Success(new ReleaseAction(Release));
    }

    // Only scene-local FoodItem objects belong to this path. Shared stock is claimed
    // separately by the host and never inferred from a food definition or a table row.
    private bool OnLocalBite(FoodItem first)
    {
        if(mealPolicy is not {} policy||native is not NativeInventoryHost host)return false;
        var access=policy.Access;
        try
        {
            var rest=GameApp.Instance?.breakObj;
            var role=RoleTable.Instance;
            if(rest==null||!rest.activeInHierarchy||!first.transform.IsChildOf(rest.transform)||
                !access.HasLocalPlayer||role==null||role.Id!=access.LocalPlayer.Id)return false;
            var active=access.Resolve(ScopeKind.Adventure,access.Runtime,OwnerRef.System);
            if(!active.IsSuccess)return false;
            var scope=active.Value;
            if(currentBatch!=null)return true;
            int limit=policy.Read(scope);
            if(limit<=1||first.dataConfig.data==null||!first.dataConfig.data.TryGetValue("Id",out var firstId))return false;
            var player=access.LocalPlayer;
            // The native click has settled the first portion, including its audio.
            // Capture this rest once and finish before Unity renders another frame.
            if(!NativeInventoryHost.CanEatIn(rest,true,out bool revealing))return false;
            var portions=rest.GetComponentsInChildren<FoodItem>(false)
                .Where(f=>!ReferenceEquals(f,first)&&host.Edible(f,rest))
                .OrderBy(f=>f.GetInstanceID()).Select(f=>(Item:f,Data:f.dataConfig,Id:f.dataConfig.InstanceID)).ToArray();
            var operation="local-meal/"+Guid.NewGuid().ToString("N");
            int consumed=1;
            void Report()=>Diag.For(log,"inventory.meal")?.Write(("operation",operation),("provider",access.Provider.Value),
                ("revealing",revealing),("limit",limit),("available",portions.Length+1),("consumed",consumed));
            if(portions.Length==0){Report();return false;}
            var token=currentBatch=new object();
            var cursor=new LocalMealCursor(portions.Length,limit-1);
            bool Live()=>ReferenceEquals(currentBatch,token)&&ReferenceEquals(mealPolicy,policy)&&ReferenceEquals(native,host)&&
                NativeInventoryHost.CanEatIn(rest,true,out _)&&
                access.HasLocalPlayer&&access.CheckWrite(scope).IsSuccess&&ReferenceEquals(role,RoleTable.Instance)&&
                role.Id==access.LocalPlayer.Id;
            bool TryEat(int index)
            {
                var part=portions[index];
                var food=part.Item;
                if(!Live()||!host.Edible(food,rest)||!ReferenceEquals(food.dataConfig,part.Data)||food.dataConfig.InstanceID!=part.Id)
                {
                    Diag.For(log,"inventory.item")?.Write(("operation",operation),("provider",access.Provider.Value),
                        ("player",role.Id),("instance",part.Id),("status","skipped"),("reason","portion-unavailable"));
                    return false;
                }
                // Suppress individual signals; the batch owns a single signal
                // after its last slice. Native health and revive rules still run.
                var previous=Dining;
                Dining=(operation,part.Id);
                try{NativeInventoryHost.Consume(food,quiet:true);}
                finally{Dining=previous;}
                if(!host.AlreadyEaten(food))throw new InvalidOperationException("Missing native meal confirmation.");
                consumed++;
                Diag.For(log,"inventory.item")?.Write(("operation",operation),("provider",access.Provider.Value),
                    ("player",role.Id),("instance",part.Id),("status","applied"),("hp",role.San+"/"+role.MaxSan));
                return true;
            }
            try
            {
                cursor.Advance(limit-1,TryEat);
            }
            catch(Exception ex){access.ReportCallback("inventory.meal-batch-failed",ex);}
            finally{currentBatch=null;Report();}
            if(ReferenceEquals(role,RoleTable.Instance)&&access.HasLocalPlayer&&access.LocalPlayer.Equals(player)&&
                access.CheckRead(scope).IsSuccess&&rest!=null&&rest.activeInHierarchy&&ReferenceEquals(GameApp.Instance?.breakObj,rest))
            {
                string message=cursor.Feedback();
                if(message.Length!=0)
                    try{Witch.UI.UIManager.Instance?.ShowTip(message);}
                    catch(Exception ex){access.ReportCallback("inventory.meal-presentation-failed",ex);}
                try{CompletedMeal?.Invoke(scope,player,operation,firstId);}
                catch(Exception ex){access.ReportCallback("inventory.meal-presentation-failed",ex);}
            }
            return true;
        }
        catch(Exception ex){currentBatch=null;access.ReportCallback("inventory.meal-batch-failed",ex);return false;}
    }
}
