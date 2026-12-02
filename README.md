# AspNet.Core.Dispatcher

[![NuGet](https://img.shields.io/nuget/vpre/AspNet.Core.Dispatcher.svg)](https://www.nuget.org/packages/AspNet.Core.Dispatcher)
[![Downloads](https://img.shields.io/nuget/dt/AspNet.Core.Dispatcher.svg)](https://www.nuget.org/packages/AspNet.Core.Dispatcher)
[![Build](https://img.shields.io/github/actions/workflow/status/nahidhasanswe/AspNetCore.Dispatcher/ci.yml?branch=main)](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/actions/workflows/ci.yml)
[![License](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/LICENSE)

In-process messaging for .NET. Send a request to exactly one handler, publish a notification to
many, stream results with `IAsyncEnumerable`, and wrap all of it in a pipeline of behaviors,
pre/post processors and exception handlers.

If you know MediatR, you already know this library — the API surface is the same, under the
`AspNetCore.Dispatcher` namespace. See
[Migrating from MediatR](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/migrating-from-mediatr.md).

- Targets `netstandard2.0`, `net8.0`, `net9.0`
- One dependency: `Microsoft.Extensions.DependencyInjection.Abstractions`
- Reflection happens once per request type and is then cached; the per-call path is a container
  resolution and delegate composition

## Install

```shell
dotnet add package AspNet.Core.Dispatcher
```

Optional minimal API helpers (currently a preview release):

```shell
dotnet add package AspNet.Core.Dispatcher.Http --prerelease
```

## Quick start

Register it, pointing at the assemblies that hold your handlers:

```csharp
using Microsoft.Extensions.DependencyInjection;

builder.Services.AddDispatcher(cfg =>
{
    cfg.RegisterServicesFromAssemblyContaining<Program>();
});
```

Define a request and its handler:

```csharp
using AspNetCore.Dispatcher;

public record GetMember(int Id) : IRequest<MemberDto>;

public class GetMemberHandler : IRequestHandler<GetMember, MemberDto>
{
    private readonly AppDbContext _db;

    public GetMemberHandler(AppDbContext db) => _db = db;

    public async Task<MemberDto> Handle(GetMember request, CancellationToken cancellationToken)
    {
        var member = await _db.Members.FindAsync(new object[] { request.Id }, cancellationToken);
        return MemberDto.From(member);
    }
}
```

Send it:

```csharp
app.MapGet("/members/{id:int}", async (int id, IDispatcher dispatcher, CancellationToken ct)
    => await dispatcher.Send(new GetMember(id), ct));
```

That is the whole loop. Everything else below is optional.

## What you get

| Capability | Contract | Dispatch |
|---|---|---|
| Request with a response | `IRequest<TResponse>` + `IRequestHandler<TRequest, TResponse>` | `Send` |
| Request with no response | `IRequest` + `IRequestHandler<TRequest>` | `Send` |
| Commands and queries | `ICommand`, `ICommand<T>`, `IQuery<T>` | `Send` |
| Notification, many handlers | `INotification` / `IEvent` + `INotificationHandler<T>` | `Publish` |
| Streaming response | `IStreamRequest<T>` + `IStreamRequestHandler<TRequest, T>` | `CreateStream` |
| Wrap a request | `IPipelineBehavior<TRequest, TResponse>` | automatic |
| Wrap a stream | `IStreamPipelineBehavior<TRequest, TResponse>` | automatic |
| Run before / after a handler | `IRequestPreProcessor<T>`, `IRequestPostProcessor<T, TResponse>` | automatic |
| Recover from an exception | `IRequestExceptionHandler<TRequest, TResponse, TException>` | automatic |
| Observe an exception | `IRequestExceptionAction<TRequest, TException>` | automatic |
| Control notification fan-out | `INotificationPublisher` | configured |
| Validate requests | `IRequestValidator<TRequest>` + `AddValidationBehavior()` | automatic |
| Expected failures without exceptions | `Result`, `Result<T>`, `Error` | returned by handlers |
| Log and trace requests | `AddLoggingBehavior()`, `AddTracingBehavior()` | automatic |
| Map requests to endpoints | `MapGetRequest`, `MapPostRequest`, ... (`AspNet.Core.Dispatcher.Http`) | minimal API |

Synchronous base classes (`RequestHandler<,>`, `RequestHandler<>`, `NotificationHandler<>`) are
there when a handler has no real async work, and `Unit` is the stand-in response type for void
requests.

## Built-in behaviors, results and endpoints

Opt in to what you need. Behaviors registered first are the outermost:

```csharp
services.AddDispatcher(cfg =>
{
    cfg.RegisterServicesFromAssemblyContaining<Program>();
    cfg.AddTracingBehavior();     // an Activity per request; source "AspNetCore.Dispatcher"
    cfg.AddLoggingBehavior();     // start, elapsed time, failed results, exceptions
    cfg.AddValidationBehavior();  // runs every IRequestValidator<TRequest>
    cfg.NotificationPublisher = new ContinueOnExceptionPublisher();
});
```

Validators are found by assembly scanning. When a request returns a `Result`, a validation failure comes
back as a failed result instead of an exception:

```csharp
public record CreateOrder(int Quantity) : IRequest<Result<OrderDto>>;

public class CreateOrderValidator : IRequestValidator<CreateOrder>
{
    public Task<IReadOnlyList<ValidationFailure>> Validate(CreateOrder request, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<ValidationFailure>>(
            request.Quantity > 0 ? new ValidationFailure[0] : new[] { new ValidationFailure("Quantity", "Must be positive") });
}

// in a handler
return order is null ? Error.NotFound("order.missing", "No such order") : Result.Success(dto);
```

Notification publishers: `ForeachAwaitPublisher` (default), `TaskWhenAllPublisher`,
`ContinueOnExceptionPublisher`, `ParallelPublisher` and `StopOnFirstExceptionPublisher`.

With `AspNet.Core.Dispatcher.Http`, a request type maps straight to an endpoint, and a `Result` becomes a
ProblemDetails response (400, 401, 403, 404, 409):

```csharp
app.MapGetRequest<GetOrder, Result<OrderDto>>("/orders/{id}");
app.MapPostRequest<CreateOrder, Result<OrderDto>>("/orders");
app.MapDeleteRequest<CancelOrder>("/orders/{id}");   // void request: 204
```

Details: [Built-in features](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/built-in-features.md).

## Writing your own behavior

Behaviors are where transactions, caching and retries live. They nest in registration order:

```csharp
public class TimingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var response = await next(cancellationToken);
        Console.WriteLine($"{typeof(TRequest).Name}: {stopwatch.ElapsedMilliseconds}ms");
        return response;
    }
}
```

```csharp
cfg.AddOpenBehavior(typeof(TimingBehavior<,>));
```

## Documentation

| Guide | Covers |
|---|---|
| [Getting started](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/getting-started.md) | Install, register, first request, project layout |
| [Requests](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/requests.md) | Requests, commands, queries, void requests, sync handlers, runtime dispatch |
| [Notifications](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/notifications.md) | Publishing, handler fan-out, publishing strategies, custom publishers |
| [Streaming](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/streaming.md) | `IStreamRequest`, back-pressure, cancellation, stream behaviors |
| [Pipeline behaviors](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/behaviors.md) | Ordering, short-circuiting, validation / transaction / caching / retry recipes |
| [Pre and post processors](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/processors.md) | When to prefer a processor over a behavior |
| [Exception handling](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/exception-handling.md) | Recovering handlers, observing actions, specificity rules |
| [Configuration](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/configuration.md) | Every `DispatcherServiceConfiguration` option, lifetimes, scanning, generic handlers |
| [ASP.NET Core integration](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/aspnet-core.md) | Controllers, minimal APIs, scopes, background services, exception mapping |
| [Built-in features](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/built-in-features.md) | Validation, `Result<T>`, logging, tracing, publishers, minimal API endpoints |
| [Source generator (preview)](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/source-generator.md) | Compile-time handler registration, no assembly scan at startup |
| [Native AOT](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/native-aot.md) | Publishing with PublishAot, what is supported, closers for custom behaviors |
| [Testing](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/testing.md) | Unit-testing handlers and behaviors, integration tests, faking the dispatcher |
| [Migrating from MediatR](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/migrating-from-mediatr.md) | Name-by-name mapping, the two behavior differences, bulk find-and-replace |
| [How it works](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/architecture.md) | Wrappers, caching, the void-handler adapter, performance and AOT notes |

## Compatibility

| | |
|---|---|
| Frameworks | `netstandard2.0` (covers .NET Framework 4.6.1+), `net8.0`, `net9.0`, `net10.0`, `net11.0`. Tests run on net8.0 through net11.0. |
| Container | Any `IServiceCollection` / `IServiceProvider`. `AddDispatcher` uses only the standard abstractions. |
| Trimming / Native AOT | Supported with the source generator (`AddDispatcherCore`), see [Native AOT](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/docs/native-aot.md). Assembly scanning (`AddDispatcher`) is not. |
| Thread safety | `IDispatcher` is safe to use concurrently. Handlers are resolved per call, so their own lifetime rules apply. |

## Versioning

[Semantic Versioning](https://semver.org). Breaking changes to `AspNet.Core.Dispatcher` wait for a major
version. `AspNet.Core.Dispatcher.Http` is still a preview (`1.0.0-preview.*`) and may change. See
[CHANGELOG.md](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/CHANGELOG.md).

## Contributing

Issues and pull requests are welcome — see
[CONTRIBUTING.md](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/CONTRIBUTING.md).

```shell
dotnet build
dotnet test
```

## License

[MIT](https://github.com/nahidhasanswe/AspNetCore.Dispatcher/blob/main/LICENSE)
