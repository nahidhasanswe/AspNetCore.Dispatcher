using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher.Behaviors;
using AspNetCore.Dispatcher.Pipeline;
using AspNetCore.Dispatcher.Results;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AspNetCore.Dispatcher.Generators.Tests;

/// <summary>
/// Everything beyond plain handlers, registered with no assembly scan.
/// </summary>
public class FullGeneratedTests
{
    public static readonly List<string> Log = new List<string>();
    private static readonly object Gate = new object();

    private static void Write(string entry)
    {
        lock (Gate)
        {
            Log.Add(entry);
        }
    }

    public record Divide(int A, int B) : IRequest<int>;

    public class DivideHandler : IRequestHandler<Divide, int>
    {
        public Task<int> Handle(Divide request, CancellationToken cancellationToken) => Task.FromResult(request.A / request.B);
    }

    public class DivideRecovery : IRequestExceptionHandler<Divide, int, DivideByZeroException>
    {
        public Task Handle(Divide request, DivideByZeroException exception, RequestExceptionHandlerState<int> state, CancellationToken cancellationToken)
        {
            Write("recovered");
            state.SetHandled(-1);
            return Task.CompletedTask;
        }
    }

    // Fails and is not recovered, so exception actions see it (an action only runs when the exception propagates).
    public record Explode : IRequest<int>;

    public class ExplodeHandler : IRequestHandler<Explode, int>
    {
        public Task<int> Handle(Explode request, CancellationToken cancellationToken) => throw new InvalidOperationException("boom");
    }

    public class ExplodeAction : IRequestExceptionAction<Explode, InvalidOperationException>
    {
        public Task Execute(Explode request, InvalidOperationException exception, CancellationToken cancellationToken)
        {
            Write("action");
            return Task.CompletedTask;
        }
    }

    public class DivideBefore : IRequestPreProcessor<Divide>
    {
        public Task Process(Divide request, CancellationToken cancellationToken)
        {
            Write("pre");
            return Task.CompletedTask;
        }
    }

    public class DivideAfter : IRequestPostProcessor<Divide, int>
    {
        public Task Process(Divide request, int response, CancellationToken cancellationToken)
        {
            Write("post:" + response);
            return Task.CompletedTask;
        }
    }

    public record PlaceOrder(int Quantity) : IRequest<Result<string>>;

    public class PlaceOrderHandler : IRequestHandler<PlaceOrder, Result<string>>
    {
        public Task<Result<string>> Handle(PlaceOrder request, CancellationToken cancellationToken) => Task.FromResult(Result.Success("placed"));
    }

    public class PlaceOrderValidator : IRequestValidator<PlaceOrder>
    {
        public Task<IReadOnlyList<ValidationFailure>> Validate(PlaceOrder request, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ValidationFailure>>(request.Quantity > 0 ? new ValidationFailure[0] : new[] { new ValidationFailure("Quantity", "positive") });
    }

    public record Sold : INotification;

    public record Returned : INotification;

    // Open generic handlers that map straight onto their interface: registered as open generic services.
    public class AuditEverything<T> : INotificationHandler<T>
        where T : INotification
    {
        public static readonly ConcurrentDictionary<Type, int> Seen = new ConcurrentDictionary<Type, int>();

        public Task Handle(T notification, CancellationToken cancellationToken)
        {
            Seen.AddOrUpdate(typeof(T), 1, (_, count) => count + 1);
            return Task.CompletedTask;
        }
    }

    public class ObserveAnyFailure<TRequest, TException> : IRequestExceptionAction<TRequest, TException>
        where TRequest : notnull
        where TException : Exception
    {
        public Task Execute(TRequest request, TException exception, CancellationToken cancellationToken)
        {
            Write("any:" + typeof(TRequest).Name);
            return Task.CompletedTask;
        }
    }

    private static ServiceProvider Build(bool processors = false)
        => new ServiceCollection()
            .AddDispatcherCore(c =>
            {
                c.AddValidationBehavior();
                c.AutoRegisterRequestProcessors = processors;
            })
            .AddAspNetCoreDispatcherGeneratorsTestsDispatcherHandlers()
            .BuildServiceProvider();

    [Fact]
    public async Task Validators_run_and_return_a_failed_result()
    {
        using var provider = Build();
        var sender = provider.GetRequiredService<ISender>();

        var bad = await sender.Send(new PlaceOrder(0));
        var good = await sender.Send(new PlaceOrder(2));

        Assert.False(bad.IsSuccess);
        Assert.Equal("Quantity", bad.Error!.ValidationFailures.Single().PropertyName);
        Assert.Equal("placed", good.Value);
    }

    [Fact]
    public async Task Exception_handlers_recover()
    {
        lock (Gate) Log.Clear();
        using var provider = Build();

        var result = await provider.GetRequiredService<ISender>().Send(new Divide(1, 0));

        Assert.Equal(-1, result);
        lock (Gate) Assert.Contains("recovered", Log);
    }

    [Fact]
    public async Task Exception_actions_observe_an_unrecovered_failure()
    {
        lock (Gate) Log.Clear();
        using var provider = Build();

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetRequiredService<ISender>().Send(new Explode()));

        lock (Gate)
        {
            Assert.Contains("action", Log);
            Assert.Contains("any:Explode", Log); // the open generic action, registered as an open service
        }
    }

    [Fact]
    public async Task Pre_and_post_processors_run_once_the_behaviors_are_on()
    {
        lock (Gate) Log.Clear();
        using var provider = Build(processors: true);

        await provider.GetRequiredService<ISender>().Send(new Divide(6, 3));

        lock (Gate)
        {
            Assert.Equal(new[] { "pre", "post:2" }, Log.Where(e => e == "pre" || e.StartsWith("post")).ToArray());
        }
    }

    [Fact]
    public async Task Open_generic_notification_handlers_serve_every_notification()
    {
        AuditEverything<Sold>.Seen.Clear();
        using var provider = Build();
        var publisher = provider.GetRequiredService<IPublisher>();

        await publisher.Publish(new Sold());
        await publisher.Publish(new Sold());
        await publisher.Publish(new Returned());

        Assert.Equal(2, AuditEverything<Sold>.Seen[typeof(Sold)]);
        Assert.Equal(1, AuditEverything<Returned>.Seen[typeof(Returned)]);
    }

    private static bool IsInside(Type? type, Type scope)
    {
        for (var current = type; current != null; current = current.DeclaringType)
        {
            if (current == scope)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The generated registration and the assembly scan must register the same things for the same types.
    /// </summary>
    [Fact]
    public void Generated_registration_matches_the_assembly_scan()
    {
        var scanned = new ServiceCollection().AddDispatcher(c =>
        {
            c.RegisterServicesFromAssemblyContaining<FullGeneratedTests>();
            c.TypeEvaluator = t => IsInside(t, typeof(FullGeneratedTests));
            c.AutoRegisterRequestProcessors = true;
        });

        var generated = new ServiceCollection()
            .AddDispatcherCore(c => c.AutoRegisterRequestProcessors = true)
            .AddAspNetCoreDispatcherGeneratorsTestsDispatcherHandlers();

        static HashSet<string> Pairs(IServiceCollection services)
            => services
                .Where(d => d.ImplementationType != null && IsInside(d.ImplementationType, typeof(FullGeneratedTests)))
                .Select(d => d.ServiceType + " -> " + d.ImplementationType)
                .ToHashSet();

        var fromScan = Pairs(scanned);
        var fromGenerator = Pairs(generated);

        Assert.NotEmpty(fromScan);
        Assert.Equal(fromScan.OrderBy(x => x), fromGenerator.OrderBy(x => x));
    }
}
