using Aura.Core.Api.Hosting;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using AuraTools.Storage;
using AuraTools.Presentation;

namespace AuraTools;

public sealed class AuraToolsModule : ICoreModule
{
    private OrdinaryStartPanel? ordinary;
    private DiagnosticPanel? diagnostics;
    private SettingsPanel? panel;
    private MediaPanel? mediaPanel;
    private WorkshopPanel? workshop;
    private AdventurePanel? adventure;
    private BattlePreviewPanel? battlePreview;
    private TacticalAdvisor? tactics;
    private RecordsPanel? records;
    public Result<Unit> Activate(ICoreSession session)
    {
        var files = session.GetService<ISystemFileApi>();
        if(!files.IsSuccess)return Result<Unit>.Failure(files.Error);
        var registered=SettingsFiles.Register(files.Value);
        if(!registered.IsSuccess)return registered;
        var preferences=new ToolPreferences(session);
        var preferencesReady=preferences.Register();if(!preferencesReady.IsSuccess)return preferencesReady;
        var scenes=SceneTools.Register(session,preferences);if(!scenes.IsSuccess)return scenes;
        diagnostics=new DiagnosticPanel(session,preferences);
        var observed=diagnostics.Register();if(!observed.IsSuccess)return observed;
        if(session.GetService<IOrdinaryStartApi>().Value is IStartSelectionApi selector)
        {
            var option=selector.RegisterRandomOption(room=>preferences.On(room,"RandomRole"));
            if(!option.IsSuccess)return Result<Unit>.Failure(option.Error);
        }
        ordinary=new OrdinaryStartPanel(session,preferences);
        var opening=ordinary.Register();if(!opening.IsSuccess)return opening;
        panel=new SettingsPanel(session,preferences){GuardDetailExit=ordinary.GuardExit,
            ReadOpeningSummary=ordinary.ReadSummary,OpeningSummary=ordinary.AppliedScope};
        var settings = panel.Register();
        if (!settings.IsSuccess) return settings;
        mediaPanel=new MediaPanel(session);
        var mediaRegistration=mediaPanel.Register();
        if(!mediaRegistration.IsSuccess)return mediaRegistration;
        panel.MediaEditor=mediaPanel;
        workshop = new WorkshopPanel(session);
        var editor = workshop.Register();
        if (!editor.IsSuccess) return editor;
        adventure = new AdventurePanel(session,preferences);
        var registeredAdventure = adventure.Register();
        if (!registeredAdventure.IsSuccess) return registeredAdventure;
        battlePreview = new BattlePreviewPanel(session);
        var preview=battlePreview.Register();
        if(!preview.IsSuccess)return preview;
        tactics=new TacticalAdvisor(session);
        var advisor=tactics.Register();
        if(!advisor.IsSuccess)return advisor;
        records=new RecordsPanel(session,preferences);
        return records.Register();
    }

    public void Deactivate(ModuleStopReason reason) { tactics?.Dispose();diagnostics?.Dispose();ordinary?.Dispose(); records?.Dispose(); workshop?.Dispose(); battlePreview?.Dispose(); adventure?.Dispose(); mediaPanel?.Dispose(); panel?.Dispose(); }
}
