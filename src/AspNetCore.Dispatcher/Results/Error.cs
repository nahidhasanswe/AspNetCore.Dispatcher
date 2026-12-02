using System;
using System.Collections.Generic;

namespace AspNetCore.Dispatcher.Results;

/// <summary>
/// The category of an <see cref="Error"/>. Hosts map it to a transport status, for example an HTTP status code.
/// </summary>
public enum ErrorType
{
    /// <summary>An unexpected or generic failure.</summary>
    Failure = 0,

    /// <summary>The request failed validation.</summary>
    Validation = 1,

    /// <summary>The requested resource does not exist.</summary>
    NotFound = 2,

    /// <summary>The request conflicts with the current state.</summary>
    Conflict = 3,

    /// <summary>The caller is not authenticated.</summary>
    Unauthorized = 4,

    /// <summary>The caller is authenticated but not allowed.</summary>
    Forbidden = 5
}

/// <summary>
/// Describes why a <see cref="Result"/> failed.
/// </summary>
public sealed class Error : IEquatable<Error>
{
    private static readonly IReadOnlyList<ValidationFailure> NoFailures = new ValidationFailure[0];

    /// <summary>
    /// Creates an error.
    /// </summary>
    /// <param name="code">Stable, machine readable code</param>
    /// <param name="message">Human readable message</param>
    /// <param name="type">Error category</param>
    /// <param name="validationFailures">Per-property failures, for <see cref="ErrorType.Validation"/></param>
    public Error(string code, string message, ErrorType type = ErrorType.Failure, IReadOnlyList<ValidationFailure>? validationFailures = null)
    {
        Code = code ?? throw new ArgumentNullException(nameof(code));
        Message = message ?? throw new ArgumentNullException(nameof(message));
        Type = type;
        ValidationFailures = validationFailures ?? NoFailures;
    }

    /// <summary>Stable, machine readable code.</summary>
    public string Code { get; }

    /// <summary>Human readable message.</summary>
    public string Message { get; }

    /// <summary>Error category.</summary>
    public ErrorType Type { get; }

    /// <summary>Per-property failures; empty unless this is a validation error.</summary>
    public IReadOnlyList<ValidationFailure> ValidationFailures { get; }

    /// <summary>Creates a <see cref="ErrorType.Failure"/> error.</summary>
    public static Error Failure(string code, string message) => new Error(code, message);

    /// <summary>Creates a <see cref="ErrorType.NotFound"/> error.</summary>
    public static Error NotFound(string code, string message) => new Error(code, message, ErrorType.NotFound);

    /// <summary>Creates a <see cref="ErrorType.Conflict"/> error.</summary>
    public static Error Conflict(string code, string message) => new Error(code, message, ErrorType.Conflict);

    /// <summary>Creates a <see cref="ErrorType.Unauthorized"/> error.</summary>
    public static Error Unauthorized(string code, string message) => new Error(code, message, ErrorType.Unauthorized);

    /// <summary>Creates a <see cref="ErrorType.Forbidden"/> error.</summary>
    public static Error Forbidden(string code, string message) => new Error(code, message, ErrorType.Forbidden);

    /// <summary>Creates a <see cref="ErrorType.Validation"/> error.</summary>
    public static Error Validation(IReadOnlyList<ValidationFailure> failures)
        => new Error("validation", "One or more validation errors occurred.", ErrorType.Validation, failures);

    /// <inheritdoc />
    public bool Equals(Error? other)
        => other != null && Code == other.Code && Message == other.Message && Type == other.Type;

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as Error);

    /// <inheritdoc />
    public override int GetHashCode() => (Code, Message, Type).GetHashCode();

    /// <inheritdoc />
    public override string ToString() => $"{Type}: {Code} - {Message}";
}
