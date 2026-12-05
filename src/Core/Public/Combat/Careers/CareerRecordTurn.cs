using System;
using System.Collections.Generic;

namespace Aura.Core.Api.Combat.Careers;

/// <summary>Original real local combatant and personal native role. A missing record is null. Writes compare the original record and preserve other fields.</summary>
public interface ICareerRecordTurn : ICareerBoardTurn
{
    string AdventureIdentity { get; }
    string? ReadRoleRecord(string field);
    CareerRecordReceipt GetRoleRecordReceipt(string field);
    void WriteRoleRecord(string field,string? expected,string value);
    string RecordAction {get;}
    bool SubmitRoleRecord(string originalAction,string field,string? expected,string value,CareerStatusImage? nextStatus,
        CareerStatusFields fields,IReadOnlyCollection<string> excludedBuffs,string? replaceBattleCards=null);
    void RestoreDeclaredCardTagsOnce(string migration,IReadOnlyCollection<string> tags);
    CareerStatusImage CaptureStatus(IReadOnlyCollection<string> excludedBuffs);
    bool RestoreStatus(CareerStatusImage image,CareerStatusFields fields,IReadOnlyCollection<string> excludedBuffs,string? replaceCurrentBattleCards=null);
    int AvailableHandSlots {get;}
    void Strike(int amount);
}

public sealed class CareerRecordReceipt
{
    public string ConfirmedOperation{get;} public int Pending{get;} public string Reason{get;}
    internal CareerRecordReceipt(string confirmed,int pending,string reason){ConfirmedOperation=confirmed;Pending=pending;Reason=reason;}
}
