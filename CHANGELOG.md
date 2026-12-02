# Changelog

All notable changes to this project are documented here.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project
follows [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- `AddDispatcherCore`: registers the dispatcher and built-in pipeline services without scanning any assembly.
- `DispatcherGeneratedRegistry`, infrastructure that lets generated code pre-create the per-message wrappers.
- New package `AspNet.Core.Dispatcher.Generators` (`1.0.0-preview.1`): a source generator that emits
  `Add{Assembly}DispatcherHandlers()` for request, void request, notification and stream handlers, validators,
  exception handlers and actions, pre/post processors, and open generic handlers that map onto their interface.
  Diagnostics `DISP001` (duplicate handlers), `DISP002` (inaccessible handler) and `DISP003` (unsupported generic).

### Native AOT and trimming

- `AspNet.Core.Dispatcher` is annotated for trimming and Native AOT on net8.0 and later. Registration with
  `AddDispatcherCore` plus the generated `Add{Assembly}DispatcherHandlers` publishes and runs under `PublishAot`;
  see `samples/AotSample` and `docs/native-aot.md`.
- `AddDispatcherCore` no longer registers open generic behaviors. The generated registration closes the pipeline
  for each request at compile time, in the same order as `AddDispatcher`. This is what lets value-type responses
  and void requests work under AOT.
- `IBehaviorCloser` and `AddOpenBehavior(type, closer)`: lets a custom open generic behavior be closed per request
  under AOT. Without a closer it still works on the JIT.
- Exception handlers and actions are matched through a generated catalog under AOT, and by the reflection resolver
  on the JIT, with the same ordering.
- `DISP004`: an open generic exception handler or action will not run under Native AOT.
- `AddDispatcher*` (scanning) is marked `RequiresUnreferencedCode` and `RequiresDynamicCode`.
- `Result<T>.Failure` no longer uses reflection.
- A request that declares more than one `IRequest<>` response now reaches the right handler for each `Send<T>`
  (the dispatcher cached one wrapper per request type).
- The source generator also finds `record class` handlers, honours the lifetime set on `AddDispatcherCore` and
  `AutoRegisterRequestProcessors`, and throws a clear error when called before `AddDispatcherCore`.

## [1.1.0] - 2026-12-02

### Added

- Explicit `net10.0` and `net11.0` targets for `AspNet.Core.Dispatcher`, alongside `netstandard2.0`, `net8.0`
  and `net9.0`. The test suite now runs on net8.0, net9.0, net10.0 and net11.0. No API changes.
- `AspNet.Core.Dispatcher.Http` `1.0.0-preview.2`: the same `net10.0` and `net11.0` targets.

## [1.0.1] - 2026-12-02

### Changed

- Documentation only: the package README now covers validation, `Result`, logging, tracing, the new
  notification publishers and the Http package. No code changes.

## [1.0.0] - 2026-12-02

First stable release of `AspNet.Core.Dispatcher`.

### Added

- `ValidationBehavior` with `IRequestValidator<T>`, `ValidationFailure` and `ValidationException`. Returns a
  failed result for `Result` responses, throws otherwise.
- `Result`, `Result<T>`, `Error`, `ErrorType`.
- `LoggingBehavior` and `TracingBehavior`; `Publish` now emits `dispatcher.publish` activities. The
  `ActivitySource` is `DispatcherDiagnostics.ActivitySourceName`.
- `AddLoggingBehavior`, `AddValidationBehavior`, `AddTracingBehavior` configuration helpers.
- `ContinueOnExceptionPublisher`, `ParallelPublisher`, `StopOnFirstExceptionPublisher`.
- New, separately versioned package `AspNet.Core.Dispatcher.Http` (`1.0.0-preview.1`): `MapGetRequest`,
  `MapPostRequest`, `MapPutRequest`, `MapPatchRequest` and `MapDeleteRequest` minimal API helpers.
- New dependencies for `AspNet.Core.Dispatcher`: `Microsoft.Extensions.Logging.Abstractions`, and
  `System.Diagnostics.DiagnosticSource` on netstandard2.0.

### Fixed

- Sending a request through a covariant `IRequest<TResponse>` or `IStreamRequest<TResponse>` variable
  (for example `Send<object>(IRequest<string>)`) failed to find the handler and left a wrong wrapper
  in the shared cache, breaking later sends of the same request type.

## [1.0.0-preview.1] - 2026-10-30

First public preview. The API is complete; the prerelease label is there so it can still change in
response to feedback before `1.0.0`.

> Published as **`AspNet.Core.Dispatcher`** on nuget.org. The namespace is `AspNetCore.Dispatcher` —
> the package ID differs because nuget.org reserves the `AspNetCore.*` prefix for Microsoft, so no
> new package ID can start with it.

### Added

**Requests**

- `IRequest`, `IRequest<TResponse>`, `IBaseRequest` and the `ICommand`, `ICommand<TResponse>`,
  `IQuery<TResponse>` marker aliases.
- `IRequestHandler<TRequest, TResponse>` and `IRequestHandler<TRequest>` for void requests, which
  returns plain `Task`.
- Synchronous base classes `RequestHandler<TRequest, TResponse>` and `RequestHandler<TRequest>`.
- `Unit` as the response type of a void request.
- `ISender.Send` in three forms: generic over the response, generic over a void request, and
  type-erased over `object`.

**Notifications**

- `INotification`, `IEvent` and `INotificationHandler<TNotification>`.
- Synchronous base class `NotificationHandler<TNotification>`.
- `IPublisher.Publish`, generic and type-erased.
- `INotificationPublisher` with `ForeachAwaitPublisher` (default) and `TaskWhenAllPublisher`, plus
  an overridable `Dispatcher.PublishCore`.

**Streaming**

- `IStreamRequest<TResponse>` and `IStreamRequestHandler<TRequest, TResponse>` over
  `IAsyncEnumerable<T>`.
- `ISender.CreateStream`, generic and type-erased.

**Pipeline**

- `IPipelineBehavior<TRequest, TResponse>` and `IStreamPipelineBehavior<TRequest, TResponse>`, with
  the `RequestHandlerDelegate<TResponse>` and `StreamHandlerDelegate<TResponse>` continuations.
- `IRequestPreProcessor<TRequest>` and `IRequestPostProcessor<TRequest, TResponse>` with their
  driving behaviors.
- `IRequestExceptionHandler<TRequest, TResponse, TException>` and
  `IRequestExceptionAction<TRequest, TException>`, their four base classes each,
  `RequestExceptionHandlerState<TResponse>`, and the two processor behaviors — registered by
  default as the outermost layers of the pipeline.

**Registration**

- `AddDispatcher` in the `Microsoft.Extensions.DependencyInjection` namespace, with
  `DispatcherServiceConfiguration`: assembly scanning, `TypeEvaluator`, `Lifetime`, a swappable
  dispatcher implementation, open and closed behavior/processor registration,
  `AutoRegisterRequestProcessors`, `RegisterGenericHandlers` with its registration limits, and a
  scan timeout.
- `AddDispatcherFromAssemblyContaining<T>()` and `AddDispatcher(params Assembly[])` shorthands.
- Automatic registration of `VoidRequestHandlerAdapter<TRequest>` for every discovered void
  handler, so behaviors apply to void requests unchanged.

### Notes

- Targets `netstandard2.0`, `net8.0` and `net9.0`.
- Exception handlers and actions are de-duplicated by implementation type and ordered most-specific
  first, so a handler declared for a base exception type runs after a specific one and never runs
  twice for a single failure.
- `TaskWhenAllPublisher` converts a handler that throws before its first `await` into a faulted
  task, so one synchronous throw cannot abort the fan-out to the remaining handlers.
- Requests dispatch on their **runtime** type, so a request held in a base-typed or interface-typed
  variable reaches the handler of its concrete type. Notifications behave the same way, which also
  means an explicit type argument on `Publish` does not redirect it to a base type's handlers.
- An open generic handler, behavior or processor is registered as an open generic only when it
  closes its interface over its own type parameters, in order. Other shapes — a handler of a wrapped
  message, or a behavior with the wrong arity — are closed by unification under
  `RegisterGenericHandlers`, skipped, or rejected at registration with an explanation, and never
  left to break the resolution of unrelated messages.
- Trimming and Native AOT are not supported; see
  [docs/architecture.md](docs/architecture.md#trimming-and-native-aot).

[Unreleased]: https://github.com/nahidhasanswe/AspNetCore.Dispatcher/compare/v1.1.0...HEAD
[1.1.0]: https://github.com/nahidhasanswe/AspNetCore.Dispatcher/compare/v1.0.1...v1.1.0
[1.0.1]: https://github.com/nahidhasanswe/AspNetCore.Dispatcher/compare/v1.0.0...v1.0.1
[1.0.0]: https://github.com/nahidhasanswe/AspNetCore.Dispatcher/compare/v1.0.0-preview.1...v1.0.0
[1.0.0-preview.1]: https://github.com/nahidhasanswe/AspNetCore.Dispatcher/releases/tag/v1.0.0-preview.1
