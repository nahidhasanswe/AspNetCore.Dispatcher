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

## What is generated (phase 1)

| Handler | Registered |
|---|---|
| `IRequestHandler<TRequest, TResponse>` | handler, plus a pre-built wrapper |
| `IRequestHandler<TRequest>` (void) | handler, the `Unit` adapter, plus a wrapper |
| `INotificationHandler<T>` | every handler, plus a wrapper |
| `IStreamRequestHandler<TRequest, T>` | handler, plus a wrapper |

Handlers that are abstract, generic, or not accessible from the compiling assembly are skipped, as are
handlers whose message types are not accessible. Skipped handlers are not an error; register them yourself.

## Not generated yet

Request validators, exception handlers and actions, pre/post processors and open generic handlers are still
registered the usual way, for example by also calling `AddDispatcher` with those assemblies, or by adding them
to the service collection by hand. Open generic behaviors (`AddOpenBehavior`) work as before.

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
