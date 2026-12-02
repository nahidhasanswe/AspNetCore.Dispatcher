using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher.Behaviors;
using AspNetCore.Dispatcher.Diagnostics;
using AspNetCore.Dispatcher.NotificationPublishers;
using AspNetCore.Dispatcher.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AspNetCore.Dispatcher.Tests;

public class FeatureTests
{
    public class Create : IRequest<Result<string>> { public string Name { get; set; } = ""; }
    public class CreatePlain : IRequest<string> { public string Name { get; set; } = ""; }
    public class Fail : IRequest<Result> { }

    public class CreateHandler : IRequestHandler<Create, Result<string>>
    {
        public Task<Result<string>> Handle(Create request, CancellationToken ct) => Task.FromResult(Result.Success(request.Name));
    }

    public class CreatePlainHandler : IRequestHandler<CreatePlain, string>
    {
        public Task<string> Handle(CreatePlain request, CancellationToken ct) => Task.FromResult(request.Name);
    }

    public class FailHandler : IRequestHandler<Fail, Result>
    {
        public Task<Result> Handle(Fail request, CancellationToken ct) => Task.FromResult<Result>(Error.Conflict("c", "conflict"));
    }

    public class CreateValidator : IRequestValidator<Create>
    {
        public Task<IReadOnlyList<ValidationFailure>> Validate(Create r, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<ValidationFailure>>(r.Name.Length == 0 ? new[] { new ValidationFailure("Name", "required") } : new ValidationFailure[0]);
    }

    public class CreatePlainValidator : IRequestValidator<CreatePlain>
    {
        public Task<IReadOnlyList<ValidationFailure>> Validate(CreatePlain r, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<ValidationFailure>>(r.Name.Length == 0 ? new[] { new ValidationFailure("Name", "required") } : new ValidationFailure[0]);
    }

    private static ServiceProvider Build(Action<DispatcherServiceConfiguration> configure, Action<IServiceCollection>? services = null)
    {
        var collection = new ServiceCollection();
        services?.Invoke(collection);
        collection.AddDispatcher(c =>
        {
            c.RegisterServicesFromAssemblyContaining<FeatureTests>();
            c.TypeEvaluator = t => t.DeclaringType == typeof(FeatureTests);
            configure(c);
        });
        return collection.BuildServiceProvider();
    }

    [Fact]
    public async Task Validation_returns_a_failed_result_when_the_response_is_a_result()
    {
        using var provider = Build(c => c.AddValidationBehavior());
        var result = await provider.GetRequiredService<ISender>().Send(new Create());

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal("Name", result.Error.ValidationFailures.Single().PropertyName);
        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public async Task Validation_passes_a_valid_request_through()
    {
        using var provider = Build(c => c.AddValidationBehavior());
        var result = await provider.GetRequiredService<ISender>().Send(new Create { Name = "x" });

        Assert.Equal("x", result.Value);
    }

    [Fact]
    public async Task Validation_throws_when_the_response_is_not_a_result()
    {
        using var provider = Build(c => c.AddValidationBehavior());
        var exception = await Assert.ThrowsAsync<ValidationException>(() => provider.GetRequiredService<ISender>().Send(new CreatePlain()));

        Assert.Equal("required", exception.Failures.Single().Message);
    }

    [Fact]
    public void Result_helpers_behave()
    {
        Assert.True(ResultFailure<Result>.IsSupported);
        Assert.True(ResultFailure<Result<int>>.IsSupported);
        Assert.False(ResultFailure<string>.IsSupported);

        Result<int> implicitValue = 5;
        Assert.Equal(5, implicitValue.Value);
        Assert.Equal("ok", implicitValue.Match(v => "ok", e => "bad"));
        Assert.Equal(Error.NotFound("a", "b"), Error.NotFound("a", "b"));
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new List<(LogLevel, string)>();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public async Task Logging_works_without_a_logger_registered()
    {
        using var provider = Build(c => c.AddLoggingBehavior());
        Assert.Equal("x", await provider.GetRequiredService<ISender>().Send(new CreatePlain { Name = "x" }));
    }

    [Fact]
    public async Task Logging_warns_on_a_failed_result()
    {
        var logger = new ListLogger<LoggingBehavior<Fail, Result>>();
        using var provider = Build(c => c.AddLoggingBehavior(), s => s.AddSingleton<ILogger<LoggingBehavior<Fail, Result>>>(logger));

        await provider.GetRequiredService<ISender>().Send(new Fail());

        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("(c)"));
    }

    [Fact]
    public async Task Tracing_emits_an_activity_with_error_status_for_a_failed_result()
    {
        var started = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == DispatcherDiagnostics.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = a => { lock (started) started.Add(a); }
        };
        ActivitySource.AddActivityListener(listener);

        using var provider = Build(c => c.AddTracingBehavior());
        await provider.GetRequiredService<ISender>().Send(new Fail());

        Activity activity;
        lock (started) activity = started.Single(a => a.GetTagItem("dispatcher.request")?.ToString()!.EndsWith("+Fail") == true);
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Equal("c", activity.GetTagItem("dispatcher.error_code"));
    }

