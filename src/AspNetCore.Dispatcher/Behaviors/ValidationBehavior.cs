using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher.Results;

namespace AspNetCore.Dispatcher.Behaviors;

/// <summary>
/// Runs every <see cref="IRequestValidator{TRequest}"/> before the handler. On failure it returns a
/// failed <see cref="Result"/> when the response type is one, and otherwise throws <see cref="ValidationException"/>.
/// </summary>
/// <typeparam name="TRequest">Request type</typeparam>
/// <typeparam name="TResponse">Response type</typeparam>
public class ValidationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly IEnumerable<IRequestValidator<TRequest>> _validators;

    /// <summary>
    /// Creates the behavior.
    /// </summary>
    public ValidationBehavior(IEnumerable<IRequestValidator<TRequest>> validators) => _validators = validators;

    /// <inheritdoc />
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var failures = new List<ValidationFailure>();

        foreach (var validator in _validators)
        {
            failures.AddRange(await validator.Validate(request, cancellationToken).ConfigureAwait(false));
        }

        if (failures.Count == 0)
        {
            return await next(cancellationToken).ConfigureAwait(false);
        }

        if (ResultFailure<TResponse>.IsSupported)
        {
            return ResultFailure<TResponse>.Create(Error.Validation(failures.ToArray()));
        }

        throw new ValidationException(failures.ToArray());
    }
}
