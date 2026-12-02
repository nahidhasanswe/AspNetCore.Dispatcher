using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher;
using AspNetCore.Dispatcher.Behaviors;
using AspNetCore.Dispatcher.Pipeline;
using AspNetCore.Dispatcher.Results;

namespace AotSample;

public static class Trace
{
    public static readonly List<string> Entries = new List<string>();

    public static void Write(string entry)
    {
        lock (Entries)
        {
            Entries.Add(entry);
        }
    }
}

// Reference-type response.
public record Greet(string Name) : IRequest<string>;

public class GreetHandler : IRequestHandler<Greet, string>
{
    public Task<string> Handle(Greet request, CancellationToken cancellationToken) => Task.FromResult("hello " + request.Name);
}

// Value-type response: the case open generic behaviors cannot close under Native AOT.
public record Sum(int A, int B) : IRequest<int>;

public class SumHandler : IRequestHandler<Sum, int>
{
    public Task<int> Handle(Sum request, CancellationToken cancellationToken) => Task.FromResult(request.A + request.B);
}

// Void request: its pipeline response type is Unit, a struct.
public record Store(string Value) : IRequest;

public class StoreHandler : IRequestHandler<Store>
{
    public Task Handle(Store request, CancellationToken cancellationToken)
    {
        Trace.Write("stored:" + request.Value);
        return Task.CompletedTask;
    }
}

// Validation returning a Result.
public record PlaceOrder(int Quantity) : IRequest<Result<string>>;

public class PlaceOrderHandler : IRequestHandler<PlaceOrder, Result<string>>
{
    public Task<Result<string>> Handle(PlaceOrder request, CancellationToken cancellationToken) => Task.FromResult(Result.Success("placed " + request.Quantity));
}

public class PlaceOrderValidator : IRequestValidator<PlaceOrder>
{
    public Task<IReadOnlyList<ValidationFailure>> Validate(PlaceOrder request, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<ValidationFailure>>(request.Quantity > 0 ? new ValidationFailure[0] : new[] { new ValidationFailure("Quantity", "must be positive") });
}

// An exception handler that recovers.
public record Divide(int A, int B) : IRequest<int>;

public class DivideHandler : IRequestHandler<Divide, int>
{
    public Task<int> Handle(Divide request, CancellationToken cancellationToken) => Task.FromResult(request.A / request.B);
}

public class DivideRecovery : IRequestExceptionHandler<Divide, int, DivideByZeroException>
{
    public Task Handle(Divide request, DivideByZeroException exception, RequestExceptionHandlerState<int> state, CancellationToken cancellationToken)
    {
        Trace.Write("recovered");
        state.SetHandled(-1);
        return Task.CompletedTask;
    }
}

// An exception action that observes a failure that is not recovered.
public record Explode : IRequest<int>;

public class ExplodeHandler : IRequestHandler<Explode, int>
{
    public Task<int> Handle(Explode request, CancellationToken cancellationToken) => throw new InvalidOperationException("boom");
}

public class ExplodeAction : IRequestExceptionAction<Explode, InvalidOperationException>
{
    public Task Execute(Explode request, InvalidOperationException exception, CancellationToken cancellationToken)
    {
        Trace.Write("action");
        return Task.CompletedTask;
    }
}

// Pre and post processors.
public record Audited(int Value) : IRequest<int>;

public class AuditedHandler : IRequestHandler<Audited, int>
{
    public Task<int> Handle(Audited request, CancellationToken cancellationToken) => Task.FromResult(request.Value * 2);
}

public class AuditedBefore : IRequestPreProcessor<Audited>
{
    public Task Process(Audited request, CancellationToken cancellationToken)
    {
        Trace.Write("pre");
        return Task.CompletedTask;
    }
}

public class AuditedAfter : IRequestPostProcessor<Audited, int>
{
    public Task Process(Audited request, int response, CancellationToken cancellationToken)
    {
        Trace.Write("post:" + response);
        return Task.CompletedTask;
    }
}

// Notifications: a closed handler and an open generic one.
public record Sold(string Item) : INotification;

// Deliberately has no handler: publishing it must be a no-op, as it is on the JIT.
public record Nobody : INotification;

public class SoldHandler : INotificationHandler<Sold>
{
    public Task Handle(Sold notification, CancellationToken cancellationToken)
    {
        Trace.Write("sold:" + notification.Item);
        return Task.CompletedTask;
    }
}

public class AuditEverything<T> : INotificationHandler<T>
    where T : INotification
{
    public Task Handle(T notification, CancellationToken cancellationToken)
    {
        Trace.Write("audit:" + typeof(T).Name);
        return Task.CompletedTask;
    }
}

// Streaming.
public record Numbers(int Count) : IStreamRequest<int>;

public class NumbersHandler : IStreamRequestHandler<Numbers, int>
{
    public async IAsyncEnumerable<int> Handle(Numbers request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var i = 1; i <= request.Count; i++)
        {
            yield return i;
            await Task.Yield();
        }
    }
}
