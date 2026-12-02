using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher.Results;

namespace AspNetCore.Dispatcher.Behaviors;

/// <summary>
/// Validates a request before its handler runs. Implementations are discovered by assembly scanning
/// and used by <see cref="ValidationBehavior{TRequest, TResponse}"/>.
/// </summary>
/// <typeparam name="TRequest">Request type</typeparam>
public interface IRequestValidator<in TRequest>
    where TRequest : notnull
{
    /// <summary>
    /// Returns the problems found, or an empty list when the request is valid.
    /// </summary>
    /// <param name="request">Request instance</param>
    /// <param name="cancellationToken">Cancellation token</param>
    Task<IReadOnlyList<ValidationFailure>> Validate(TRequest request, CancellationToken cancellationToken);
}
