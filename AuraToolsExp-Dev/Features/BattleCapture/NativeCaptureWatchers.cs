using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private long CapturePropertyHandler(PropertyChangedEventHandler handler)
    {
        // Delegate equality is method + target. Invocation-list wrappers are freshly allocated
        // by .NET, so their managed addresses are not persistent subscription identities.
        var method = handler.Method;
        var id = identities.GetPart(handler.Target ?? RoleTable.Instance, "property-handler/" + method.Module.ModuleVersionId.ToString("N") + "/" + method.MetadataToken);
        if (entities.ContainsKey(id)) return id;
        var fields = new Dictionary<string, StateValue>();
        entities[id] = new StateEntity(id, EntityKind.StateBlock, NativeRoleWatchers.HandlerDefinition, 1, StateLifetime.Adventure, fields);
        if (handler.GetInvocationList().Length != 1) throw new NotSupportedException("A stored property handler must be a single delegate.");
        if (method.DeclaringType?.DeclaringType == typeof(PropertyWatcher) && handler.Target != null && ReadField(handler.Target, "propertyName") is string property && ReadField(handler.Target, "action") is Delegate action)
        {
            var argument = action is Action ? "none" : action is Action<int> ? "int" : action is Action<string> ? "string" : "unsupported";
            fields["property"] = StateValue.Text(property); fields["argument"] = StateValue.Text(argument);
            fields["action"] = StateValue.Reference(CaptureDelegate(action, 1, 0));
            if (argument != "none")
            {
                if (!ReferenceEquals(ReadField(handler.Target, "classBody"), RoleTable.Instance)) throw new NotSupportedException("PropertyWatcher source is not the captured RoleTable.");
                if (NativeRoleWatchers.PropertyField(property) == null) Gap("unsupported-watcher-property", property, "No reviewed raw RoleTable property binding.");
            }
        }
        else fields["callback"] = StateValue.Reference(CaptureDelegate(handler, 1, 0,
            identities.GetPart(handler.Target ?? RoleTable.Instance, "property-handler-callback/" + method.Module.ModuleVersionId.ToString("N") + "/" + method.MetadataToken)));
        entities[id] = new StateEntity(id, EntityKind.StateBlock, NativeRoleWatchers.HandlerDefinition, 1, StateLifetime.Adventure, fields); return id;
    }
    private void CapturePropertySubscriptions(object role)
    {
        var listeners = ReadField(role, "PropertyChanged") as PropertyChangedEventHandler;
        adventure[NativeRoleWatchers.Subscriptions] = StateValue.References(listeners == null ? Array.Empty<long>() : listeners.GetInvocationList().Cast<PropertyChangedEventHandler>().Select(CapturePropertyHandler));
    }
}
