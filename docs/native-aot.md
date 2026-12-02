# Native AOT and trimming

`AspNet.Core.Dispatcher` is annotated for trimming and Native AOT on net8.0 and later, when you register
handlers with the [source generator](source-generator.md). Assembly scanning is not supported, because it
discovers types at runtime.

## Use it

```csharp
builder.Services
    .AddDispatcherCore(cfg =>
    {
        cfg.AddLoggingBehavior();
        cfg.AddValidationBehavior();
        cfg.AutoRegisterRequestProcessors = true;
    })
    .AddMyAppDispatcherHandlers();   // generated
```

```shell
dotnet publish -c Release -r linux-x64   # with <PublishAot>true</PublishAot>
```

`samples/AotSample` does all of this and exercises every feature below. CI publishes it and runs the binary.

## What works under AOT

Requests with reference or value-type responses, void requests, notifications (including open generic
handlers), streams, validation, `Result<T>`, logging, tracing, pre and post processors, exception handlers and
exception actions declared for specific request and exception types, and the built-in notification publishers.

## Order and lifetimes

Call `AddDispatcherCore` before the generated `Add{Assembly}DispatcherHandlers`; the generated method throws otherwise,
because it could not register the pipeline behaviors. Generated handlers use the lifetime set on `AddDispatcherCore`
unless you pass one. Generated pre and post processors are registered only when `AutoRegisterRequestProcessors` is on,
as with scanning.

## How it works

`AddDispatcherCore` does not register open generic behaviors, because the container cannot close an open generic
over a value type (`int`, `Unit`) without runtime code generation. The generated registration instead closes the
pipeline for each request with compile-time types, in the same order `AddDispatcher` uses: exception action,
exception handler, pre and post processors, then your behaviors in the order you added them.

## Custom behaviors

Give an open generic behavior a closer so it can be closed per request:

```csharp
public sealed class TimingCloser : IBehaviorCloser
{
    public void Close<TRequest, TResponse>(IServiceCollection services, ServiceLifetime lifetime)
        where TRequest : notnull
        => services.AddPipelineBehavior<TRequest, TResponse, TimingBehavior<TRequest, TResponse>>(lifetime);
}

cfg.AddOpenBehavior(typeof(TimingBehavior<,>), new TimingCloser());
```

Without a closer the behavior still works on the JIT. Under AOT, registration throws a message that names the
behavior and says to add a closer. A behavior registered for one request (`AddBehavior<IPipelineBehavior<A, B>, X>()`)
needs nothing extra.

## Limits

| Limit | Why | What to do |
|---|---|---|
| `AddDispatcher` (scan) | Finds types at runtime | Use `AddDispatcherCore` plus the generator |
| Open generic exception handlers and actions | Matching needs `MakeGenericType` over a runtime exception type | Declare them for specific types. The generator reports `DISP004` |
| Open generic behaviors with no closer | Same, over value-type responses | Add an `IBehaviorCloser` |
| Notification with no generated handler | Under AOT, a notification the generator did not see is treated as having no handlers, so `Publish` does nothing | Make sure the assembly that declares its handlers is processed by the generator |
| A request the generator did not see | No wrapper can be built at runtime | Make sure its assembly is processed by the generator. The error says so |
| `AspNet.Core.Dispatcher.Http` | Not annotated yet | Not AOT safe |
