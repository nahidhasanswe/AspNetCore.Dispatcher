using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AspNetCore.Dispatcher.Behaviors;

/// <summary>
/// Logs each request: start (debug), completion with elapsed time (information), a failed
/// <see cref="Result"/> (warning) and thrown exceptions (error, then rethrown).
/// Logging is skipped silently when no <see cref="ILogger{TCategoryName}"/> is registered.
/// </summary>
/// <typeparam name="TRequest">Request type</typeparam>
/// <typeparam name="TResponse">Response type</typeparam>
public class LoggingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly ILogger _logger;

    /// <summary>
    /// Creates the behavior.
    /// </summary>
    public LoggingBehavior(ILogger<LoggingBehavior<TRequest, TResponse>>? logger = null)
        => _logger = (ILogger?)logger ?? NullLogger.Instance;

    /// <inheritdoc />
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var name = typeof(TRequest).Name;
        var stopwatch = Stopwatch.StartNew();

        _logger.LogDebug("Handling {RequestName}", name);

        try
        {
            var response = await next(cancellationToken).ConfigureAwait(false);

            if (response is IResultBase { IsSuccess: false } failed)
            {
                _logger.LogWarning("{RequestName} returned a failed result ({ErrorCode}) after {ElapsedMs}ms", name, failed.Error!.Code, stopwatch.ElapsedMilliseconds);
            }
            else
            {
                _logger.LogInformation("Handled {RequestName} in {ElapsedMs}ms", name, stopwatch.ElapsedMilliseconds);
            }

            return response;
        }
        catch (Exception exception) when (!(exception is OperationCanceledException))
        {
            _logger.LogError(exception, "{RequestName} threw after {ElapsedMs}ms", name, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }
}
