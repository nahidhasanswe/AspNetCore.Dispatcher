using System;

namespace AspNetCore.Dispatcher.Results;

/// <summary>
/// A single validation problem.
/// </summary>
public sealed class ValidationFailure
{
    /// <summary>
    /// Creates a validation failure.
    /// </summary>
    /// <param name="propertyName">The property that failed, or an empty string for the request as a whole</param>
    /// <param name="message">What is wrong</param>
    public ValidationFailure(string propertyName, string message)
    {
        PropertyName = propertyName ?? string.Empty;
        Message = message ?? throw new ArgumentNullException(nameof(message));
    }

    /// <summary>The property that failed.</summary>
    public string PropertyName { get; }

    /// <summary>What is wrong.</summary>
    public string Message { get; }
}
