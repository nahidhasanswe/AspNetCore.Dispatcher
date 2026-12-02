using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using AspNetCore.Dispatcher.Internal;
using AspNetCore.Dispatcher.Wrappers;

namespace AspNetCore.Dispatcher;

/// <summary>
/// Infrastructure for code emitted by <c>AspNet.Core.Dispatcher.Generators</c>. It creates the
/// per-message wrappers directly, so the dispatcher does not need <c>MakeGenericType</c> or
/// <c>Activator</c> the first time a message is sent. Not intended to be called by hand.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class DispatcherGeneratedRegistry
{
    /// <summary>
    /// Finds the behavior plan that <c>AddDispatcherCore</c> registered, or null when the dispatcher was registered by
    /// scanning (which closes its open generic behaviors on demand instead).
    /// </summary>
    public static DispatcherBehaviorPlan? GetBehaviorPlan(IServiceCollection services)
    {
        foreach (var descriptor in services)
        {
            if (descriptor.ServiceType == typeof(DispatcherBehaviorPlan))
            {
                return descriptor.ImplementationInstance as DispatcherBehaviorPlan;
            }
        }

        return null;
    }

    /// <summary>
    /// Pre-creates the wrapper for a request and its response, and closes the pipeline behaviors for it, in
    /// pipeline order. Call it for a handler you registered by hand when you use <c>AddDispatcherCore</c>.
    /// </summary>
    public static void AddRequest<TRequest, TResponse>(IServiceCollection services, DispatcherBehaviorPlan? plan)
        where TRequest : notnull, IRequest<TResponse>
    {
        WrapperCache.Requests.TryAdd(typeof(TRequest), new RequestHandlerWrapperImpl<TRequest, TResponse>());
        plan?.Apply<TRequest, TResponse>(services);
    }

    /// <summary>Pre-creates the wrapper for a notification.</summary>
    public static void AddNotification<TNotification>()
        where TNotification : INotification
        => WrapperCache.Notifications.TryAdd(typeof(TNotification), new NotificationHandlerWrapperImpl<TNotification>());

    /// <summary>Pre-creates the wrapper for a stream request and its item type.</summary>
    public static void AddStream<TRequest, TResponse>()
        where TRequest : IStreamRequest<TResponse>
        => WrapperCache.Streams.TryAdd(typeof(TRequest), new StreamRequestHandlerWrapperImpl<TRequest, TResponse>());

    /// <summary>
    /// Records an exception handler for a request, so exceptions can be matched to it without reflection under Native AOT.
    /// </summary>
    public static void AddExceptionHandler<TRequest, TResponse, TException>()
        where TRequest : notnull
        where TException : System.Exception
        => ExceptionHandlerCatalog<TRequest, TResponse>.Add(new ExceptionHandlerEntryImpl<TRequest, TResponse, TException>());

    /// <summary>
    /// Records an exception action for a request, so exceptions can be matched to it without reflection under Native AOT.
    /// </summary>
    public static void AddExceptionAction<TRequest, TException>()
        where TRequest : notnull
        where TException : System.Exception
        => ExceptionActionCatalog<TRequest>.Add(new ExceptionActionEntryImpl<TRequest, TException>());
}
