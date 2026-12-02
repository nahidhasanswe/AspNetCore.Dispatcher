using System.ComponentModel;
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
    /// <summary>Pre-creates the wrapper for a request and its response.</summary>
    public static void AddRequest<TRequest, TResponse>()
        where TRequest : IRequest<TResponse>
        => WrapperCache.Requests.TryAdd(typeof(TRequest), new RequestHandlerWrapperImpl<TRequest, TResponse>());

    /// <summary>Pre-creates the wrapper for a notification.</summary>
    public static void AddNotification<TNotification>()
        where TNotification : INotification
        => WrapperCache.Notifications.TryAdd(typeof(TNotification), new NotificationHandlerWrapperImpl<TNotification>());

    /// <summary>Pre-creates the wrapper for a stream request and its item type.</summary>
    public static void AddStream<TRequest, TResponse>()
        where TRequest : IStreamRequest<TResponse>
        => WrapperCache.Streams.TryAdd(typeof(TRequest), new StreamRequestHandlerWrapperImpl<TRequest, TResponse>());
}
