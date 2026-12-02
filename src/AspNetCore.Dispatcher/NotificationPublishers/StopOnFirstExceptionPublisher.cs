using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AspNetCore.Dispatcher.NotificationPublishers;

/// <summary>
/// Runs every handler concurrently and, as soon as one throws, cancels the token the others received.
/// The failure is rethrown once all handlers have finished; cancellations caused by that are not reported.
/// Handlers must honour their <see cref="CancellationToken"/> for the early stop to have an effect.
/// </summary>
public class StopOnFirstExceptionPublisher : INotificationPublisher
{
    /// <inheritdoc />
    public async Task Publish(IEnumerable<NotificationHandlerExecutor> handlerExecutors, INotification notification, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var tasks = handlerExecutors
            .Select(handler => Task.Run(async () =>
            {
                try
                {
                    await handler.HandlerCallback(notification, linked.Token).ConfigureAwait(false);
                }
                catch (Exception) when (!cancellationToken.IsCancellationRequested)
                {
                    linked.Cancel();
                    throw;
                }
            }, CancellationToken.None))
            .ToArray();

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch
        {
            var failures = tasks
                .Where(static t => t.IsFaulted)
                .SelectMany(static t => t.Exception!.InnerExceptions)
                .Where(e => !(e is OperationCanceledException) || cancellationToken.IsCancellationRequested)
                .ToList();

            PublisherUtilities.Throw(failures, tasks);
            throw;
        }
    }
}
