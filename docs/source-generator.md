# Source-generated registration (preview)

`AspNet.Core.Dispatcher.Generators` writes your handler registration at compile time, so startup does not
scan assemblies and the first send of each message does not use `MakeGenericType` or `Activator`.

```shell
dotnet add package AspNet.Core.Dispatcher.Generators --prerelease
```

```csharp
services.AddDispatcherCore(cfg =>          // dispatcher + built-in pipeline, no assembly scan
{
    cfg.AddLoggingBehavior();
    cfg.AddValidationBehavior();
})
.AddMyCompanyOrdersDispatcherHandlers();   // generated, named after your assembly
```

The method is `Add{AssemblyName}DispatcherHandlers`, with characters that are not valid in an identifier removed
(`MyCompany.Orders` becomes `AddMyCompanyOrdersDispatcherHandlers`). It takes an optional `ServiceLifetime`
(default transient). Call it once per assembly that holds handlers.

## What is generated

| Contract | Registered |
|---|---|
| `IRequestHandler<TRequest, TResponse>` | handler, plus a pre-built wrapper |
| `IRequestHandler<TRequest>` (void) | handler, the `Unit` adapter, plus a wrapper |
| `IStreamRequestHandler<TRequest, T>` | handler, plus a wrapper |
| `INotificationHandler<T>` | every handler, plus a wrapper |
| `IRequestValidator<TRequest>` | every validator |
| `IRequestExceptionHandler<TRequest, TResponse, TException>` | every handler |
| `IRequestExceptionAction<TRequest, TException>` | every action |
| `IRequestPreProcessor<T>`, `IRequestPostProcessor<T, TResponse>` | every processor |

With these, `AddDispatcherCore` plus the generated method registers what `AddDispatcher` would, with no scan.
The test suite checks that the two produce the same registrations for the same types.

Processors are always registered, but they only run when the processor behaviors are on, exactly as with
scanning: set `AutoRegisterRequestProcessors = true` in `AddDispatcherCore`.

### Open generic handlers

A generic handler whose type parameters map straight onto the interface is registered as an open generic
service, the same rule the scan uses:

```csharp
public class AuditEverything<T> : INotificationHandler<T> where T : INotification { ... }   // generated
public class OnlyWrapped<T> : INotificationHandler<Wrapped<T>> where T : INotification { ... } // not generated
```

Generic request and stream handlers, and shapes like `Wrapped<T>` above, depend on closing types discovered at
runtime (`RegisterGenericHandlers`). The generator leaves them out and reports `DISP003`. To use them, keep
calling `AddDispatcher` for the assemblies that hold them.

## Diagnostics

| Id | Severity | Meaning |
|---|---|---|
| `DISP001` | Warning | Several handlers for one request. The first by name is registered, as `TryAdd` keeps the first. Reported on each ignored handler. |
| `DISP002` | Warning | A handler, or one of its message types, is not accessible from the generated code (for example a private nested class), so it is not registered. |
| `DISP003` | Info | A generic handler the generator cannot register. |

Abstract classes are skipped silently, since abstract base handlers are normal. The diagnostics sit on the handler
declaration, so `#pragma warning disable DISP002` and `.editorconfig` severities work as usual.

Not reported: a request with no handler. The handler may live in another assembly, so the generator cannot know.

## Limits

- It sees only the assembly being compiled. Call each assembly's generated method once.
- Open generic behaviors (`AddOpenBehavior`) are still closed by the container at runtime. Closed per-request
  behavior registrations need the generator to know which behaviors you use, and are left for the Native AOT work.
- Exception handlers and actions are still invoked through reflection when an exception is thrown (the lookup is
  not generated).

## What it does and does not speed up

On a synthetic app with 1,000 request handlers (net11.0, Release, median of 10 process starts):

| | Scan with `AddDispatcher` | Generated |
|---|---|---|
| Registration | about 223 ms | about 50 ms |
| First send of every request | about 535 ms | about 565 ms |
| Total | about 780 ms | about 640 ms |

Registration is where the generator helps. The first send of each message costs about the same either way (the
30 ms difference is inside the run-to-run spread of roughly 50 ms),
because that time is the JIT compiling generic code for each message type, not the reflection the generator
removes. An app that sends a handful of messages at startup sees the registration saving almost in full.

The reflection path is still the default and still works. The wrappers pre-built by the generated code are
stored in a shared cache, so a message that was not generated falls back to reflection.

See [Native AOT](native-aot.md): the generated registration also closes the pipeline behaviors per request and records exception handlers, which is what makes it AOT safe.
