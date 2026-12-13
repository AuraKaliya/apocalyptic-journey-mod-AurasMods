using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private readonly Dictionary<string, Declaration> cyclingBuffs = new(StringComparer.Ordinal);
    internal Func<StatusManager,string,CareerStackGain,Action?>? SeatStack;
    private Turn? grantingTurn;
    private long stackGrantNumber;

    internal sealed class StackGrant
    {
        internal readonly CareerStackGain Gain;
        internal readonly Action Complete;
        internal StackGrant(CareerStackGain gain, Action complete) { Gain = gain; Complete = complete; }
    }

    internal StackGrant? CaptureStackGain(StatusManager? body, string buff, int before, int amount, BuffItemConfig? existing = null)
    {
        if(body!=null&&body.fatherObject is OtherPlayer&&amount>0&&cyclingBuffs.TryGetValue(buff,out var seatRule)&&
            !NativeCareerStatusImage.Restoring(body,buff)&&(existing==null||ReferenceEquals(body.GetBuff(buff)?.buffConfig,existing)))
        {
            var stack=new CareerStackGain(Math.Max(0,before),amount,seatRule.Spec.StackPeriod);
            if(SeatStack?.Invoke(body,buff,stack) is {} complete)return new StackGrant(stack,complete);
            return null;
        }
        if (!cyclingBuffs.TryGetValue(buff, out var declaration) || amount <= 0 || body == null ||
            !ReferenceEquals(body, FightPlayer.Instance?.Status) || !IsLocalBuffOwner(body) || NativeCareerStatusImage.Restoring(body, buff) ||
            existing != null && !ReferenceEquals(body.GetBuff(buff)?.buffConfig, existing) ||
            FightManager.Instance is not FightManager fight || fight.IsFake || !Living(fight, body) ||
            cards.Current is not ScopeRef scope || !scopes.IsLive(scope) ||
            RoleTable.Instance?.Career?.scriptExecutor is not ScriptExecutor career || !ReferenceEquals(career.Self, body)) return null;
        var owner = Ensure(declaration, career);
        var recipient = declaration.Handlers.FirstOrDefault(h => h.Key.IsActive);
        if (!owner.Battle.Equals(scope) || recipient.Value == null) return null;
        var gain = new CareerStackGain(Math.Max(0, before), amount, declaration.Spec.StackPeriod);
        var original=trackingGrant;
        bool ownerOrder=original is {OwnerStack:true}&&original.Status==buff&&ReferenceEquals(original.Body,body)&&
            original.Frame!=null&&ReferenceEquals(original.Frame,Effects.NativeCombatEffects.CurrentBuffFrame);
        var parent = grantingTurn;
        string origin = "StackGrant/" + (++stackGrantNumber).ToString(System.Globalization.CultureInfo.InvariantCulture);
        bool Open() => cards.Current.Equals(scope) && scopes.IsLive(scope) && Live(owner) && recipient.Key.IsActive &&
            ReferenceEquals(FightManager.Instance, fight) && Living(fight, body) && IsLocalBuffOwner(body);
        return new StackGrant(gain, () =>
        {
            if (!Open()) return;
            var turn = new Turn(this, owner, career, CareerMoment.StackGained, buff, 0, null, recipient.Key, Open)
            {
                StackGain = gain, StackSource = parent, Prelude = parent?.Prelude, PaidRound = parent?.PaidRound ?? 0, frozenTradeAction = origin
            };
            try { recipient.Value(turn); if(ownerOrder)original!.CompletedStack=gain; }
            catch (Exception ex) { Diag.For(log, "career.stack-grant-failed")?.Write(("buff", buff), ("reason", ex.GetBaseException())); }
            finally { turn.Closed = true; }
        });
    }

    private sealed partial class Turn : ICareerStackGainTurn
    {
        public CareerStackGain? StackGain { get; internal set; }
        internal Turn? StackSource;
        public bool WasGrantedBy(ICareerTurn turn) => StackSource != null && ReferenceEquals(StackSource, turn);
    }
}
