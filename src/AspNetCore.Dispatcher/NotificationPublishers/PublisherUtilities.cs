using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;

namespace AspNetCore.Dispatcher.NotificationPublishers;

internal static class PublisherUtilities
{
    /// <summary>
    /// Awaits every task and reports all failures: the original exception when one failed, an
    /// <see cref="AggregateException"/> when several did. <c>await Task.WhenAll</c> alone keeps only the first.
    /// </summary>
    public static async Task AwaitAll(IReadOnlyCollection<Task> tasks)
    {
        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch
        {
            Throw(tasks.Where(static t => t.IsFaulted).SelectMany(static t => t.Exception!.InnerExceptions).ToList(), tasks);
            throw;
        }
    }

    public static void Throw(IReadOnlyList<Exception> exceptions, IReadOnlyCollection<Task>? tasks = null)
    {
        if (exceptions.Count == 1)
        {
            ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
        }

        if (exceptions.Count > 1)
        {
            throw new AggregateException(exceptions);
        }

        // Nothing faulted, so the failure was a cancellation.
        if (tasks != null && tasks.Any(static t => t.IsCanceled))
        {
            throw new OperationCanceledException();
        }
    }
}
