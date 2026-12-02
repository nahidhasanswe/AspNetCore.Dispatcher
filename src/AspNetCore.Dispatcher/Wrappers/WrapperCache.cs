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

    public static readonly ConcurrentDictionary<Type, NotificationHandlerWrapper> Notifications = new ConcurrentDictionary<Type, NotificationHandlerWrapper>();

    public static readonly ConcurrentDictionary<Type, StreamRequestHandlerBase> Streams = new ConcurrentDictionary<Type, StreamRequestHandlerBase>();
}
