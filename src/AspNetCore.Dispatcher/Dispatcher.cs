using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher.Diagnostics;
using AspNetCore.Dispatcher.NotificationPublishers;
using AspNetCore.Dispatcher.Wrappers;

namespace AspNetCore.Dispatcher;

/// <summary>
/// Default <see cref="IDispatcher"/> implementation. Resolves handlers, behaviors and
/// notification handlers from an <see cref="IServiceProvider"/>.
/// </summary>
public class Dispatcher : IDispatcher
{
    private static readonly ConcurrentDictionary<Type, RequestHandlerBase> RequestHandlers = WrapperCache.Requests;
    private static readonly ConcurrentDictionary<Type, NotificationHandlerWrapper> NotificationHandlers = WrapperCache.Notifications;
    private static readonly ConcurrentDictionary<Type, StreamRequestHandlerBase> StreamRequestHandlers = WrapperCache.Streams;

    private readonly IServiceProvider _serviceProvider;
    private readonly INotificationPublisher _publisher;

    /// <summary>
    /// Initializes a new instance using the default <see cref="ForeachAwaitPublisher"/>.
    /// </summary>
    /// <param name="serviceProvider">Service provider used to resolve handlers and behaviors</param>
    public Dispatcher(IServiceProvider serviceProvider)
        : this(serviceProvider, new ForeachAwaitPublisher())
    {
    }

    /// <summary>
    /// Initializes a new instance with a custom notification publishing strategy.
    /// </summary>
    /// <param name="serviceProvider">Service provider used to resolve handlers and behaviors</param>
    /// <param name="publisher">Notification publishing strategy</param>
    public Dispatcher(IServiceProvider serviceProvider, INotificationPublisher publisher)
    {
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _publisher = publisher ?? throw new ArgumentNullException(nameof(publisher));
    }

    /// <inheritdoc />
    public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        var handler = RequestHandlers.GetOrAdd(request.GetType(), static requestType => CreateRequestHandler(requestType, typeof(TResponse)));

        if (handler is RequestHandlerWrapper<TResponse> typed)
        {
            return typed.Handle(request, _serviceProvider, cancellationToken);
        }

        // A request can declare several responses; the per-type cache keeps the first, the rest are found by response.
        if (WrapperCache.RequestsByResponse.TryGetValue((request.GetType(), typeof(TResponse)), out var byResponse)
            && byResponse is RequestHandlerWrapper<TResponse> typedByResponse)
        {
            return typedByResponse.Handle(request, _serviceProvider, cancellationToken);
        }

        if (HasOtherResponse(request.GetType(), typeof(TResponse)))
        {
            var other = WrapperCache.RequestsByResponse.GetOrAdd((request.GetType(), typeof(TResponse)), static key => CreateRequestHandler(key.Request, key.Response));

            if (other is RequestHandlerWrapper<TResponse> typedOther)
            {
                return typedOther.Handle(request, _serviceProvider, cancellationToken);
            }
        }

