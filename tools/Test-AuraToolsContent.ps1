$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$skinModule = Join-Path $repoRoot "tools/modules/SkinPackageValidation.psm1"
$modConfig = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "AuraToolsExp\ModConfig.json") | ConvertFrom-Json
if ([string]$modConfig.ModVersion -notmatch '^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$' `
        -or $modConfig.MustSame -ne $false) {
    throw "AuraToolsExp must use semantic release metadata without a global exact-version lobby gate."
}

$protocolManifest = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "AuraToolsExp\protocol.compatibility.json") |
    ConvertFrom-Json
$requiredProtocolFeatures = @{
    "gameplay.random-role" = @(2, 2)
    "presentation.skin" = @(1, 1)
    "multiplayer.mod-sync" = @(1, 2)
    "presentation.pixel-emoji" = @(2, 2)
    "records.damage-meter" = @(5, 5)
    "presentation.event-cg" = @(2, 2)
    "records.match-replay" = @(17, 17)
}
if ($protocolManifest.schemaVersion -ne 1 `
        -or $protocolManifest.releaseBaseline -ne $modConfig.ModVersion `
        -or $protocolManifest.globalExactModVersionRequired -ne $false) {
    throw "AuraToolsExp protocol inventory must disable the global exact-version gate."
}
foreach ($entry in $requiredProtocolFeatures.GetEnumerator()) {
    $feature = @($protocolManifest.features | Where-Object id -eq $entry.Key)
    if ($feature.Count -ne 1 `
            -or [int]$feature[0].minimumSupportedVersion -ne $entry.Value[0] `
            -or [int]$feature[0].currentVersion -ne $entry.Value[1] `
            -or @($feature[0].requiredCapabilities).Count -eq 0 `
            -or [string]::IsNullOrWhiteSpace([string]$feature[0].fallback)) {
        throw "AuraToolsExp protocol inventory is incomplete or invalid: $($entry.Key)"
    }
}
$damageProtocol = @($protocolManifest.features | Where-Object id -eq "records.damage-meter")[0]
if ([int]$damageProtocol.minimumReadableVersion -ne 3) {
    throw "AuraToolsExp damage-meter protocol inventory must distinguish v5 live networking from v3 persisted-data migration."
}
$replayProtocol = @($protocolManifest.features | Where-Object id -eq "records.match-replay")[0]
$requiredReplayCapabilities = @(
    "causal-transactions.v2",
    "perspective-visible-state.v1",
    "resolved-instruction-stream.v1",
    "unified-transaction-order.v1",
    "deterministic-visible-reducer.v1",
    "visible-state-checkpoints.v1",
    "native-resource-projection.v3",
    "measured-native-layout.v1",
    "native-prefab-presentation.v1",
    "shared-mod-presentation.v1",
    "observed-overlap-tracks.v1",
    "visual-state-commit.v1",
    "native-card-view.v1",
    "observed-presentation-timeline.v3",
    "native-fight-ui.v1",
    "native-renderer-profile.v1",
    "pixel-readback-preflight.v1",
    "shared-presentation-modules.v1",
    "incremental-persistence.v1",
    "crash-resumable-finalization.v1",
    "owner-qualified-replay-extensions.v1")
if (@(Compare-Object @($replayProtocol.requiredCapabilities) $requiredReplayCapabilities).Count -ne 0 `
        -or $replayProtocol.fallback -ne "reject-structured-replay-and-retain-summary-analysis-verified-mp4") {
    throw "AuraToolsExp match-replay v17 protocol capabilities or fallback are incomplete."
}

Import-Module $skinModule -Force
$skinValidation = Test-SkinPackageContent -PackagePath (
    Join-Path $repoRoot "AuraToolsExp\SharedResources\Skins\package.json")
