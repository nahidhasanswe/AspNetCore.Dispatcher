using System;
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
    /// scanning (which closes its open generic behaviors on demand instead). Throws when neither was called first,
    /// because the behaviors would otherwise be dropped without any sign of it.
    /// </summary>
    public static DispatcherBehaviorPlan? GetBehaviorPlan(IServiceCollection services)
    {
        var dispatcherRegistered = false;

        foreach (var descriptor in services)
        {
            if (descriptor.ServiceType == typeof(DispatcherBehaviorPlan))
            {
                return descriptor.ImplementationInstance as DispatcherBehaviorPlan;
            }

            if (descriptor.ServiceType == typeof(IDispatcher))
            {
                dispatcherRegistered = true;
            }
        }

        if (!dispatcherRegistered)
        {
            throw new InvalidOperationException(
                "Call AddDispatcherCore (or AddDispatcher) before the generated Add<Assembly>DispatcherHandlers, " +
                "otherwise the pipeline behaviors cannot be registered for the handlers.");
        }

        return null;
    }

    /// <summary>
    /// Whether pre and post processors found by the generator are registered. Follows
    /// <c>AutoRegisterRequestProcessors</c>, as scanning does; always true when the dispatcher was registered by scanning.
    /// </summary>
    public static bool ProcessorsEnabled(DispatcherBehaviorPlan? plan) => plan == null || plan.ProcessorsEnabled;

    /// <summary>
    /// Pre-creates the wrapper for a request and its response, and closes the pipeline behaviors for it, in
    /// pipeline order. Call it for a handler you registered by hand when you use <c>AddDispatcherCore</c>.
    /// </summary>
    public static void AddRequest<TRequest, TResponse>(IServiceCollection services, DispatcherBehaviorPlan? plan)
        where TRequest : notnull, IRequest<TResponse>
    {
        var wrapper = new RequestHandlerWrapperImpl<TRequest, TResponse>();

        // The first response a request declares owns the per-type entry; any other goes by (request, response).
        if (WrapperCache.Requests.GetOrAdd(typeof(TRequest), wrapper) is not RequestHandlerWrapper<TResponse>)
        {
            WrapperCache.RequestsByResponse.TryAdd((typeof(TRequest), typeof(TResponse)), wrapper);
        }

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
