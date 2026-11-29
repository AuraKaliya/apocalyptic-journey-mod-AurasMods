# Refactoring and phase acceptance

The two Mods are being redesigned together. Treat earlier behavior and architecture as input for discussion. Compatibility with the old implementation is an explicit design choice.

Before implementation, describe each system's complete behavior, ownership, interactions and failure cases. Define the automated checks, the log events and identifiers needed to diagnose failures, and the manual scenario with observable pass criteria. Agree on that design before scheduling development.

Implement the full agreed scope of each phase and run its automated checks during development. Phase completion means the build is ready for manual acceptance. Record the scenario, observed result and corresponding logs when manual acceptance fails, then use that evidence to design the next phase.
