# Built-in behaviors, results, publishers and endpoints

Everything here is opt-in. Behaviors registered first are the outermost, so a typical order is
tracing, logging, validation.

```csharp
services.AddDispatcher(c =>
{
    c.RegisterServicesFromAssemblyContaining<Program>();
    c.AddTracingBehavior();
    c.AddLoggingBehavior();
    c.AddValidationBehavior();
});
```

## Validation

Implement `IRequestValidator<TRequest>`; validators are found by assembly scanning.

```csharp
public class CreateOrderValidator : IRequestValidator<CreateOrder>
{
    public Task<IReadOnlyList<ValidationFailure>> Validate(CreateOrder request, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<ValidationFailure>>(
            request.Quantity > 0 ? new ValidationFailure[0] : new[] { new ValidationFailure(nameof(request.Quantity), "Must be positive") });
}
```

When the request's response is a `Result` or `Result<T>`, a failure is returned as a validation `Error`.
For any other response type, `ValidationException` is thrown.

## Result

`Result` and `Result<T>` model expected failures without exceptions. `Error` has a `Code`, a `Message`
and an `ErrorType` (`Failure`, `Validation`, `NotFound`, `Conflict`, `Unauthorized`, `Forbidden`).

```csharp
public record GetOrder(int Id) : IRequest<Result<OrderDto>>;

// handler
return order is null ? Error.NotFound("order.missing", "No such order") : Result.Success(dto);
```

## Logging and tracing

`LoggingBehavior` logs start, completion with elapsed time, failed results (warning) and exceptions
(error). It does nothing if no `ILogger` is registered.

`TracingBehavior` emits an `Activity` per request, and `Publish` emits one per notification regardless
of the behavior. Subscribe with OpenTelemetry:

```csharp
tracing.AddSource(DispatcherDiagnostics.ActivitySourceName);
```

## Notification publishers

| Publisher | Handlers run | On failure |
| --- | --- | --- |
| `ForeachAwaitPublisher` (default) | In sequence | Stops at the first exception |
| `TaskWhenAllPublisher` | Concurrently | Rethrows the first exception |
| `ContinueOnExceptionPublisher` | In sequence | Runs all, then rethrows (several: `AggregateException`) |
| `ParallelPublisher` | On the thread pool | Waits for all, reports every exception |
| `StopOnFirstExceptionPublisher` | On the thread pool | Cancels the others' token, reports the real failure |

```csharp
c.NotificationPublisher = new ContinueOnExceptionPublisher();
```

## Minimal API endpoints (`AspNet.Core.Dispatcher.Http`)

```csharp
app.MapGetRequest<GetOrder, Result<OrderDto>>("/orders/{id}");
app.MapPostRequest<CreateOrder, Result<OrderDto>>("/orders");
app.MapDeleteRequest<CancelOrder>("/orders/{id}"); // void request: 204
```

GET and DELETE bind the request with `[AsParameters]`; POST, PUT and PATCH bind it from the JSON body.
Responses: success 200 (204 for no value), validation 400, not found 404, conflict 409, unauthorized 401,
forbidden 403, other failures 400, all as ProblemDetails. `DispatcherEndpointExtensions.ToHttpResult`
is public if you map by hand. These helpers use reflection-based binding and are not trimming/AOT safe.