        // IRequest<out TResponse> is covariant, so the static TResponse can be a base of the response
        // the request really declares. The wrapper is built for the declared response type.
        return HandleAndCast<TResponse>(handler.Handle(request, _serviceProvider, cancellationToken));
    }

    /// <inheritdoc />
    public Task Send<TRequest>(TRequest request, CancellationToken cancellationToken = default)
        where TRequest : IRequest
    {
        if (request == null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        // Key on the runtime type, not typeof(TRequest): generic inference picks up the static
        // type, so a request held in a base-typed or interface-typed variable would otherwise look
        // for a handler of the base type and cache that wrapper for everyone else.
        var handler = RequestHandlers.GetOrAdd(request.GetType(), static requestType => CreateRequestHandler(requestType, typeof(Unit)));

        return handler.Handle(request, _serviceProvider, cancellationToken);
    }

    /// <inheritdoc />
    public Task<object?> Send(object request, CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        var handler = RequestHandlers.GetOrAdd(request.GetType(), static requestType => CreateRequestHandler(requestType, null));

        return handler.Handle(request, _serviceProvider, cancellationToken);
    }

    /// <inheritdoc />
    public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        var streamHandler = StreamRequestHandlers.GetOrAdd(request.GetType(), static requestType => CreateStreamHandler(requestType, typeof(TResponse)));

        if (streamHandler is StreamRequestHandlerWrapper<TResponse> typed)
        {
            return typed.Handle(request, _serviceProvider, cancellationToken);
        }

        return CastStream<TResponse>(streamHandler.Handle(request, _serviceProvider, cancellationToken));
    }

    /// <inheritdoc />
    public IAsyncEnumerable<object?> CreateStream(object request, CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        var handler = StreamRequestHandlers.GetOrAdd(request.GetType(), static requestType => CreateStreamHandler(requestType, null));

        return handler.Handle(request, _serviceProvider, cancellationToken);
    }

    /// <inheritdoc />
    public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification
    {
        if (notification == null)
        {
            throw new ArgumentNullException(nameof(notification));
        }

        return PublishNotification(notification, cancellationToken);
    }

    /// <inheritdoc />
    public Task Publish(object notification, CancellationToken cancellationToken = default)
    {
        if (notification == null)
        {
            throw new ArgumentNullException(nameof(notification));
        }

        if (notification is INotification instance)
        {
            return PublishNotification(instance, cancellationToken);
        }

        throw new ArgumentException($"{nameof(notification)} does not implement {nameof(INotification)}", nameof(notification));
    }

    /// <summary>
    /// Override in a derived class to control how the notification handlers are invoked,
    /// for example to swallow exceptions or to fan out onto the thread pool.
    /// </summary>
    /// <param name="handlerExecutors">The resolved handlers</param>
    /// <param name="notification">The notification being published</param>
    /// <param name="cancellationToken">Cancellation token</param>
    protected virtual Task PublishCore(IEnumerable<NotificationHandlerExecutor> handlerExecutors, INotification notification, CancellationToken cancellationToken)
        => _publisher.Publish(handlerExecutors, notification, cancellationToken);

    private Task PublishNotification(INotification notification, CancellationToken cancellationToken)
    {
        var handler = NotificationHandlers.GetOrAdd(notification.GetType(), static notificationType => CreateNotificationHandler(notificationType));

        var activity = DispatcherDiagnostics.ActivitySource.StartActivity("dispatcher.publish");

        if (activity == null)
        {
            return handler.Handle(notification, _serviceProvider, PublishCore, cancellationToken);
        }

        activity.SetTag("dispatcher.notification", notification.GetType().FullName);

        return PublishWithActivity(activity, handler, notification, cancellationToken);
    }

    private async Task PublishWithActivity(Activity activity, NotificationHandlerWrapper handler, INotification notification, CancellationToken cancellationToken)
    {
        using (activity)
        {
            try
            {
                await handler.Handle(notification, _serviceProvider, PublishCore, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                activity.SetTag("exception.type", exception.GetType().FullName);
                activity.SetStatus(ActivityStatusCode.Error, exception.Message);
                throw;
            }
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = ReflectionFallback)]
    private static bool HasOtherResponse(Type requestType, Type response)
    {
        // Only a request that really implements IRequest<response> exactly, and is not the cached wrapper's response.
        foreach (var candidate in requestType.GetInterfaces())
        {
            if (candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IRequest<>) && candidate.GetGenericArguments()[0] == response)
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<TResponse> HandleAndCast<TResponse>(Task<object?> task)
        => (TResponse)(await task.ConfigureAwait(false))!;

    private static async IAsyncEnumerable<TResponse> CastStream<TResponse>(
        IAsyncEnumerable<object?> source,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            yield return (TResponse)item!;
        }
    }

    private const string ReflectionFallback = "Reached only when the message was not pre-registered by the source generator. Under Native AOT RequireDynamicCode throws first; on the JIT the types are not trimmed.";

    /// <summary>
    /// Under Native AOT there is no runtime code generation, so a wrapper that the source generator did not
    /// pre-create cannot be built. Say so, instead of failing deep inside the runtime.
    /// </summary>
    private static void RequireDynamicCode(Type messageType)
    {
#if NET
        if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
        {
            throw new InvalidOperationException(
                $"'{messageType}' has no pre-generated handler wrapper, and Native AOT cannot create one at runtime. " +
                "Register handlers with AspNet.Core.Dispatcher.Generators (AddDispatcherCore plus the generated Add<Assembly>DispatcherHandlers) " +
                "and make sure the assembly that declares this message and its handler is processed by the generator.");
        }
#endif
    }

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = ReflectionFallback)]
    private static NotificationHandlerWrapper CreateNotificationHandler(Type notificationType)
    {
#if NET
        // The generated registration pre-creates a wrapper for every notification that has a handler. Under Native AOT
        // a notification without one is therefore a notification with no handlers, which publishes as a no-op.
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return NoNotificationHandlers.Instance;
        }
#endif

        var wrapper = Activator.CreateInstance(typeof(NotificationHandlerWrapperImpl<>).MakeGenericType(notificationType))
                      ?? throw new InvalidOperationException($"Could not create wrapper for type {notificationType}");

        return (NotificationHandlerWrapper)wrapper;
    }

    /// <summary>
    /// Builds the wrapper for a request type. The response type is the one the request declares:
    /// <paramref name="preferredResponse"/> when the request implements exactly that
    /// <see cref="IRequest{TResponse}"/>, otherwise the first one it implements.
    /// </summary>
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = ReflectionFallback)]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = ReflectionFallback)]
    private static RequestHandlerBase CreateRequestHandler(Type requestType, Type? preferredResponse)
    {
        RequireDynamicCode(requestType);

        var responseType = FindResponseType(requestType, typeof(IRequest<>), preferredResponse)
                           ?? throw new ArgumentException($"{requestType.Name} does not implement {nameof(IRequest)}", "request");

        var wrapper = Activator.CreateInstance(typeof(RequestHandlerWrapperImpl<,>).MakeGenericType(requestType, responseType))
                      ?? throw new InvalidOperationException($"Could not create wrapper for type {requestType}");

        return (RequestHandlerBase)wrapper;
    }

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = ReflectionFallback)]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = ReflectionFallback)]
    private static StreamRequestHandlerBase CreateStreamHandler(Type requestType, Type? preferredResponse)
    {
        RequireDynamicCode(requestType);

        var responseType = FindResponseType(requestType, typeof(IStreamRequest<>), preferredResponse)
                           ?? throw new ArgumentException($"{requestType.Name} does not implement IStreamRequest<TResponse>", "request");

        var wrapper = Activator.CreateInstance(typeof(StreamRequestHandlerWrapperImpl<,>).MakeGenericType(requestType, responseType))
                      ?? throw new InvalidOperationException($"Could not create wrapper for type {requestType}");

        return (StreamRequestHandlerBase)wrapper;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = ReflectionFallback)]
    private static Type? FindResponseType(Type requestType, Type openInterface, Type? preferredResponse)
    {
        Type? first = null;

        foreach (var candidate in requestType.GetInterfaces())
        {
            if (!candidate.IsGenericType || candidate.GetGenericTypeDefinition() != openInterface)
            {
                continue;
            }

            var response = candidate.GetGenericArguments()[0];

            if (response == preferredResponse)
            {
                return response;
            }

            first ??= response;
        }

        return first;
    }
}
