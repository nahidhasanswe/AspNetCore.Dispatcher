# AspNet.Core.Dispatcher.Http

Minimal API helpers for [AspNet.Core.Dispatcher](https://github.com/nahidhasanswe/AspNetCore.Dispatcher).

```csharp
app.MapGetRequest<GetOrder, OrderDto>("/orders/{id}");      // query string / route values -> GetOrder
app.MapPostRequest<CreateOrder, Result<OrderDto>>("/orders"); // JSON body -> CreateOrder
app.MapDeleteRequest<CancelOrder>("/orders/{id}");           // void request -> 204
```

A `Result`/`Result<T>` response becomes 200/204 on success and a ProblemDetails response on failure
(validation 400, not found 404, conflict 409, unauthorized 401, forbidden 403, other failure 400).
A `ValidationException` becomes a 400 validation problem.
