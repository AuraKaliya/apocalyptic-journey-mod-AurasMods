using Aura.Core.Api.Hosting;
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
    private RecordsPanel? records;
    public Result<Unit> Activate(ICoreSession session)
    {
        var files = session.GetService<ISystemFileApi>();
        if(!files.IsSuccess)return Result<Unit>.Failure(files.Error);
        var registered=LegacySettings.Register(files.Value);
        if(!registered.IsSuccess)return registered;
        var preferences=new ToolPreferences(session);
        var preferencesReady=preferences.Register();if(!preferencesReady.IsSuccess)return preferencesReady;
        diagnostics=new DiagnosticPanel(session,preferences);
        var observed=diagnostics.Register();if(!observed.IsSuccess)return observed;
        ordinary=new OrdinaryStartPanel(session,preferences);
        var opening=ordinary.Register();if(!opening.IsSuccess)return opening;
        panel=new SettingsPanel(session,preferences);
        var settings = panel.Register();
        if (!settings.IsSuccess) return settings;
        mediaPanel=new MediaPanel(session);
        var mediaRegistration=mediaPanel.Register();
        if(!mediaRegistration.IsSuccess)return mediaRegistration;
        workshop = new WorkshopPanel(session);
        var editor = workshop.Register();
        if (!editor.IsSuccess) return editor;
        adventure = new AdventurePanel(session,preferences);
        var registeredAdventure = adventure.Register();
        if (!registeredAdventure.IsSuccess) return registeredAdventure;
        var companions = CompanionPanel.Register(session);
        if (!companions.IsSuccess) return companions;
        var familiar=FamiliarRosterLauncher.Register(session);
        if(!familiar.IsSuccess)return familiar;
        battlePreview = new BattlePreviewPanel(session);
        var preview=battlePreview.Register();
        if(!preview.IsSuccess)return preview;
        records=new RecordsPanel(session,preferences);
        return records.Register();
    }

    public void Deactivate(ModuleStopReason reason) { diagnostics?.Dispose();ordinary?.Dispose(); records?.Dispose(); workshop?.Dispose(); battlePreview?.Dispose(); adventure?.Dispose(); mediaPanel?.Dispose(); panel?.Dispose(); }
}
