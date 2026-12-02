using System;
using System.Collections.Generic;
using AspNetCore.Dispatcher.Results;

namespace AspNetCore.Dispatcher.Behaviors;

/// <summary>
/// Thrown by <see cref="ValidationBehavior{TRequest, TResponse}"/> when a request that does not
/// return a <see cref="Result"/> fails validation.
/// </summary>
public sealed class ValidationException : Exception
{
    /// <summary>
    /// Creates the exception.
    /// </summary>
    /// <param name="failures">The validation problems</param>
    public ValidationException(IReadOnlyList<ValidationFailure> failures)
        : base("One or more validation errors occurred.")
        => Failures = failures;

    /// <summary>The validation problems.</summary>
    public IReadOnlyList<ValidationFailure> Failures { get; }
}
