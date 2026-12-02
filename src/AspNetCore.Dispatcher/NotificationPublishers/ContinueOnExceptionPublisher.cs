using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AspNetCore.Dispatcher.NotificationPublishers;

/// <summary>
/// Runs the handlers one after another and keeps going when one throws, so one failing handler cannot
/// stop the others. Once all have run, a single failure is rethrown as is, several as an <see cref="AggregateException"/>.
/// Cancelling the token stops immediately.
/// </summary>
public class ContinueOnExceptionPublisher : INotificationPublisher
{
    /// <inheritdoc />
    public async Task Publish(IEnumerable<NotificationHandlerExecutor> handlerExecutors, INotification notification, CancellationToken cancellationToken)
    {
        var exceptions = new List<Exception>();

        foreach (var handler in handlerExecutors)
        {
            try
            {
                await handler.HandlerCallback(notification, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                exceptions.Add(exception);
            }
        }

        PublisherUtilities.Throw(exceptions);
    }
}
