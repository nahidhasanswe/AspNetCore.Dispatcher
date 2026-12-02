# `feature/source-generator`: what is in it, and what is left to decide

Status: unmerged, unreleased. Core is at 1.1.0 and Http at 1.0.0-preview.2 on nuget.org; nothing here has shipped.

## What the branch adds

| Phase | Commit | Content |
|---|---|---|
| 1 | `025e43d` | New package `AspNet.Core.Dispatcher.Generators`: a Roslyn incremental generator emitting `Add{Assembly}DispatcherHandlers()`, plus `AddDispatcherCore` (no scan). Diagnostics DISP001 to DISP003. |
| 2 | `cb2142b` | Validators, exception handlers and actions, pre/post processors and open generic handlers; scan-parity tests and generator driver tests. |
| 3 | `1fa5294` | Native AOT: trim/AOT annotations, behaviors closed per request (`IBehaviorCloser`), reflection-free exception catalog, `DISP004`, `samples/AotSample`, an AOT CI job, `docs/native-aot.md`. |
| Review | `3b4f216`, `7deefac` | Fixes for the code-review findings below, and a per-compilation cache for the generator's contract lookups. |

## Code review findings

| # | Finding | Outcome |
|---|---|---|
| 1 | `Publish` with no handlers threw under AOT | Fixed: no-op, as on the JIT. Under AOT a handler the generator never saw is also treated as "no handlers" (documented). |
| 2 | Behaviors dropped if the generated call ran before `AddDispatcherCore` | Fixed: throws a clear error. |
| 3 | Generated processors ignored `AutoRegisterRequestProcessors` | Fixed. |
| 4 | Generated handlers ignored the configured `Lifetime` | Fixed. |
| 5 | Request with several responses hit the wrong wrapper | Fixed in the dispatcher (existing bug, also on the JIT path). |
| 6 | `record class` handlers skipped | Fixed. Struct handlers are skipped on purpose. |
| 7 | `Location` stored in the generator model | **Left as is.** It is what makes `#pragma warning disable DISP002` and `.editorconfig` severities work. The cost is more regeneration in the IDE while editing a handler's file. The contract-lookup half of this finding is done. |
| 8 | Static-constructor cycle between `Result<T>` and `ResultFailure<T>` | Fixed. |
| 9 | AOT CI could not fail on trim warnings | Fixed: the sample treats warnings as errors. |

## Known limits under Native AOT

- Assembly scanning (`AddDispatcher`) is not supported.
- Open generic exception handlers and actions do not run (reported by `DISP004`).
- Open generic behaviors need an `IBehaviorCloser`.
- `AspNet.Core.Dispatcher.Http` is not annotated, so it is not AOT safe.

## Verification

- Tests pass on net10.0 and net11.0 locally. net8.0 and net9.0 run in CI only, because those runtimes are not installed on the development machine.
- `samples/AotSample` publishes as a native binary on osx-arm64 and passes 11 of 11 checks. The Linux job in CI is new and has not run yet.
- Benchmark (1000 handlers): registration about 223 ms to 50 ms. First sends are unchanged.

## Decisions for the owner

1. **Merge to `main`?** Nothing here is released.
2. **Release core 1.2.0?** `AddDispatcherCore`, `IBehaviorCloser` and the AOT annotations are public API additions, so a minor version fits.
3. **Release the generator package?** It is `1.0.0-preview.1` in the changelog. Releasing needs a tag scheme and an update to `release.yml`, neither of which exists yet.
4. **Finding #7:** keep the `Location` (diagnostic suppression works) or drop it (better IDE caching, no pragma support).
5. **Notification behavior under AOT:** a handler the generator did not see is silently ignored on `Publish`. Accept, or have the generator also register every `INotification` type it finds?