    public class Note : INotification { }
    public class GoodHandler : INotificationHandler<Note>
    {
        public static int Calls;
        public Task Handle(Note n, CancellationToken ct) { Interlocked.Increment(ref Calls); return Task.CompletedTask; }
    }
    public class BadHandlerOne : INotificationHandler<Note>
    {
        public Task Handle(Note n, CancellationToken ct) => throw new InvalidOperationException("one");
    }
    public class BadHandlerTwo : INotificationHandler<Note>
    {
        public Task Handle(Note n, CancellationToken ct) => throw new ArgumentException("two");
    }
    public class SlowHandler : INotificationHandler<Note>
    {
        public static bool Cancelled;
        public async Task Handle(Note n, CancellationToken ct)
        {
            try { await Task.Delay(5000, ct); }
            catch (OperationCanceledException) { Cancelled = true; throw; }
        }
    }

    private static ServiceProvider BuildPublisher(INotificationPublisher publisher, params Type[] handlers)
        => Build(c =>
        {
            c.TypeEvaluator = t => handlers.Contains(t);
            c.NotificationPublisher = publisher;
        });

    [Fact]
    public async Task ContinueOnException_runs_all_handlers_then_aggregates()
    {
        GoodHandler.Calls = 0;
        using var provider = BuildPublisher(new ContinueOnExceptionPublisher(), typeof(BadHandlerOne), typeof(GoodHandler), typeof(BadHandlerTwo));

        var exception = await Assert.ThrowsAsync<AggregateException>(() => provider.GetRequiredService<IPublisher>().Publish(new Note()));

        Assert.Equal(2, exception.InnerExceptions.Count);
        Assert.Equal(1, GoodHandler.Calls);
    }

    [Fact]
    public async Task ContinueOnException_rethrows_a_single_failure_unwrapped()
    {
        using var provider = BuildPublisher(new ContinueOnExceptionPublisher(), typeof(BadHandlerOne), typeof(GoodHandler));

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetRequiredService<IPublisher>().Publish(new Note()));
    }

    [Fact]
    public async Task Parallel_runs_every_handler_and_reports_all_failures()
    {
        GoodHandler.Calls = 0;
        using var provider = BuildPublisher(new ParallelPublisher(), typeof(BadHandlerOne), typeof(GoodHandler), typeof(BadHandlerTwo));

        var exception = await Assert.ThrowsAsync<AggregateException>(() => provider.GetRequiredService<IPublisher>().Publish(new Note()));

        Assert.Equal(2, exception.InnerExceptions.Count);
        Assert.Equal(1, GoodHandler.Calls);
    }

    [Fact]
    public async Task StopOnFirstException_cancels_the_other_handlers_and_reports_only_the_real_failure()
    {
        SlowHandler.Cancelled = false;
        using var provider = BuildPublisher(new StopOnFirstExceptionPublisher(), typeof(BadHandlerOne), typeof(SlowHandler));

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetRequiredService<IPublisher>().Publish(new Note()));

        Assert.True(SlowHandler.Cancelled);
    }
}
