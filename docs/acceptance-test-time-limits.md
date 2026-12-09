# Acceptance test time limits

Transports and persisters run the shared tests from the `NServiceBus.AcceptanceTests.Sources` package. `Scenario.Run` limits how long each phase of a scenario can take. It is part of `NServiceBus.AcceptanceTesting`, which ships compiled, so a downstream repository does not see these limits in the test sources.

| Phase | Limit |
|---|---|
| Start all endpoints, including running installers | 2 minutes |
| Run the `When` actions | 1 minute |
| Wait for the scenario to complete | 90 seconds |
| Wait for recoverability to handle the remaining failed messages | 30 seconds |
| Stop all endpoints | 2 minutes |

The limits in the table start when their phases start. Without a cancellable token, predicate-based `Done(...)` also starts a separate 90-second timer when `Run` releases the predicate task, before endpoint startup. Endpoint setup and `When` actions also consume that budget.

A test can also pass a cancellable token to `Scenario.Run`, such as the one NUnit provides for a test with `[CancelAfter]`. That token applies to every phase, from starting the endpoints to stopping them, and the wait for completion then has no limit of its own.

The shipped tests do not use `[CancelAfter]`, so a transport with slow setup or shutdown gets the same limits in every shared test. `AcceptanceTestsShippedSourceFilesApproval` fails when a shipped test uses it. The tests under `src/NServiceBus.AcceptanceTests/Core` are not shipped and can use it.