if ($skinValidation.Package.packageId -ne "AuraToolsExp.BundledSkins" `
        -or $skinValidation.ParticipantKind -ne "Tool") {
    throw "AuraToolsExp bundled skin package identity or Tool ownership is invalid."
}

$officialSummerSkins = @($skinValidation.Skins | Where-Object {
    $_.TargetCareerId -eq "career_1" `
        -and $_.SkinId -eq "AuraToolsExp.career_1.summer_cool"
})
if ($officialSummerSkins.Count -ne 1) {
    throw "AuraToolsExp must publish its official career_1 summer skin exactly once."
}
$terriasSkins = @($skinValidation.Skins | Where-Object {
    ($_.TargetCareerId -eq "Terrias_wuna_wuna" -and $_.SkinId -eq "AuraToolsExp.Terrias_wuna_wuna.summer_cool") `
        -or ($_.TargetCareerId -eq "Terrias_columbina_columbina" -and $_.SkinId -eq "AuraToolsExp.Terrias_columbina_columbina.restore_colors")
})
if ($terriasSkins.Count -ne 2) {
    throw "AuraToolsExp must own both currently bundled Terrias replacement skins."
}

$matchSettings = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "AuraToolsExp\Config\MatchExperienceSettings.json") | ConvertFrom-Json
$standardPreset = @($matchSettings.autoBattle.gameParameters.presets | Where-Object id -eq "standard")
if ($matchSettings.schemaVersion -ne 32 `
        -or $matchSettings.starterDeck.schemaVersion -ne 2 `
        -or $matchSettings.starterDeck.globalProfile.cardIds.Count -ne 0 `
        -or $matchSettings.starterDeck.globalProfile.relicIds.Count -ne 0 `
        -or $matchSettings.starterDeck.PSObject.Properties.Name -contains "selectedProfileByRole" `
        -or $matchSettings.starterDeck.PSObject.Properties.Name -contains "preferRoleModProfile" `
        -or $matchSettings.feast.schemaVersion -ne 2 `
        -or $matchSettings.feast.cg.schemaVersion -ne 1 `
        -or $matchSettings.feast.enabled -ne $true `
        -or $matchSettings.feast.cg.enabled -ne $true `
        -or $matchSettings.feast.PSObject.Properties.Name -contains "playCg" `
        -or @($matchSettings.autoBattle.modelRiskAcknowledgements).Count -ne 0 `
        -or $matchSettings.autoBattle.PSObject.Properties.Name -contains "experimentalModelAcknowledgement" `
        -or $matchSettings.cardRefresh.enabled -ne $false `
        -or $matchSettings.autoBattle.enabled -ne $false `
        -or $matchSettings.autoBattle.training.preset -ne "steady" `
        -or $matchSettings.autoBattle.simulation.scenarioId -ne "witch.world-simulation.standard-v2" `
        -or $matchSettings.autoBattle.simulation.difficultyId -ne "normal" `
        -or $standardPreset.Count -ne 1 `
        -or $standardPreset[0].partnerId -ne "Partner_10001" `
        -or $standardPreset[0].preferredDeckSizeMinimum -ne 15) {
    throw "AuraToolsExp match-experience configuration contract is invalid."
}
if ($matchSettings.matchRecords.enabled -ne $false `
        -or $matchSettings.matchRecords.statistics.enabled -ne $true `
        -or $matchSettings.matchRecords.statistics.displayMode -ne "Table" `
        -or $matchSettings.matchRecords.statistics.displayScope -ne "Fight" `
        -or $matchSettings.matchRecords.statistics.teamFilter -ne "All" `
        -or $matchSettings.matchRecords.statistics.captureTeamAvatars -ne $false `
        -or $matchSettings.matchRecords.statistics.uiRefreshIntervalMs -ne 1000 `
        -or $matchSettings.matchRecords.statistics.submitBatchIntervalMs -ne 250 `
        -or $matchSettings.matchRecords.statistics.maxEventsPerBatch -ne 24 `
        -or $matchSettings.matchRecords.replay.enabled -ne $false `
        -or $matchSettings.matchRecords.replay.autoRecordLimit -ne 20 `
        -or $matchSettings.matchRecords.replay.chunkTargetBytes -ne 262144) {
    throw "AuraToolsExp match-record shipped defaults are invalid."
}

$rootSettings = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "AuraToolsExp\Config\AuraTools.json") | ConvertFrom-Json
$audioSettings = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "AuraToolsExp\Config\AudioSettings.json") | ConvertFrom-Json
$pixelEmojiSettings = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "AuraToolsExp\Config\PixelEmojiSettings.json") | ConvertFrom-Json
if ($rootSettings.schemaVersion -ne 2 `
        -or $audioSettings.schemaVersion -ne 7 `
        -or $null -ne $audioSettings.audioSystemVersion `
        -or $audioSettings.voice.enabled -ne $true `
        -or $null -eq $audioSettings.voice.bindings `
        -or $rootSettings.cardVisual.configFile -ne "CardVisualSettings.json" `
        -or $rootSettings.pixelEmoji.configFile -ne "PixelEmojiSettings.json" `
        -or $pixelEmojiSettings.schemaVersion -ne 1 `
        -or $pixelEmojiSettings.enabled -ne $false `
        -or $pixelEmojiSettings.syncRemote -ne $true `
        -or $pixelEmojiSettings.maxFavorites -ne 64) {
    throw "AuraToolsExp pixel emoji bundled config defaults drifted."
}

