using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AspNetCore.Dispatcher.NotificationPublishers;

/// <summary>
/// Runs every handler concurrently on the thread pool and waits for all of them. Unlike
/// <see cref="TaskWhenAllPublisher"/>, a handler that blocks synchronously does not hold up the others, and
/// when several fail every exception is reported in an <see cref="System.AggregateException"/>.
/// </summary>
public class ParallelPublisher : INotificationPublisher
{
    /// <inheritdoc />
    public Task Publish(IEnumerable<NotificationHandlerExecutor> handlerExecutors, INotification notification, CancellationToken cancellationToken)
    {
        var tasks = handlerExecutors
            .Select(handler => Task.Run(() => handler.HandlerCallback(notification, cancellationToken), CancellationToken.None))
            .ToArray();

        return PublisherUtilities.AwaitAll(tasks);
    }
}
