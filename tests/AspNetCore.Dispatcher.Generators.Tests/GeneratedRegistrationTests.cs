using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher.Wrappers;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AspNetCore.Dispatcher.Generators.Tests;

public class GeneratedRegistrationTests
{
    // --- handlers the generator must register ---

    public record Greet(string Name) : IRequest<string>;

    public class GreetHandler : IRequestHandler<Greet, string>
    {
        public Task<string> Handle(Greet request, CancellationToken cancellationToken) => Task.FromResult("hello " + request.Name);
    }

    public record Store(string Value) : IRequest;

    public class StoreHandler : IRequestHandler<Store>
    {
        public static readonly List<string> Stored = new List<string>();

        public Task Handle(Store request, CancellationToken cancellationToken)
        {
            Stored.Add(request.Value);
            return Task.CompletedTask;
        }
    }

    public record Shout(string Text) : IRequest<string>;

    // A handler that arrives through the synchronous base class, not a direct interface list.
    public class ShoutHandler : RequestHandler<Shout, string>
    {
        protected override string Handle(Shout request) => request.Text.ToUpperInvariant();
    }

    public record Counted : INotification;

    public class CountedFirst : INotificationHandler<Counted>
    {
        public static int Calls;
        public Task Handle(Counted notification, CancellationToken cancellationToken) { Calls++; return Task.CompletedTask; }
    }

    public class CountedSecond : INotificationHandler<Counted>
    {
        public static int Calls;
        public Task Handle(Counted notification, CancellationToken cancellationToken) { Calls++; return Task.CompletedTask; }
    }

    public record Numbers(int Count) : IStreamRequest<int>;

    public class NumbersHandler : IStreamRequestHandler<Numbers, int>
    {
        public async IAsyncEnumerable<int> Handle(Numbers request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            for (var i = 1; i <= request.Count; i++)
            {
                yield return i;
                await Task.Yield();
            }
        }
    }

    internal record Hidden(int Id) : IRequest<int>;

    internal class HiddenHandler : IRequestHandler<Hidden, int>
    {
        public Task<int> Handle(Hidden request, CancellationToken cancellationToken) => Task.FromResult(request.Id * 2);
    }

    // --- handlers the generator must skip (each would break compilation of the generated code if included) ---

    #pragma warning disable DISP002 // the generator is meant to skip these
    private record Secret : IRequest<string>;

    private class SecretHandler : IRequestHandler<Secret, string>
    {
        public Task<string> Handle(Secret request, CancellationToken cancellationToken) => Task.FromResult("secret");
    }

#pragma warning restore DISP002

    public abstract class AbstractHandler : IRequestHandler<Greet, string>
    {
        public abstract Task<string> Handle(Greet request, CancellationToken cancellationToken);
    }

    public class OpenGenericHandler<T> : INotificationHandler<Wrapped<T>>
        where T : INotification
    {
        public Task Handle(Wrapped<T> notification, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    public record Wrapped<T> : INotification where T : INotification;

    private static ServiceProvider Build(System.Action<DispatcherServiceConfiguration>? configure = null)
        => new ServiceCollection()
            .AddDispatcherCore(configure)
            .AddAspNetCoreDispatcherGeneratorsTestsDispatcherHandlers()
            .BuildServiceProvider();

    [Fact]
    public async Task Sends_a_request_without_any_assembly_scan()
    {
        using var provider = Build();

        Assert.Equal("hello world", await provider.GetRequiredService<ISender>().Send(new Greet("world")));
    }

    [Fact]
    public async Task Sends_a_void_request_through_the_generated_adapter()
    {
        using var provider = Build();

        await provider.GetRequiredService<ISender>().Send(new Store("kept"));

        Assert.Contains("kept", StoreHandler.Stored);
    }

    [Fact]
    public async Task Sends_to_a_handler_that_derives_from_the_synchronous_base_class()
    {
        using var provider = Build();

        Assert.Equal("HEY", await provider.GetRequiredService<ISender>().Send(new Shout("hey")));
    }

    [Fact]
    public async Task Publishes_to_every_generated_notification_handler()
    {
        CountedFirst.Calls = 0;
        CountedSecond.Calls = 0;
        using var provider = Build();

        await provider.GetRequiredService<IPublisher>().Publish(new Counted());

        Assert.Equal(1, CountedFirst.Calls);
        Assert.Equal(1, CountedSecond.Calls);
    }

    [Fact]
    public async Task Streams_through_a_generated_stream_handler()
    {
        using var provider = Build();

        var items = new List<int>();
        await foreach (var item in provider.GetRequiredService<ISender>().CreateStream(new Numbers(3)))
        {
            items.Add(item);
        }

        Assert.Equal(new[] { 1, 2, 3 }, items);
    }

    [Fact]
    public async Task Registers_internal_handlers_the_assembly_can_see()
    {
        using var provider = Build();

        Assert.Equal(42, await provider.GetRequiredService<ISender>().Send(new Hidden(21)));
    }

    [Fact]
    public void Creates_the_wrappers_at_registration_so_the_first_send_does_no_reflection()
    {
        using var provider = Build();

        // Nothing has been sent yet; the generated code must already have filled the cache.
        Assert.True(WrapperCache.Requests.ContainsKey(typeof(Greet)));
        Assert.True(WrapperCache.Requests.ContainsKey(typeof(Store)));
        Assert.True(WrapperCache.Notifications.ContainsKey(typeof(Counted)));
        Assert.True(WrapperCache.Streams.ContainsKey(typeof(Numbers)));
    }

    [Fact]
    public void Skips_abstract_generic_and_inaccessible_handlers()
    {
        using var provider = Build();

        // The abstract handler must not shadow the real one, and nothing is registered for the private request.
        Assert.IsType<GreetHandler>(provider.GetRequiredService<IRequestHandler<Greet, string>>());

        // OpenGenericHandler<T> handles Wrapped<T>, which does not map onto its interface, so it is not generated.
        // (Other open generic handlers in this assembly do serve every notification, so look for this one by type.)
        Assert.DoesNotContain(
            provider.GetServices<INotificationHandler<Wrapped<Counted>>>(),
            handler => handler.GetType().IsGenericType && handler.GetType().GetGenericTypeDefinition() == typeof(OpenGenericHandler<>));
        Assert.Null(provider.GetService<IRequestHandler<Secret, string>>());
    }

    [Fact]
    public async Task Built_in_behaviors_still_wrap_generated_handlers()
    {
        using var provider = Build(c => c.AddValidationBehavior());

        Assert.Equal("hello x", await provider.GetRequiredService<ISender>().Send(new Greet("x")));
        Assert.Contains(provider.GetServices<IPipelineBehavior<Greet, string>>(), b => b.GetType().Name.StartsWith("ValidationBehavior"));
    }

    [Fact]
    public void The_registration_honours_the_requested_lifetime()
    {
        var services = new ServiceCollection()
            .AddDispatcherCore()
            .AddAspNetCoreDispatcherGeneratorsTestsDispatcherHandlers(ServiceLifetime.Singleton);

        var descriptor = services.Single(d => d.ServiceType == typeof(IRequestHandler<Greet, string>));

        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
    }
}