$loggingSettings = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "AuraToolsExp\Config\LoggingSettings.json") | ConvertFrom-Json
if ($loggingSettings.schemaVersion -ne 5 `
        -or $loggingSettings.minimumLevel -ne "Info" `
        -or $loggingSettings.performanceDiagnostics -ne $false `
        -or $loggingSettings.mirrorUnityLog -ne $false `
        -or $loggingSettings.mirrorCommandsLog -ne $false `
        -or $loggingSettings.PSObject.Properties.Name -contains "enabledSources") {
    throw "AuraToolsExp logging configuration contract is invalid."
}

$skillCgSettings = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "AuraToolsExp\Config\SkillCgSettings.json") | ConvertFrom-Json
if ($skillCgSettings.schemaVersion -ne 10 `
        -or $skillCgSettings.disableAfterFailures -ne $true `
        -or $null -ne $skillCgSettings.PSObject.Properties["lowHealthThreshold"] `
        -or @($skillCgSettings.roleEntries.PSObject.Properties).Count -ne 0 `
        -or @($skillCgSettings.roleSelections.PSObject.Properties).Count -ne 0 `
        -or @($skillCgSettings.manualRoleEntries).Count -ne 0 `
        -or $skillCgSettings.legacyRoleRulesMigrated -ne $true `
        -or $null -ne $skillCgSettings.PSObject.Properties["roles"] `
        -or $skillCgSettings.eventCg.enabled -ne $true `
        -or $skillCgSettings.eventCg.syncRemote -ne $true `
        -or $skillCgSettings.eventCg.schemaVersion -ne 3 `
        -or @($skillCgSettings.eventCg.scenes.PSObject.Properties).Count -ne 7 `
        -or @($skillCgSettings.eventCg.scenes.PSObject.Properties.Value | Where-Object { $_.enabled -ne $true }).Count -ne 0 `
        -or $null -ne $skillCgSettings.eventCg.PSObject.Properties["specialBattleIds"] `
        -or $null -ne $skillCgSettings.eventCg.PSObject.Properties["backgroundResource"] `
        -or $null -ne $skillCgSettings.PSObject.Properties["preloadOnFightStart"]) {
    throw "AuraToolsExp unified CG configuration contract is invalid."
}

