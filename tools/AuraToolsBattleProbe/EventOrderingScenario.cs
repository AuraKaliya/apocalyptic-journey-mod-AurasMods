using System;
using System.Collections.Generic;

namespace AuraToolsBattleProbe;

public interface IOrderingEvents
{
    void Add(string name, long owner, Action action, int disposal = 0);
    void Remove(string name, long owner);
    void Clear(int disposal);
    void Emit(string name);
}

public static class EventOrderingScenario
{
    public static string[] Run(IOrderingEvents events)
    {
        var log = new List<string>();
        var nested = false;
        events.Add("nested", 1, () =>
        {
            log.Add("A");
            if (nested) return;
            nested = true;
            events.Add("nested", 1, () => log.Add("tail-once"), 1);
            events.Remove("nested", 2);
            events.Add("nested", 2, () => log.Add("replacement"));
            events.Add("nested", 3, () => log.Add("new-owner"), 2);
            events.Emit("nested");
        });
        events.Add("nested", 2, () => log.Add("removed-body"));
        events.Emit("nested"); log.Add("boundary-1");
        events.Emit("nested"); log.Add("boundary-2");
        events.Remove("nested", 1);
        events.Add("nested", 4, () => log.Add("reused-slot"));
        events.Emit("nested"); log.Add("boundary-3");
        events.Clear(2); events.Emit("nested"); log.Add("boundary-4");
        events.Add("mutation", 10, () => { log.Add("remove-current-body"); events.Clear(2); }, 2);
        events.Add("mutation", 10, () => log.Add("shifted-body"));
        events.Emit("mutation"); log.Add("boundary-5");
        events.Emit("mutation");
        return log.ToArray();
    }
}
