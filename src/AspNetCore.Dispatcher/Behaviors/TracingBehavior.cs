using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher.Diagnostics;
using AspNetCore.Dispatcher.Results;

namespace AspNetCore.Dispatcher.Behaviors;

/// <summary>
/// Wraps each request in an <see cref="Activity"/> on <see cref="DispatcherDiagnostics.ActivitySource"/>,
/// tagging the request type and marking the activity as an error on an exception or a failed <see cref="Result"/>.
/// </summary>
/// <typeparam name="TRequest">Request type</typeparam>
/// <typeparam name="TResponse">Response type</typeparam>
public class TracingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    /// <inheritdoc />
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        using var activity = DispatcherDiagnostics.ActivitySource.StartActivity("dispatcher.send");

        if (activity == null)
        {
            return await next(cancellationToken).ConfigureAwait(false);
        }

        activity.SetTag("dispatcher.request", typeof(TRequest).FullName);

        try
        {
            var response = await next(cancellationToken).ConfigureAwait(false);

            if (response is IResultBase { IsSuccess: false } failed)
            {
                activity.SetTag("dispatcher.error_code", failed.Error!.Code);
                activity.SetStatus(ActivityStatusCode.Error, failed.Error.Message);
            }

            return response;
        }
        catch (Exception exception)
        {
            activity.SetTag("exception.type", exception.GetType().FullName);
            activity.SetStatus(ActivityStatusCode.Error, exception.Message);
            throw;
        }
    }
}