$registration = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "AuraToolsExp\SharedResources\aura.registration.json") | ConvertFrom-Json
$cgRegistry = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "AuraToolsExp\SharedResources\cg.registry.json") | ConvertFrom-Json
& (Join-Path $PSScriptRoot 'Test-OfficialFeastCg.ps1')
$terriasRegistration = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "Terrias\SharedResources\aura.registration.json") | ConvertFrom-Json
$terriasCgRegistry = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "Terrias\SharedResources\cg.registry.json") | ConvertFrom-Json
$officialSkillCg = @($cgRegistry.entries | Where-Object {
    $_.subjectType -eq "role" `
        -and @($_.signals) -contains "aura.role.skill.committed" `
        -and $_.cgId -in @(
        "official.career_1.careercard_1",
        "official.career_3.careercard_4")
})
$officialFeastCg = @($cgRegistry.entries | Where-Object {
    $_.subjectType -eq "role" -and @($_.signals) -contains "aura.role.feast.completed"
})
$ronoveFeastCg = @($officialFeastCg | Where-Object {
    $_.cgId -eq "ronove.feast"
})
$ronoveFeastResource = @($registration.resources | Where-Object {
    $_.moduleId -eq "CG" `
        -and $_.featureId -eq "Feast" `
        -and $_.scopeId -eq "RonoveEmberOfTheEnd_ronoveCareer_navva" `
        -and $_.resourceId -eq "template.ronove"
})
$officialLowHealthCg = @($cgRegistry.entries | Where-Object {
    $_.subjectType -eq "role" -and @($_.signals) -contains "aura.role.low-health.entered"
})
$eventCg = @($cgRegistry.entries | Where-Object {
    $_.subjectType -eq "event"
})
$terriasSkillCg = @($terriasCgRegistry.entries | Where-Object {
    $_.subjectType -eq "role" `
        -and @($_.signals) -contains "aura.role.skill.committed" `
        -and $_.cgId -in @(
        "loneer.morning-star-prayer",
        "wuna.white-sun-prayer",
        "columbina.homesickness")
})
$terriasCardUseCg = @($terriasCgRegistry.entries | Where-Object {
    $_.subjectType -eq "card" `
        -and @($_.signals) -contains "aura.card.use.presentation-committed" `
        -and $_.cgId -eq "terrias.blazing-crown-collapse"
})
$terriasFeastCg = @($terriasCgRegistry.entries | Where-Object {
    $_.subjectType -eq "role" `
        -and @($_.signals) -contains "aura.role.feast.completed" `
        -and $_.cgId -in @("loneer.feast", "wuna.feast", "columbina.feast", "olimya.feast")
})
$allCgEntries = @($cgRegistry.entries) + @($terriasCgRegistry.entries)
$legacyCgFieldsPresent = @($allCgEntries | Where-Object {
    $null -ne $_.PSObject.Properties["kind"] `
        -or $null -ne $_.PSObject.Properties["targetRoleIds"] `
        -or $null -ne $_.PSObject.Properties["skillIds"] `
        -or $null -ne $_.PSObject.Properties["cardIds"]
}).Count -ne 0
$invalidSemanticCg = @($allCgEntries | Where-Object {
    [string]::IsNullOrWhiteSpace([string]$_.subjectType) `
        -or @($_.subjectIds).Count -eq 0 `
        -or @($_.signals).Count -eq 0
}).Count -ne 0
$invalidSkillCgFacts = @($officialSkillCg + $terriasSkillCg | Where-Object {
    @($_.match.facts.skillId).Count -ne 1
}).Count -ne 0
$invalidEventScene = @($eventCg | Where-Object {
    $_.media.type -ne "scene" `
        -or $_.scene.layoutId -ne "team-poster.v3" `
        -or $_.scene.maximumParticipants -ne 8 `
        -or [string]::IsNullOrWhiteSpace([string]$_.scene.backgroundAsset.ownerModId) `
        -or [string]::IsNullOrWhiteSpace([string]$_.scene.backgroundAsset.assetId) `
        -or [string]::IsNullOrWhiteSpace([string]$_.scene.roleLayerOwnerModId) `
        -or [string]::IsNullOrWhiteSpace([string]$_.scene.roleLayerAssetPrefix)
}).Count -ne 0
$terminalEventCg = @($eventCg | Where-Object {
    @($_.signals) -notcontains "aura.battle.opening"
})
$openingEventCg = @($eventCg | Where-Object {
    @($_.signals) -contains "aura.battle.opening"
})
$victoryEventCg = @($eventCg | Where-Object {
    @($_.signals) -contains "aura.battle.outcome.victory"
})
$cardVisualRegistry = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "AuraToolsExp\card-visual.registry.json") | ConvertFrom-Json
$cardVisualSettings = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "AuraToolsExp\Config\CardVisualSettings.json") | ConvertFrom-Json
$terriasTheme = @($cardVisualRegistry.themes | Where-Object themeId -eq "terrias")
$foilEffect = @($cardVisualRegistry.effects | Where-Object effectId -eq "foil-holo")
$stardustEffect = @($cardVisualRegistry.effects | Where-Object effectId -eq "stardust")
$solarFramePreset = @($terriasTheme[0].mappingPreset | Where-Object skinId -eq "solar")
$morningStarFramePreset = @($terriasTheme[0].mappingPreset | Where-Object skinId -eq "morning-star")
$stellarOvertureCardIds = @(
    "Terrias_terrias_stellar_overture_start",
    "Terrias_terrias_stellar_overture_sustain",
    "Terrias_terrias_stellar_overture_turn",
    "Terrias_terrias_stellar_overture_close")
