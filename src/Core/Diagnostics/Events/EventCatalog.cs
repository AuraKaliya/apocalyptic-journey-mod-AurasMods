using System;
using System.Collections.Generic;
using Aura.Core.Api.Diagnostics;

namespace Aura.Core.Diagnostics;

// Explicit policy per event. Changing a message or exception never changes its severity.
internal static class EventCatalog
{
    private static readonly Dictionary<string, Definition> Entries = new(StringComparer.Ordinal);
    internal static Definition Resolve(string name) => Entries.TryGetValue(name, out var spec)
        ? spec : new Definition(LogCategory.Business, Severity.Debug, "Core.Extensions");
    private static void Define(string system, LogCategory category, Severity level, params string[] names)
    {
        foreach (string name in names)
            Entries.Add(name, new Definition(category, level, system, level >= Severity.Warning && level < Severity.Critical));
    }
    static EventCatalog()
    {
        Define("Core.Hosting", LogCategory.Bootstrap, Severity.Info, "startup.phases");
        Define("Core.Hosting", LogCategory.Business, Severity.Info, "screen.timing");
        Define("Core.Hosting", LogCategory.Business, Severity.Warning, "frame.job-failed");
        Define("Core.Adventure", LogCategory.Business, Severity.Info, "event.exit-only","journey.entry","mode.save-selection");
        Define("Core.Adventure", LogCategory.Business, Severity.Warning,"journey.entry-timeout","mode.save-unavailable");
        Define("Core.Adventure", LogCategory.Business, Severity.Debug,
            "adventure.origin-award", "adventure.origin-role-rejected", "event.choice", "event.choice-rejected",
            "event.edit-rejected", "event.empty-cycle", "event.open", "event.team-rejected", "event.vote-rejected",
            "event.wait-open", "event.wait-preserved", "expedition.card-draw-closed", "expedition.card-health",
            "expedition.intent-asset", "map.advanced", "map.edit-rejected", "ordinary-opening.authorized",
            "shared-inventory.claim", "shared-inventory.native-benefit", "wallet.admitted", "wallet.phase");
        Define("Core.Adventure", LogCategory.Business, Severity.Error,
            "event.journal-unavailable", "event.native-read-failed", "event.wait-init-failed", "events.presentation-observer-failed",
            "ordinary-start.observer-failed", "shared-inventory.observer-failed", "wallet.needs-reconciliation");
        Define("Core.Adventure", LogCategory.Business, Severity.Warning,
            "adventure.origin-observer-unavailable", "expedition.card-cycle-unavailable",
            "expedition.card-peer-evidence-unavailable", "expedition.intent-file-unavailable",
            "shared-inventory.benefit-uncertain", "shared-inventory.confirm-deferred", "shared-inventory.deferred",
            "wallet.journal-unavailable", "wallet.native-unavailable");
        Define("Core.Adventure.Familiar", LogCategory.Business, Severity.Debug,
            "familiar.counter-role-rejected");
        Define("Core.Adventure.Mode", LogCategory.Business, Severity.Debug,
            "mode.dispatched", "mode.encounter-action", "mode.encounter-cards", "mode.encounter-rejected",
            "mode.ending-progress", "mode.ending-response-rejected", "mode.enemy-health", "mode.expedition-buff",
            "mode.expedition-card-acquired", "mode.expedition-card-play", "mode.expedition-floor",
            "mode.expedition-import", "mode.expedition-paused", "mode.expedition-roster-aborted",
            "mode.expedition-spawn", "mode.handler-rejected", "mode.local-opening-confirmed", "mode.native-rejected",
            "mode.native-restored", "mode.node", "mode.opening-authorized", "mode.opening-committed",
            "mode.opening-dialogue-pending", "mode.opening-milestone-check", "mode.opening-pending",
            "mode.opening-role-stamp", "mode.opening-story", "mode.opening-travel-held", "mode.role-initialized",
            "mode.role-reused", "mode.route-enter", "mode.section-cancelled", "mode.settlement-resume-required",
            "mode.start-hook-rejected", "mode.start-rejected", "mode.story");
        Define("Core.Adventure.Mode", LogCategory.Business, Severity.Error,
            "mode.encounter-program-failed", "mode.opening-role-check-failed", "mode.native-save-deferred");
        Define("Core.Adventure.Mode", LogCategory.Business, Severity.Info,
            "mode.settlement", "mode.start-committed");
        Define("Core.Adventure.Mode", LogCategory.Business, Severity.Warning,
            "mode.chapter-art-unavailable", "mode.chapter-art-restore-failed",
            "mode.encounter-card-unverified", "mode.ending-unverified", "mode.enemy-health-unavailable",
            "mode.expedition-buff-unavailable", "mode.expedition-map-unavailable",
            "mode.expedition-program-unavailable", "mode.expedition-reinforcement-unavailable",
            "mode.expedition-source-missing", "mode.opening-milestone-unsettled", "mode.route-unavailable",
            "mode.start-field-conflict");
        Define("Core.Combat", LogCategory.Business, Severity.Debug,
            "buff.original-round-closed", "buff.original-round-pending", "combat.application-rejected",
            "combat.card-attempt", "combat.card-fact-rejected", "combat.card-hook-rejected", "combat.card-paid",
            "combat.card-played", "combat.continuation-rejected", "combat.draw-hook-rejected", "combat.hooks",
            "combat.input-rejected", "combat.notation.triggered", "combat.play-input-rejected",
            "combat.public-card-rejected", "dice.adjusted", "dice.compiled-sources", "difficulty.boundary-complete",
            "difficulty.boundary-health", "difficulty.boundary-removal-interrupted", "difficulty.card-gain",
            "difficulty.card-gain-price-pending", "difficulty.card-gain-release", "difficulty.enemy-buff",
            "difficulty.opening-field", "difficulty.opening-loss-admitted", "difficulty.opening-loss-archive-read",
            "difficulty.opening-loss-listener", "difficulty.opening-loss-settled", "difficulty.skill-cooldown",
            "difficulty.temporary-curse", "difficulty.turn-burn", "equipment.owner-turn-closed",
            "field.bonus-interrupted", "field.heal", "field.heal-interrupted", "field.owner-receipt",
            "field.owner-receipt-rejected", "holder.round-status", "maximum.archive-pending",
            "origin.blessing-confirmed", "origin.upload-rejected", "original.maximum-delivery-pending",
            "original.maximum-native-callback", "original.maximum-wait", "wallet.rebate", "wallet.rebate-declined",
            "work.card-entry");
        Define("Core.Combat", LogCategory.Business, Severity.Error,
            "combat.action-observer-failed", "combat.card-native-failed", "combat.card-payment-observer-failed",
            "combat.enemy-after-removal-observer-failed", "combat.enemy-before-removal-observer-failed",
            "combat.observer-failed", "combat.payment-observer-failed", "combat.physical-tags-observer-failed",
            "combat.play-observer-failed", "combat.visual-end-failed", "difficulty.gain-callback-failed",
            "field.overflow-failed", "field.owner-write-failed", "field.round-completion-failed");
        Define("Core.Combat", LogCategory.Business, Severity.Trace,
            "combat.card-effect", "combat.public-card-accepted", "combat.segment");
        Define("Core.Combat", LogCategory.Business, Severity.Warning,
            "card.check-reward-deferred", "card.visual-body-unavailable", "card.visual-start-unavailable",
            "combat.draw-notice-unavailable", "combat.named-overflow-rejected", "combat.native-overflow",
            "combat.native-overflow-rejected", "combat.observation-unavailable", "combat.overflow-conflict",
            "combat.segment-skipped", "combat.status-followup-unavailable", "combat.status-image-unavailable",
            "combat.status-observer-unavailable", "combat.target-conflict", "combat.target-identification-deferred",
            "combat.visual-action-unavailable", "dice.adjustment-unavailable", "dice.compiled-source-unavailable",
            "dice.provider-unavailable", "dice.rules-unavailable", "difficulty.action-unavailable",
            "difficulty.boundary-unavailable", "difficulty.buff-unavailable", "difficulty.burn-unverified",
            "difficulty.card-gain-unverified", "difficulty.curse-unavailable", "difficulty.enemy-buff-unavailable",
            "difficulty.gain-hand-unavailable", "difficulty.gain-pile-unavailable", "difficulty.gain-rule-conflict",
            "difficulty.gain-source-unavailable", "difficulty.opening-field-skipped",
            "difficulty.opening-field-unavailable", "difficulty.opening-loss-archive-invalid",
            "difficulty.opening-loss-archive-unavailable", "difficulty.opening-loss-history-unavailable",
            "difficulty.opening-loss-unavailable", "difficulty.price-unavailable", "difficulty.selection-invalid",
            "difficulty.selection-unavailable", "difficulty.skill-unverified", "difficulty.spawn-unavailable",
            "field.heal-observation-incomplete", "field.overflow-declined", "field.peer-start-unreadable",
            "field.round-incomplete", "field.round-unavailable", "holder.pulse-invalid", "holder.round-unavailable");
        Define("Core.Combat.Career", LogCategory.Business, Severity.Debug,
            "career.benefit-cancelled", "career.benefit-committed", "career.card-replacement-retry",
            "career.choice-cancelled", "career.continuation-applied", "career.continuation-pending",
            "career.dividend-shield", "career.draw-abandoned",
            "career.equipment-opening-field", "career.equipment-origin-applied", "career.field-applied",
            "career.field-cancelled", "career.field-skill", "career.form-payment", "career.form-rejected",
            "career.form-release-before-reset", "career.hand-choice-rejected", "career.native-die",
            "career.owner-status", "career.owner-status-confirmed", "career.owner-status-native",
            "career.paid-action-cancelled", "career.party-hands", "career.party-skill", "career.price-rejected",
            "career.rank-benefit", "career.rank-committed", "career.record-applied", "career.record-committed",
            "career.record-health-pending", "career.record-native-role-rejected", "career.record-pending",
            "career.record-role-waits-for-original-save", "career.shield-settled", "career.target-skill",
            "career.target-skill-ended", "career.team-draw", "career.team-rule-rejected", "career.trade-cancelled",
            "career.trade-followup-cancelled");
        Define("Core.Combat.Career", LogCategory.Business, Severity.Error,
            "career.benefit-needs-reconciliation", "career.board-observer-failed", "career.buff-bonus-failed",
            "career.field-completion-failed", "career.field-observer-failed", "career.hand-completion-failed",
            "career.initialize-failed", "career.next-buff-failed", "career.original-board-observer-failed",
            "career.paid-action-failed", "career.record-verification-failed", "career.rule-failed",
            "career.script-failed", "career.shield-needs-reconciliation", "career.status-observation-failed",
            "career.trade-needs-reconciliation", "career.world-effect-failed");
        Define("Core.Combat.Career", LogCategory.Business, Severity.Warning,
            "career.authority-unavailable", "career.benefit-unavailable", "career.card-tags-unavailable",
            "career.continuation-expired", "career.continuation-uncertain",
            "career.dividend-input-unavailable", "career.dividend-unresolved", "career.draw-receipt-unavailable",
            "career.equipment-acquisition-unresolved", "career.field-original-targets-unavailable",
            "career.field-original-unavailable", "career.owner-observation-refused",
            "career.owner-observation-unavailable", "career.owner-proof-invalid", "career.owner-proof-unavailable",
            "career.owner-status-unavailable", "career.rank-original-unavailable", "career.rank-unavailable",
            "career.record-native-proposal-invalid", "career.record-unavailable", "career.target-skill-unresolved");
        Define("Core.Combat.Companion", LogCategory.Business, Severity.Debug,
            "companion.crystal-received", "companion.crystal-rejected");
        Define("Core.Combat.Familiar", LogCategory.Business, Severity.Debug,
            "familiar.opening-enemy", "familiar.opening-hand");
        Define("Core.Combat.Familiar", LogCategory.Business, Severity.Warning,
            "familiar.status-limit-unavailable");
        Define("Core.Companions", LogCategory.Business, Severity.Debug,
            "capture.file-attempt", "capture.native-wheel", "capture.player-feedback", "capture.progress",
            "capture.replica-history", "capture.replica-retirement", "capture.replica-scope-closed",
            "capture.successor-suppressed", "equipment.opening-applied", "equipment.opening-reconcile",
            "equipment.owner-rejected", "equipment.wish-settled");
        Define("Core.Companions", LogCategory.Business, Severity.Warning,
            "capture.deferred", "capture.file-ack-deferred", "capture.policy-conflict", "capture.replica-conflict",
            "capture.replica-evidence-deferred", "equipment.battle-unavailable", "equipment.hit-original-lost",
            "equipment.opening-unavailable", "equipment.owner-prelude-unavailable",
            "equipment.wish-archive-unavailable");
        Define("Core.Companions.Companion", LogCategory.Business, Severity.Debug,
            "companion.collection-edit", "companion.action", "companion.action-rejected", "companion.borrow", "companion.card-cancelled",
            "companion.card-receipt", "companion.card-return", "companion.control", "companion.control-cleanup-pending",
            "companion.control-interrupted", "companion.delayed-heal-complete", "companion.deployed",
            "companion.element-owner", "companion.element-result", "companion.entry-card-delivered",
            "companion.entry-card-offered", "companion.entry-card-refund", "companion.entry-card-refund-pending",
            "companion.entry-loadout", "companion.exit", "companion.growth-applied", "companion.growth-pending",
            "companion.initial-roster-pending", "companion.initial-roster-settled", "companion.intent-absent",
            "companion.intent-delivery", "companion.intent-owner-write", "companion.intent-paid",
            "companion.intent-partial", "companion.intent-pending", "companion.intent-result",
            "companion.role-card-admitted", "companion.role-card-delivered", "companion.role-card-excluded",
            "companion.role-card-pending", "companion.role-deck-excluded", "companion.role-play-partial",
            "companion.role-played", "companion.training-origin-rejected", "companion.training-rejected",
            "companion.training-shield");
        Define("Core.Companions.Companion", LogCategory.Business, Severity.Warning,
            "companion.action-unconfirmed", "companion.control-display-unavailable",
            "companion.delayed-heal-unverified", "companion.element-unavailable", "companion.entry-birth-unavailable",
            "companion.entry-card-unavailable", "companion.entry-unavailable", "companion.entry-unconfirmed",
            "companion.growth-record-unavailable", "companion.growth-unavailable",
            "companion.intent-candidate-unavailable", "companion.intent-deck-unavailable",
            "companion.attachment-failed", "companion.intent-icon-unavailable", "companion.intent-source-unavailable", "companion.intent-unavailable",
            "companion.passive-source-unavailable", "companion.role-card-unavailable", "companion.role-card-unverified",
            "companion.seat-notification-failed", "companion.seat-buff-unavailable",
            "companion.role-completion-unconfirmed", "companion.role-turn-unverified",
            "companion.training-contact-lost", "companion.training-observation-unavailable",
            "companion.training-source-unavailable", "companion.training-vitals-unavailable");
        Define("Core.Companions.Familiar", LogCategory.Business, Severity.Debug,
            "familiar.attack-settlements", "familiar.attack-step", "familiar.counter-pending", "familiar.counter-saved",
            "familiar.counter-status", "familiar.defeat-transfer", "familiar.defeat-transfer-empty",
            "familiar.hit-echo-authorized", "familiar.hit-echo-executed", "familiar.hit-echo-reconcile",
            "familiar.hit-echo-settled", "familiar.hit-settled", "familiar.hit-wire-rejected", "familiar.native-proc",
            "familiar.native-proc-source", "familiar.opening-recovery", "familiar.original-attack-cancelled",
            "familiar.original-attack-health", "familiar.original-enemy-status", "familiar.original-rescue",
            "familiar.owner-status-authorized", "familiar.paid-hand", "familiar.paid-origin",
            "familiar.paid-origin-pending", "familiar.recovery", "familiar.revival-draw", "familiar.revival-power",
            "familiar.selected", "familiar.status-gain", "familiar.status-pending-closed", "familiar.status-program",
            "familiar.training-edit", "familiar.training-pending", "familiar.victory-credited", "familiar.victory-gold-pending");
        Define("Core.Companions.Familiar", LogCategory.Business, Severity.Error,
            "familiar.revival-observer-failed");
        Define("Core.Companions.Familiar", LogCategory.Business, Severity.Warning,
            "familiar.attack-unavailable", "familiar.attack-unsettled", "familiar.choice-unavailable",
            "familiar.counter-status-unavailable", "familiar.counter-unavailable",
            "familiar.defeat-targets-unavailable", "familiar.defeat-transfer-unavailable",
            "familiar.hit-echo-unavailable", "familiar.hit-native-unavailable", "familiar.hit-observation-unavailable",
            "familiar.hit-permit-unavailable", "familiar.hit-result-unavailable", "familiar.hit-source-unavailable",
            "familiar.hit-target-unavailable", "familiar.hit-unavailable", "familiar.hit-wire-unavailable",
            "familiar.native-proc-expired", "familiar.opening-recovery-unavailable",
            "familiar.original-blessing-incomplete", "familiar.original-blessing-unavailable",
            "familiar.projection-unavailable", "familiar.revival-cleanse-unverified", "familiar.revival-expired",
            "familiar.revival-hook-unavailable", "familiar.revival-original-buff-unavailable",
            "familiar.revival-power-unverified", "familiar.revival-schedule-unavailable",
            "familiar.status-source-unavailable");
        Define("Core.Content", LogCategory.Business, Severity.Error,
            "work.card-withdraw-failed");
        Define("Core.Content", LogCategory.Registration, Severity.Debug,
            "content.applied", "content.cleanup-pending", "content.dictionary-membership", "content.native-applied",
            "content.views-refreshed");
        Define("Core.Content", LogCategory.Registration, Severity.Error,
            "content.observer-failed");
        Define("Core.Content", LogCategory.Registration, Severity.Warning,
            "content.card-icon-unavailable", "content.origin-unavailable", "content.view-unavailable");
        Define("Core.Content.Resource", LogCategory.Resource, Severity.Debug,
            "resource.published", "resource.removed");
        Define("Core.Content.Resource", LogCategory.Resource, Severity.Warning,
            "resource.manifest-unreadable", "resource.release-failed");
        Define("Core.GUI", LogCategory.GUI, Severity.Debug,
            "gui.choice.cancelled", "gui.choice.completed", "gui.choice.requested", "gui.choice.status", "gui.cards.selection",
            "gui.library.action", "gui.library.attached", "gui.library.bound", "gui.library.closed", "gui.map.released", "gui.library.open",
            "gui.library.open-blocked", "gui.view.bound", "gui.view.closed", "gui.view.disposed", "gui.view.input",
            "gui.view.opened", "gui.view.registered", "gui.entry.registered", "gui.entry.removed",
            "gui.entry.open", "gui.template.published", "gui.template.loaded", "gui.window.changed");
        Define("Core.GUI", LogCategory.GUI, Severity.Error,
            "gui.library.chapter-failed", "gui.library.open-failed", "gui.library.query-failed",
            "gui.library.source-failed", "gui.library.spread-failed");
        Define("Core.GUI", LogCategory.GUI, Severity.Trace,
            "gui.map.binding", "gui.tree.updated", "gui.sprite.changed", "gui.sprite.loaded", "gui.view.rebuilt", "gui.view.refreshed");
        Define("Core.GUI", LogCategory.GUI, Severity.Warning,
            "gui.settings.icon-unavailable", "gui.market.art-unavailable", "gui.entry.unavailable", "gui.template.unavailable", "gui.native.unavailable",
            "gui.library.bundle-unavailable", "gui.library.detail-unavailable", "gui.library.icon-unavailable",
            "gui.library.portrait-unavailable", "gui.library.search-unavailable", "gui.library.sprite-unavailable",
            "gui.library.strip-image-unavailable", "gui.library.unavailable", "gui.view.refresh-loop");
        Define("Core.Hosting", LogCategory.Bootstrap, Severity.Critical,
            "bootstrap.rejected", "runtime.failed");
        Define("Core.Hosting", LogCategory.Bootstrap, Severity.Debug,
            "entry.registered", "entry.reused", "host.battle-start", "host.packages-complete", "host.precompile.after",
            "host.precompile.before", "lua.bound", "package.ready", "round.closed", "round.started",
            "version.candidate", "version.selected");
        Define("Core.Hosting", LogCategory.Bootstrap, Severity.Error,
            "entry.conflict", "lua.bind-failed", "package.rejected", "version.unavailable");
        Define("Core.Hosting", LogCategory.Bootstrap, Severity.Info,
            "runtime.activated", "runtime.deactivated", "startup.begin", "startup.entries", "startup.product",
            "startup.summary", "startup.versions");
        Define("Core.Hosting", LogCategory.Bootstrap, Severity.Warning,
            "bootstrap.restart-required", "entry.late", "package.skipped", "version.awaiting-choice",
            "version.safe-subset", "version.subset-unavailable");
        Define("Core.Hosting", LogCategory.Lifecycle, Severity.Debug,
            "diagnostics.legacy", "diagnostics.repeat", "module.activated", "module.stopped",
            "scope.annotation-rejected", "scope.append-rejected", "scope.battle-level", "scope.closed",
            "scope.fact-rejected", "scope.opened");
        Define("Core.Capabilities", LogCategory.Business, Severity.Error, "capability.invoke-failed");
        Define("Core.Hosting", LogCategory.Lifecycle, Severity.Error,
            "diagnostics.storage-failed", "module.rejected", "module.stop-failed", "scope.host-failed",
            "scope.observer-failed", "session.cleanup-failed");
        Define("Core.Hosting", LogCategory.Lifecycle, Severity.Info,
            "diagnostics.shutdown", "diagnostics.trace-ended");
        Define("Core.Hosting", LogCategory.Lifecycle, Severity.Warning,
            "diagnostics.commands-unavailable", "diagnostics.dropped", "module.optional-unavailable");
        Define("Core.Hosting", LogCategory.Network, Severity.Debug,
            "consistency.send-rejected");
        Define("Core.Hosting", LogCategory.Performance, Severity.Info,
            "diagnostics.metric");
        Define("Core.Inventory", LogCategory.Business, Severity.Debug,
            "inventory.item");
        Define("Core.Inventory", LogCategory.Business, Severity.Info,
            "inventory.meal");
        Define("Core.Inventory", LogCategory.Business, Severity.Error,
            "inventory.meal-presentation-failed", "inventory.meal-batch-failed");
        Define("Core.Networking", LogCategory.Network, Severity.Debug,
            "network.command.invalidated", "network.command.received", "network.command.rejected",
            "network.command.reused", "network.command.sent", "network.command.submitted", "network.command.validated",
            "network.decided", "network.projection.stale", "network.receipt.received", "network.receipt.sent",
            "network.reply-rejected", "network.request-rejected", "network.transfer.retried", "sync.interrupted",
            "sync.job", "sync.manifest", "sync.membership-rejected", "sync.package", "sync.package-unverified",
            "sync.packet-rejected", "sync.resource-verified", "sync.room");
        Define("Core.Networking", LogCategory.Network, Severity.Error,
            "network.command.send-failed", "network.observer-failed", "network.tick-failed",
            "sync.staging-cleanup-failed");
        Define("Core.Networking", LogCategory.Network, Severity.Info,
            "network.command.committed");
        Define("Core.Networking", LogCategory.Network, Severity.Trace,
            "network.payload.encoded", "network.projection.applied", "network.projection.received",
            "network.projection.sent");
        Define("Core.Networking", LogCategory.Network, Severity.Warning,
            "network.projection-deferred", "network.projection-too-large");
        Define("Core.Presentation", LogCategory.Performance, Severity.Debug,
            "presentation.transition");
        Define("Core.Presentation", LogCategory.Business, Severity.Debug,
            "presentation.admitted", "presentation.battle-opening-finished", "presentation.battle-opening-started",
            "presentation.character-orbit", "presentation.closed", "presentation.original-notation",
            "presentation.original-notation-ended", "presentation.playing", "presentation.portrait-ready", "presentation.ready",
            "presentation.route-released", "presentation.selected", "presentation.story-step");
        Define("Core.Presentation", LogCategory.Business, Severity.Error,
            "presentation.battle-opening-failed", "presentation.listener-failed", "presentation.play-failed",
            "presentation.prepare-callback-failed", "presentation.signal-failed", "presentation.voice-failed");
        Define("Core.Presentation", LogCategory.Business, Severity.Warning,
            "presentation.battle-opening-conflict", "presentation.battle-opening-unavailable",
            "presentation.card-material-preview-unavailable", "presentation.card-material-unavailable",
            "presentation.character-orbit-conflict", "presentation.character-orbit-unavailable",
            "presentation.decode-failed", "presentation.pose-unavailable", "presentation.child-unavailable", "presentation.icon-original-unavailable", "presentation.icon-unavailable",
            "presentation.notation-flight-ink-unavailable", "presentation.notation-glyph-unavailable",
            "presentation.notation-hud-ink-unavailable", "presentation.notation-icon-unavailable",
            "presentation.notation-shaders-unavailable", "presentation.notation-unavailable",
            "presentation.portrait-unavailable",
            "presentation.scenery-source-unavailable", "presentation.signal-unavailable",
            "presentation.skill-unavailable", "presentation.skin-unavailable");
        Define("Core.Presentation.Career", LogCategory.Business, Severity.Error,
            "career.presentation-failed");
        Define("Core.Presentation.Choice", LogCategory.GUI, Severity.Error,
            "choice.observer-failed");
        Define("Core.Presentation.View", LogCategory.GUI, Severity.Debug,
            "view.input-rejected");
        Define("Core.Presentation.View", LogCategory.GUI, Severity.Error,
            "view.native-failed", "view.render-failed");
        Define("Core.Presentation.View", LogCategory.GUI, Severity.Warning,
            "view.media-unavailable", "view.replacement-conflict");
        Define("Core.Records", LogCategory.Data, Severity.Debug,
            "records.batch-written");
        Define("Core.Records", LogCategory.Data, Severity.Error,
            "records.audio-observation-failed", "records.listener-failed", "records.observation-failed",
            "records.shutdown-failed", "records.storage-failed");
        Define("Core.Records", LogCategory.Data, Severity.Info,
            "records.battle-ended", "records.battle-started");
        Define("Core.Records", LogCategory.Data, Severity.Warning,
            "records.interaction-gap",
            "records.audio-query-unavailable", "records.audio-unavailable", "records.batch-unavailable",
            "records.checkpoint-rules-unavailable", "records.header-unavailable", "records.journal-entry-unavailable",
            "records.journal-hook-unavailable", "records.journal-result-unavailable", "records.map-source-unavailable",
            "records.native-transfer-unavailable", "records.observer-unavailable", "records.presentation-unavailable",
            "records.private-observation-unavailable", "records.read-gap", "records.resource-manifest-unavailable",
            "records.resource-unavailable", "records.round-source-unavailable", "records.transfer-read-unavailable",
            "records.transfer-send-unavailable");
        Define("Core.Records", LogCategory.Network, Severity.Debug,
            "records.page.ignored", "records.page.retry");
        Define("Core.Records", LogCategory.Network, Severity.Error,
            "records.page.send-failed");
        Define("Core.Records", LogCategory.Network, Severity.Trace,
            "records.page.ack-sent", "records.page.acknowledged", "records.page.persisted", "records.page.prepared",
            "records.page.received", "records.page.sent");
        Define("Core.Records", LogCategory.Performance, Severity.Info,
            "records.performance");
        Define("Core.Registration", LogCategory.Registration, Severity.Debug,
            "registration.created", "registration.holder-added", "registration.holder-released",
            "registration.point-published", "registration.point-updated", "registration.point-withdrawn",
            "registration.released", "registration.removed", "registration.reused", "registration.updated");
        Define("Core.Registration", LogCategory.Registration, Severity.Error,
            "hook.cycle");
        Define("Core.Registration", LogCategory.Registration, Severity.Trace,
            "hook.append", "hook.step", "hook.transform");
        Define("Core.Registration", LogCategory.Registration, Severity.Warning,
            "registration.conflict");
        Define("Core.Replay", LogCategory.Business, Severity.Debug,
            "replay.export-end", "replay.export-start", "replay.scene-render");
        Define("Core.Replay", LogCategory.Business, Severity.Error,
            "replay.audio-failed", "replay.listener-failed", "replay.render-failed", "replay.scene-render-failed");
        Define("Core.Rewards", LogCategory.Business, Severity.Error,
            "prize.listener-failed");
        Define("Core.Rewards", LogCategory.Business, Severity.Warning,
            "prize.unsettled");
        Define("Core.Rewards.Familiar", LogCategory.Business, Severity.Debug,
            "familiar.victory-sample");
        Define("Core.Rewards.Mode", LogCategory.Business, Severity.Debug,
            "mode.expedition-victory", "mode.expedition-victory-row", "mode.victory-relic");
        Define("Core.Rewards.Mode", LogCategory.Business, Severity.Warning,
            "mode.victory-relic-skipped", "mode.victory-relic-unavailable");
        Define("Core.Rewards.Reward", LogCategory.Business, Severity.Debug,
            "reward.abandoned", "reward.appended", "reward.candidates", "reward.capacity", "reward.card-written",
            "reward.choice-cancelled", "reward.claim-rejected", "reward.edit-rejected", "reward.entries-edited",
            "reward.entries-ready", "reward.grant-observed", "reward.grant-prepared", "reward.native-card-appended",
            "reward.native-claim", "reward.observed", "reward.open", "reward.refresh-consumed",
            "reward.refresh-rejected", "reward.row", "reward.settlement-begin", "reward.settlement-completed",
            "reward.settlement-reconciliation", "reward.weights");
        Define("Core.Rewards.Reward", LogCategory.Business, Severity.Error,
            "reward.display-report-failed", "reward.draw-failed", "reward.host-failed");
        Define("Core.Rewards.Reward", LogCategory.Business, Severity.Info,
            "reward.claimed");
        Define("Core.Rewards.Reward", LogCategory.Business, Severity.Warning,
            "reward.after-claim-rejected", "reward.append-rejected", "reward.edit-conflict",
            "reward.native-choice-unavailable", "reward.transform-rejected", "reward.weights-rejected");
        Define("Core.Settings", LogCategory.Data, Severity.Debug,
            "settings.shared.requested", "settings.shared.staged", "settings.shared.stale", "settings.shared.validated");
        Define("Core.Settings", LogCategory.Data, Severity.Error,
            "settings.observer-failed");
        Define("Core.Settings", LogCategory.Data, Severity.Info,
            "settings.shared.applied");
        Define("Core.Settings", LogCategory.Data, Severity.Warning,
            "settings.shared.rejected");
        Define("Core.Shop", LogCategory.Business, Severity.Debug,
            "market.credited-listener", "market.native-pending", "market.offer-pending", "market.order-pending",
            "market.placed-listener", "market.removed-listener", "market.sale-cancelled", "market.sale-disk",
            "shop.append-reconciliation", "shop.append-rejected", "shop.choice", "shop.choice-file-rejected",
            "shop.click-rejected", "shop.edit-rejected", "shop.intent", "shop.native-error", "shop.native-receipt",
            "shop.native-reconciliation", "shop.settlement-file-rejected", "shop.stock-provider-rejected");
        Define("Core.Shop", LogCategory.Business, Severity.Error,
            "shop.click-failed");
        Define("Core.Shop", LogCategory.Business, Severity.Info,
            "shop.trade");
        Define("Core.Shop", LogCategory.Business, Severity.Warning,
            "shop.choice-deferred", "shop.restore-blocked", "shop.reveal-blocked", "shop.stock-conflict");
        Define("Core.State", LogCategory.Business, Severity.Debug,
            "random.committed");
        Define("Core.State", LogCategory.Business, Severity.Error,
            "files.picker-callback-failed");
        Define("Core.State", LogCategory.Data, Severity.Debug,
            "data.file.opened", "data.file.saved");
        Define("Core.State", LogCategory.Data, Severity.Error,
            "data.file.failed", "state.observer-failed");
        Define("Core.State", LogCategory.Data, Severity.Info,
            "data.file.migrated");
        Define("Core.State.Operation", LogCategory.Data, Severity.Debug,
            "operation.accepted", "operation.cancelled", "operation.participant-written", "operation.prepared",
            "operation.recovering", "operation.rejected", "operation.reused", "operation.staged");
        Define("Core.State.Operation", LogCategory.Data, Severity.Error,
            "operation.failed", "operation.observer-failed", "operation.pending", "operation.recovery-failed");
        Define("Core.State.Operation", LogCategory.Data, Severity.Info,
            "operation.committed", "operation.finished", "operation.reconciled");
        Define("Core.State.Operation", LogCategory.Data, Severity.Warning,
            "operation.recovery-deferred");
        Define("Core.Workshop", LogCategory.Business, Severity.Debug,
            "work.blueprint-cleanup", "work.blueprint-effect", "work.blueprint-interrupted", "work.card-moved",
            "work.delivery-send", "work.projection-rejected", "work.published", "work.withdraw-pending");
        Define("Core.Workshop", LogCategory.Business, Severity.Error,
            "work.observer-failed", "work.picker-callback-failed");
        Define("Core.Workshop", LogCategory.Business, Severity.Warning,
            "work.admission-unresolved", "work.choice-incomplete", "work.emoji-skipped", "work.emoji-unavailable",
            "work.history-unavailable", "work.index-entry-unavailable", "work.index-unavailable",
            "work.original-unavailable", "work.writer-incomplete");
    }
}
