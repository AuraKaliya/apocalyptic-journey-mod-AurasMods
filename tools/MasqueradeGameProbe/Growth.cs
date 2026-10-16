using System.Collections;
using System.Linq;
using Newtonsoft.Json;
using Terrias.Dll.Application;
using Terrias.Dll.Contracts;
using Terrias.Dll.GameApi;
using Terrias.Dll.Mechanics;
using Witch.UI.Window;

namespace MasqueradeGameProbe;

public sealed partial class Probe
{
    private IEnumerator Growth()
    {
        var owner = FightPlayer.Instance.Status;
        owner.MaxHp = 120; owner.CurHp = 120; owner.Defend = 30;
        yield return Play("initial");
        owner.CurHp = 80; owner.Defend = 20;
        var target = EnemyManager.Instance.enemyList.First(enemy => enemy != null && enemy.Status.CurHp > 0).Status;
        var enemyHp = target.CurHp;
        yield return Play("smile");
        Check(MasqueradeApplication.Recorded(owner)!.Health == 80 && MasqueradeApplication.Recorded(owner)!.Shield == 20
            && MasqueradeApplication.Maximum(owner)!.Health == 130 && MasqueradeApplication.Maximum(owner)!.Shield == 40,
            "smile records current vitality and grows only its maxima");
        Check(owner.CurHp == 80 && owner.Defend == 20 && target.CurHp == enemyHp,
            "smile neither damages the enemy nor grants current vitality");

        yield return Play("gild", "Vitals");
        Check(MasqueradeApplication.Recorded(owner)!.Health == 88 && MasqueradeApplication.Recorded(owner)!.Shield == 22
            && owner.CurHp == 80 && owner.Defend == 20, "gild grows both recorded vitality fields by ten percent");
        owner.GetBuff("buff_extraordinary").buffConfig.Level = 5;
        owner.GetBuff("buff_impregnable").buffConfig.Level = 1;
        owner.AddBuff("buff_toxin", 2);
        yield return Play("faces");
        Check(MasqueradeApplication.Recorded(owner)!.BuffLevel("buff_extraordinary") == 6
            && MasqueradeApplication.Recorded(owner)!.BuffLevel("buff_impregnable") == 2
            && MasqueradeApplication.Recorded(owner)!.BuffLevel("buff_toxin") == 3,
            "faces records and grows positive and negative buff stacks");
        Check(BuffApi.Level(owner, "buff_extraordinary") == 5 && BuffApi.Level(owner, "buff_toxin") == 2 && owner.Defend == 20,
            "faces does not alter live buffs or grant shield");
        yield return Play("gild", "PositiveBuffs");
        Check(MasqueradeApplication.Recorded(owner)!.BuffLevel("buff_extraordinary") == 7
            && MasqueradeApplication.Recorded(owner)!.BuffLevel("buff_impregnable") == 3
            && MasqueradeApplication.Recorded(owner)!.BuffLevel("buff_toxin") == 3,
            "gild grows all recorded positive buffs and leaves negatives unchanged");
        yield return Play("cleanse", "buff_toxin");
        Check(MasqueradeApplication.Recorded(owner)!.BuffLevel("buff_toxin") == 0
            && MasqueradeApplication.Minimum(owner)!.BuffLevel("buff_toxin") == 0 && BuffApi.Level(owner, "buff_toxin") == 2,
            "cleanse updates the negative minimum without changing the live buff");

        yield return DiscardHand();
        yield return Play("borrow", "buff_extraordinary");
        Check(BuffApi.Level(owner, "buff_extraordinary") == 7 && MasqueradeApplication.Recorded(owner)!.BuffLevel("buff_extraordinary") == 5,
            "borrow exchanges only the selected positive buff");
        Check(FightUI.cardItemList.Count == 3, "borrow draws two cards in addition to its generated staff");
        Check(BuffApi.Level(owner, "buff_impregnable") == 1 && BuffApi.Level(owner, "buff_toxin") == 2,
            "borrow preserves unselected live buffs");

        yield return DiscardHand();
        yield return Play("sorrow", mana: 3);
        Check(FightPlayer.Instance.CurPowerCount == 1 && MasqueradeApplication.Recorded(owner)!.Power == 1
            && MasqueradeApplication.Maximum(owner)!.Power == 9, "sorrow records post-payment mana and retains the previous maximum");
        Check(FightUI.cardItemList.Count == 9, "sorrow draws the recorded mana maximum through native draw");
        Check(target.CurHp == enemyHp, "sorrow no longer deals damage");
        var spent = FightPlayer.TotalCost;
        yield return Play("encore", mana: 4);
        Check(FightPlayer.Instance.CurPowerCount == 1 && MasqueradeApplication.Recorded(owner)!.Power == 4,
            "shared exchange entry exchanges mana independently");
        Check(FightPlayer.TotalCost == spent, "mana exchange does not count as additional spending");

        yield return DiscardHand();
        owner.MaxHp = 80; owner.CurHp = 40; owner.Defend = 3;
        var recordPower = MasqueradeApplication.Recorded(owner)!.Power;
        var recordBuffs = JsonConvert.SerializeObject(MasqueradeApplication.Recorded(owner)!.Buffs);
        yield return Play("change");
        Check(owner.CurHp == 88 && owner.MaxHp == 88 && owner.Defend == 22
            && RoleTable.Instance.MaxSan == 88 && RoleTable.Instance.San == 88,
            "change raises maximum health and applies exact recorded vitality");
        Check(MasqueradeApplication.Recorded(owner)!.Health == 40 && MasqueradeApplication.Recorded(owner)!.Shield == 3,
            "change writes both outgoing vitality fields to the record");
        Check(FightPlayer.Instance.CurPowerCount == 8 && MasqueradeApplication.Recorded(owner)!.Power == recordPower
            && JsonConvert.SerializeObject(MasqueradeApplication.Recorded(owner)!.Buffs) == recordBuffs
            && BuffApi.Level(owner, "buff_extraordinary") == 7,
            "change preserves mana and buffs outside its selected fields");
        Check(FightUI.cardItemList.Count == 3, "change draws two cards in addition to its generated staff");
        yield return Play("switch", "Health");
        Check(owner.CurHp == 40 && owner.MaxHp == 88 && RoleTable.Instance.MaxSan == 88
            && MasqueradeApplication.Recorded(owner)!.Health == 88,
            "lower health exchange never reduces the increased maximum");

        var before = MasqueradeStatusApi.Capture(owner, MasqueradeBuffCatalog.CanRecord);
        var beforeRecord = JsonConvert.SerializeObject(MasqueradeApplication.Recorded(owner));
        var beforeSpent = FightPlayer.TotalCost;
        var applied = MasqueradeStatusApi.TryApply(owner,
            new MasqueradeSnapshot(250, 0, 99, before.Buffs.Values), MasqueradeFields.All, MasqueradeBuffCatalog.CanRecord, () => false);
        Check(!applied && owner.MaxHp == 88 && owner.CurHp == before.Health && owner.Defend == before.Shield
            && FightPlayer.Instance.CurPowerCount == before.Power && RoleTable.Instance.MaxSan == 88 && RoleTable.Instance.San == before.Health,
            "failed state transaction rolls back vitality and permanent maximum health");
        Check(FightPlayer.TotalCost == beforeSpent && JsonConvert.SerializeObject(MasqueradeApplication.Recorded(owner)) == beforeRecord,
            "failed state transaction preserves mana spending and record data");
    }
}