$solarFramePackMismatch = @(Compare-Object @($solarFramePreset[0].cardPackIds) @("Terrias_terrias_cardpack_solar_ember_crown_canopy")).Count -ne 0
$morningStarFramePackMismatch = @(Compare-Object @($morningStarFramePreset[0].cardPackIds) @("Terrias_terrias_cardpack_morning_star_overture")).Count -ne 0
$morningStarExplicitMismatch = @(Compare-Object @($morningStarFramePreset[0].cardIds) $stellarOvertureCardIds).Count -ne 0
$stardustMappingMismatch = @(Compare-Object @($stardustEffect[0].mappingPreset[0].cardIds) $stellarOvertureCardIds).Count -ne 0
$audioRegistry = Get-Content -Raw -Encoding UTF8 -LiteralPath (
    Join-Path $repoRoot "Terrias\SharedResources\audio.registry.json") | ConvertFrom-Json
$voiceProviders = @($audioRegistry.providers | Where-Object { $_.match.stages.Count -gt 0 })
$skillVoiceProviders = @($audioRegistry.providers | Where-Object kind -eq "SkillVoice")
$expectedSkillVoiceSlots = @{
    "Terrias.Wuna.WhiteSunPrayer" = 1
    "Terrias.Wuna.GraveSong" = 2
    "Terrias.Columbina.EternalTide" = 1
    "Terrias.Columbina.Homesickness" = 2
}
$skillVoiceMismatch = @($skillVoiceProviders | Where-Object {
    -not $expectedSkillVoiceSlots.ContainsKey([string]$_.providerId) `
        -or [int]$_.match.skillSlot -ne [int]$expectedSkillVoiceSlots[[string]$_.providerId] `
        -or @($_.match.stages).Count -ne 1 `
        -or [string]$_.match.stages[0] -ne "Committed" `
        -or $null -ne $_.match.cardIds
}).Count -ne 0
$visualBundle = Join-Path $repoRoot "AuraToolsExp\ModResource\VisualBundles\auratools_visuals"
if ($registration.schemaVersion -ne 4 `
        -or $registration.ownerModId -ne "AuraToolsExp" `
        -or $registration.participantKind -ne "Tool" `
        -or [long]$registration.packageVersion -lt 1 `
        -or $cgRegistry.ownerModId -ne "AuraToolsExp" `
        -or $cgRegistry.schemaVersion -ne 4 `
        -or $cgRegistry.protocol.preferredVersion -ne 4 `
        -or $officialSkillCg.Count -ne 2 `
        -or $ronoveFeastCg.Count -ne 1 `
        -or @($ronoveFeastCg[0].subjectIds | Where-Object { $_ -in @(
            "RonoveEmberOfTheEnd_ronoveCareer_navva", "navva") }).Count -ne 2 `
        -or $ronoveFeastCg[0].media.resource -ne "CG/Role/RonoveEmberOfTheEnd_ronoveCareer_navva/Feast/AuraToolsExp/template.ronove/content.png" `
        -or $ronoveFeastResource.Count -ne 1 `
        -or $ronoveFeastResource[0].scopeOwnerModId -ne "RonoveEmberOfTheEnd" `
        -or $ronoveFeastResource[0].source -ne "CG/Feast/Roles/ronove/feast_cg.png" `
        -or @($ronoveFeastResource[0].scopeAliases) -notcontains "navva" `
        -or $officialLowHealthCg.Count -ne 2 `
        -or $eventCg.Count -ne 7 `
        -or $invalidEventScene `
        -or $terminalEventCg.Count -ne 6 `
        -or @($terminalEventCg | Where-Object {
            $_.scene.exclusive -ne $true -or $_.scene.presentationProfileId -ne "terminal"
        }).Count -ne 0 `
        -or $openingEventCg.Count -ne 1 `
        -or $openingEventCg[0].cgId -ne "event.battle-opening" `
        -or $openingEventCg[0].scene.exclusive -ne $false `
        -or $victoryEventCg.Count -ne 4 `
        -or @($victoryEventCg.match.facts.outcomeReason | Sort-Object -Unique).Count -ne 4 `
        -or $terriasRegistration.ownerModId -ne "Terrias" `
        -or @($terriasRegistration.resources).Count -ne 10 `
        -or $terriasCgRegistry.ownerModId -ne "Terrias" `
        -or $terriasCgRegistry.schemaVersion -ne 4 `
        -or $terriasCgRegistry.protocol.preferredVersion -ne 4 `
        -or @($terriasCgRegistry.entries).Count -ne 8 `
        -or $terriasSkillCg.Count -ne 3 `
        -or $terriasCardUseCg.Count -ne 1 `
        -or $terriasFeastCg.Count -ne 4 `
        -or $invalidSkillCgFacts `
        -or $invalidSemanticCg `
        -or $legacyCgFieldsPresent `
        -or $cardVisualSettings.schemaVersion -ne 2 `
        -or @($cardVisualSettings.themes.PSObject.Properties).Count -ne 0 `
        -or @($cardVisualSettings.dynamicEffectOverrides.PSObject.Properties).Count -ne 0 `
        -or $terriasTheme.Count -ne 1 `
        -or @($terriasTheme[0].skins).Count -ne 3 `
        -or @($terriasTheme[0].mappingPreset).Count -ne 2 `
        -or $solarFramePreset.Count -ne 1 `
        -or $morningStarFramePreset.Count -ne 1 `
        -or $solarFramePackMismatch `
        -or @($solarFramePreset[0].cardIds).Count -ne 0 `
        -or $morningStarFramePackMismatch `
        -or $morningStarExplicitMismatch `
        -or @($cardVisualRegistry.effects).Count -ne 2 `
        -or $foilEffect.Count -ne 1 `
        -or @($foilEffect[0].mappingPreset[0].cardIds).Count -ne 1 `
        -or @($foilEffect[0].mappingPreset[0].cardPackIds | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) }).Count -ne 0 `
        -or $foilEffect[0].mappingPreset[0].cardIds[0] -ne "Terrias_terrias_blazing_crown_collapse" `
        -or $stardustEffect.Count -ne 1 `
        -or @($stardustEffect[0].mappingPreset[0].cardIds).Count -ne 4 `
        -or @($stardustEffect[0].mappingPreset[0].cardPackIds | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) }).Count -ne 0 `
        -or $stardustMappingMismatch `
        -or $cardVisualRegistry.schemaVersion -ne 9 `
        -or $cardVisualRegistry.protocol.minVersion -ne 9 `
        -or $cardVisualRegistry.protocol.preferredVersion -ne 9 `
        -or @($cardVisualRegistry.effects | Where-Object {
            $_.rendererId -ne "aura.card-visual.material-v7" `
                -or $_.targetLayer -ne "frame" `
                -or $_.coverageProfile -ne "native-frame-v5" `
                -or [string]::IsNullOrWhiteSpace([string]$_.imageMaterialPath) `
                -or [string]::IsNullOrWhiteSpace([string]$_.meshMaterialPath) `
                -or $_.floats._TerriasOverlayMode -ne 0 `
                -or $_.floats._TerriasFrameOnlyOverlay -ne 0
        }).Count -ne 0 `
        -or @($cardVisualRegistry.effects | ForEach-Object { $_.exposedParameters.PSObject.Properties.Value } | Where-Object { [string]::IsNullOrWhiteSpace($_.displayName) -or $_.step -le 0 }).Count -ne 0 `
        -or $audioRegistry.schemaVersion -ne 4 `
        -or $audioRegistry.ownerModId -ne "Terrias" `
        -or $audioRegistry.audioProtocol.minVersion -ne 8 `
        -or $audioRegistry.audioProtocol.preferredVersion -ne 8 `
        -or $voiceProviders.Count -ne @($audioRegistry.providers).Count `
        -or $skillVoiceProviders.Count -ne 4 `
        -or $skillVoiceMismatch `
        -or -not (Test-Path -LiteralPath $visualBundle -PathType Leaf) `
        -or (Get-Item -LiteralPath $visualBundle).Length -le 0) {
    throw "AuraToolsExp shared resource and CG ownership contract is invalid."
}

$toolboxIconDirectory = Join-Path $repoRoot "AuraToolsExp\ModResource\Images\UI\ToolboxIcons"
$expectedToolboxIcons = @(
    "all.png", "gameplay.png", "presentation.png", "records.png",
    "multiplayer.png", "intelligence.png", "system.png", "extensions.png",
    "file-logging.png", "skin.png", "battle-bgm.png", "card-use-audio.png",
    "starter-deck.png", "card-refresh.png", "feast.png", "feast-cg.png", "safe-box.png",
    "pixel-emoji.png", "mod-sync.png", "lobby-status.png", "damage-statistics.png", "battle-replay.png", "adventure-archive.png",
    "auto-battle.png", "skill-cg.png", "card-use-cg.png", "search.png",
    "preset-library.png", "mod-health.png",
    "clear.png", "folder.png", "settings.png", "warning.png",
    "switch-track.png", "switch-thumb.png"
)
foreach ($iconName in $expectedToolboxIcons) {
    if (-not (Test-Path -LiteralPath (Join-Path $toolboxIconDirectory $iconName) -PathType Leaf)) {
        throw "AuraToolsExp toolbox icon is missing: $iconName"
    }
}

$toolboxV2Directory = Join-Path $repoRoot "AuraToolsExp\ModResource\Images\UI\ToolboxV2"
foreach ($assetName in @(
        "toolbox-surface-9slice.png",
        "toolbox-control-9slice.png",
        "toolbox-category-selected-9slice.png",
        "toolbox-checkbox-atlas.png",
        "toolbox-icon-button-atlas.png")) {
    if (-not (Test-Path -LiteralPath (Join-Path $toolboxV2Directory $assetName) -PathType Leaf)) {
        throw "AuraToolsExp Toolbox V2 asset is missing: $assetName"
    }
}
& (Join-Path $PSScriptRoot 'Test-AuraLocalization.ps1') -Product AuraToolsExp
Write-Host "AuraTools structured configuration, protocol and resource content passed."
