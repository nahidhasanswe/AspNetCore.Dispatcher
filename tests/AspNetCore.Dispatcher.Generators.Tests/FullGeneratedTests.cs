using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher.Behaviors;
using AspNetCore.Dispatcher.Internal;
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

        // The scan also registers an exception handler or action under each narrower exception type it can handle
        // (the interfaces are contravariant, but the container ignores variance). The generator registers the
        // declared type only; resolution walks the exception's base types, and the ordering tests cover behavior.
        static bool IsExceptionService(string pair) => pair.Contains("IRequestExceptionHandler`3") || pair.Contains("IRequestExceptionAction`2");

        var fromScan = Pairs(scanned).Where(p => !IsExceptionService(p)).ToArray();
        var fromGenerator = Pairs(generated).Where(p => !IsExceptionService(p)).ToArray();

        Assert.NotEmpty(fromScan);

        // Name the differences, so a failure says what is missing or extra rather than "collections differ".
        Assert.True(!fromScan.Except(fromGenerator).Any(), "Scanned but not generated:" + Environment.NewLine + string.Join(Environment.NewLine, fromScan.Except(fromGenerator)));
        Assert.True(!fromGenerator.Except(fromScan).Any(), "Generated but not scanned:" + Environment.NewLine + string.Join(Environment.NewLine, fromGenerator.Except(fromScan)));
    }

    // --- exception resolution order, compared between the reflection resolver and the AOT catalog ---

    public static readonly List<string> OrderLog = new List<string>();

    private static void Order(string entry)
    {
        lock (Gate)
        {
            OrderLog.Add(entry);
        }
    }

    public record Fail : IRequest<int>;

    public class FailHandler : IRequestHandler<Fail, int>
    {
        public static Exception? ToThrow;

        public Task<int> Handle(Fail request, CancellationToken cancellationToken) => throw ToThrow!;
    }

    public class FailArithmetic : IRequestExceptionHandler<Fail, int, ArithmeticException>
    {
        public Task Handle(Fail request, ArithmeticException exception, RequestExceptionHandlerState<int> state, CancellationToken cancellationToken)
        {
            Order("arithmetic");
            return Task.CompletedTask;
        }
    }

    public class FailDivideByZero : IRequestExceptionHandler<Fail, int, DivideByZeroException>
    {
        public Task Handle(Fail request, DivideByZeroException exception, RequestExceptionHandlerState<int> state, CancellationToken cancellationToken)
        {
            Order("divide-by-zero");
            return Task.CompletedTask;
        }
    }

    public class FailAnything : IRequestExceptionHandler<Fail, int, Exception>
    {
        public Task Handle(Fail request, Exception exception, RequestExceptionHandlerState<int> state, CancellationToken cancellationToken)
        {
            Order("anything");
            state.SetHandled(0);
            return Task.CompletedTask;
        }
    }

    public record FailLoudly : IRequest<int>;

    public class FailLoudlyHandler : IRequestHandler<FailLoudly, int>
    {
        public static Exception? ToThrow;

        public Task<int> Handle(FailLoudly request, CancellationToken cancellationToken) => throw ToThrow!;
    }

    public class LoudArithmetic : IRequestExceptionAction<FailLoudly, ArithmeticException>
    {
        public Task Execute(FailLoudly request, ArithmeticException exception, CancellationToken cancellationToken)
        {
            Order("action-arithmetic");
            return Task.CompletedTask;
        }
    }

    public class LoudDivideByZero : IRequestExceptionAction<FailLoudly, DivideByZeroException>
    {
        public Task Execute(FailLoudly request, DivideByZeroException exception, CancellationToken cancellationToken)
        {
            Order("action-divide-by-zero");
            return Task.CompletedTask;
        }
    }

    public class LoudAnything : IRequestExceptionAction<FailLoudly, Exception>
    {
        public Task Execute(FailLoudly request, Exception exception, CancellationToken cancellationToken)
        {
            Order("action-anything");
            return Task.CompletedTask;
        }
    }

    private static async Task<string[]> RunFail(bool catalog, Exception toThrow)
    {
        ExceptionResolution.ForceCatalog = catalog;

        try
        {
            lock (Gate) OrderLog.Clear();
            FailHandler.ToThrow = toThrow;
            using var provider = Build();

            await provider.GetRequiredService<ISender>().Send(new Fail());

            lock (Gate) return OrderLog.ToArray();
        }
        finally
        {
            ExceptionResolution.ForceCatalog = null;
        }
    }

    private static async Task<string[]> RunFailLoudly(bool catalog, Exception toThrow)
    {
        ExceptionResolution.ForceCatalog = catalog;

        try
        {
            lock (Gate) OrderLog.Clear();
            FailLoudlyHandler.ToThrow = toThrow;
            using var provider = Build();

            await Assert.ThrowsAnyAsync<Exception>(() => provider.GetRequiredService<ISender>().Send(new FailLoudly()));

            lock (Gate) return OrderLog.ToArray();
        }
        finally
        {
            ExceptionResolution.ForceCatalog = null;
        }
    }

    [Theory]
    [InlineData(false)] // reflection resolver, used on the JIT
    [InlineData(true)]  // generated catalog, used under Native AOT
    public async Task Exception_handlers_run_nearest_exception_first(bool catalog)
    {
        Assert.Equal(new[] { "divide-by-zero", "arithmetic", "anything" }, await RunFail(catalog, new DivideByZeroException()));
        Assert.Equal(new[] { "arithmetic", "anything" }, await RunFail(catalog, new OverflowException())); // Overflow derives from Arithmetic
        Assert.Equal(new[] { "anything" }, await RunFail(catalog, new InvalidOperationException()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Exception_actions_run_nearest_exception_first(bool catalog)
    {
        Assert.Equal(new[] { "action-divide-by-zero", "action-arithmetic", "action-anything" }, await RunFailLoudly(catalog, new DivideByZeroException()));
        Assert.Equal(new[] { "action-anything" }, await RunFailLoudly(catalog, new InvalidOperationException()));
    }

    [Fact]
    public async Task The_catalog_still_recovers_and_observes_the_ordinary_cases()
    {
        ExceptionResolution.ForceCatalog = true;

        try
        {
            lock (Gate) Log.Clear();
            using var provider = Build();
            var sender = provider.GetRequiredService<ISender>();

            Assert.Equal(-1, await sender.Send(new Divide(1, 0)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => sender.Send(new Explode()));

            lock (Gate)
            {
                Assert.Contains("recovered", Log);
                Assert.Contains("action", Log);
            }
        }
        finally
        {
            ExceptionResolution.ForceCatalog = null;
        }
    }

    // --- pipeline order: generated plan versus assembly scan ---

    public class OuterBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
        where TRequest : notnull
    {
        public Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken) => next(cancellationToken);
    }

    public class InnerBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
        where TRequest : notnull
    {
        public Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken) => next(cancellationToken);
    }

    public sealed class InnerCloser : IBehaviorCloser
    {
        public void Close<TRequest, TResponse>(IServiceCollection services, ServiceLifetime lifetime)
            where TRequest : notnull
            => services.AddPipelineBehavior<TRequest, TResponse, InnerBehavior<TRequest, TResponse>>(lifetime);
    }

    public class DivideOnlyBehavior : IPipelineBehavior<Divide, int>
    {
        public Task<int> Handle(Divide request, RequestHandlerDelegate<int> next, CancellationToken cancellationToken) => next(cancellationToken);
    }

    private static void ConfigurePipeline(DispatcherServiceConfiguration configuration)
    {
        configuration.AutoRegisterRequestProcessors = true;
        configuration.AddTracingBehavior();
        configuration.AddLoggingBehavior();
        configuration.AddValidationBehavior();
        configuration.AddOpenBehavior(typeof(OuterBehavior<,>));                       // no closer: closed by reflection on the JIT
        configuration.AddOpenBehavior(typeof(InnerBehavior<,>), new InnerCloser());    // closer: closed at compile time
        configuration.AddBehavior<IPipelineBehavior<Divide, int>, DivideOnlyBehavior>(); // closed for one request
    }

    private static string[] PipelineOf<TRequest, TResponse>(IServiceCollection services)
        where TRequest : notnull
    {
        using var provider = services.BuildServiceProvider();

        return provider.GetServices<IPipelineBehavior<TRequest, TResponse>>()
            .Select(behavior => behavior.GetType().IsGenericType ? behavior.GetType().GetGenericTypeDefinition().Name : behavior.GetType().Name)
            .ToArray();
    }

    [Fact]
    public void The_generated_pipeline_has_the_same_behaviors_in_the_same_order_as_the_scan()
    {
        IServiceCollection Scanned() => new ServiceCollection().AddDispatcher(c =>
        {
            c.RegisterServicesFromAssemblyContaining<FullGeneratedTests>();
            c.TypeEvaluator = t => IsInside(t, typeof(FullGeneratedTests));
            ConfigurePipeline(c);
        });

        IServiceCollection Generated() => new ServiceCollection()
            .AddDispatcherCore(ConfigurePipeline)
            .AddAspNetCoreDispatcherGeneratorsTestsDispatcherHandlers();

        var scannedDivide = PipelineOf<Divide, int>(Scanned());
        var generatedDivide = PipelineOf<Divide, int>(Generated());

        Assert.Equal(scannedDivide, generatedDivide);
        // Exception behaviors outermost, then processors, then the configured behaviors in the order they were added.
        Assert.Equal(
            new[]
            {
                "RequestExceptionActionProcessorBehavior`2", "RequestExceptionProcessorBehavior`2",
                "RequestPreProcessorBehavior`2", "RequestPostProcessorBehavior`2",
                "TracingBehavior`2", "LoggingBehavior`2", "ValidationBehavior`2",
                "OuterBehavior`2", "InnerBehavior`2", "DivideOnlyBehavior",
            },
            generatedDivide);

        Assert.Equal(PipelineOf<PlaceOrder, Result<string>>(Scanned()), PipelineOf<PlaceOrder, Result<string>>(Generated()));
        Assert.DoesNotContain("DivideOnlyBehavior", PipelineOf<PlaceOrder, Result<string>>(Generated()));
    }

    // --- code review regressions ---

    public record RecordHandlerRequest : IRequest<int>;

    public record class RecordHandler : IRequestHandler<RecordHandlerRequest, int>
    {
        public Task<int> Handle(RecordHandlerRequest request, CancellationToken cancellationToken) => Task.FromResult(7);
    }

    public record Dual : IRequest<string>, IRequest<int>;

    public class DualHandler : IRequestHandler<Dual, string>, IRequestHandler<Dual, int>
    {
        Task<string> IRequestHandler<Dual, string>.Handle(Dual request, CancellationToken cancellationToken) => Task.FromResult("text");

        Task<int> IRequestHandler<Dual, int>.Handle(Dual request, CancellationToken cancellationToken) => Task.FromResult(42);
    }

    [Fact]
    public void The_generated_registration_needs_the_dispatcher_to_be_registered_first()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddAspNetCoreDispatcherGeneratorsTestsDispatcherHandlers());
        Assert.Contains("AddDispatcherCore", error.Message);
    }

    [Fact]
    public void Generated_handlers_follow_the_configured_lifetime_unless_one_is_passed()
    {
        ServiceLifetime Of(IServiceCollection services) => services.Single(d => d.ServiceType == typeof(IRequestHandler<Divide, int>)).Lifetime;

        Assert.Equal(ServiceLifetime.Scoped, Of(new ServiceCollection().AddDispatcherCore(c => c.Lifetime = ServiceLifetime.Scoped).AddAspNetCoreDispatcherGeneratorsTestsDispatcherHandlers()));
        Assert.Equal(ServiceLifetime.Singleton, Of(new ServiceCollection().AddDispatcherCore(c => c.Lifetime = ServiceLifetime.Scoped).AddAspNetCoreDispatcherGeneratorsTestsDispatcherHandlers(ServiceLifetime.Singleton)));
        Assert.Equal(ServiceLifetime.Transient, Of(new ServiceCollection().AddDispatcherCore().AddAspNetCoreDispatcherGeneratorsTestsDispatcherHandlers()));
    }

    [Fact]
    public void Generated_processors_follow_AutoRegisterRequestProcessors()
    {
        static int Processors(IServiceCollection services) => services.Count(d => d.ServiceType.IsGenericType && d.ServiceType.GetGenericTypeDefinition() == typeof(IRequestPreProcessor<>));

        Assert.Equal(0, Processors(new ServiceCollection().AddDispatcherCore().AddAspNetCoreDispatcherGeneratorsTestsDispatcherHandlers()));
        Assert.True(Processors(new ServiceCollection().AddDispatcherCore(c => c.AutoRegisterRequestProcessors = true).AddAspNetCoreDispatcherGeneratorsTestsDispatcherHandlers()) > 0);
    }

    [Fact]
    public async Task Record_class_handlers_are_registered()
    {
        using var provider = Build();
        Assert.Equal(7, await provider.GetRequiredService<ISender>().Send(new RecordHandlerRequest()));
    }

    [Fact]
    public async Task A_request_with_two_responses_reaches_the_right_handler()
    {
        using var provider = Build();
        var sender = provider.GetRequiredService<ISender>();

        Assert.Equal("text", await sender.Send<string>(new Dual()));
        Assert.Equal(42, await sender.Send<int>(new Dual()));
    }
}
