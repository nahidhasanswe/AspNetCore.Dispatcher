using System;
using System.Collections.Concurrent;

namespace AspNetCore.Dispatcher.Wrappers;

/// <summary>
/// The per-message-type wrappers shared by every dispatcher. Filled lazily by reflection, or ahead of
/// time by <see cref="DispatcherGeneratedRegistry"/> so the first send does no reflection.
/// </summary>
internal static class WrapperCache
{
    public static readonly ConcurrentDictionary<Type, RequestHandlerBase> Requests = new ConcurrentDictionary<Type, RequestHandlerBase>();

    /// <summary>
    /// Wrappers by request and response, for a request that declares more than one response. <see cref="Requests"/>
    /// holds one wrapper per request type, so the others live here.
    /// </summary>
    public static readonly ConcurrentDictionary<(Type Request, Type Response), RequestHandlerBase> RequestsByResponse = new ConcurrentDictionary<(Type Request, Type Response), RequestHandlerBase>();

    public static readonly ConcurrentDictionary<Type, NotificationHandlerWrapper> Notifications = new ConcurrentDictionary<Type, NotificationHandlerWrapper>();

    public static readonly ConcurrentDictionary<Type, StreamRequestHandlerBase> Streams = new ConcurrentDictionary<Type, StreamRequestHandlerBase>();
}
