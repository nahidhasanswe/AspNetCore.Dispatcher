using System;
using System.Linq;

namespace AspNetCore.Dispatcher.Results;

/// <summary>
/// Non-generic view of a result, so hosts and behaviors can inspect any <see cref="Result"/> or
/// <see cref="Result{TValue}"/> without knowing its value type.
/// </summary>
public interface IResultBase
{
    /// <summary>True when the operation succeeded.</summary>
    bool IsSuccess { get; }

    /// <summary>The failure, or null when the operation succeeded.</summary>
    Error? Error { get; }

    /// <summary>The success value, or null for a failure or a result without a value.</summary>
    object? GetValue();
}

/// <summary>
/// The outcome of an operation that produces no value. Use as <c>IRequest&lt;Result&gt;</c>.
/// </summary>
public sealed class Result : IResultBase
{
    private static readonly Result Ok = new Result(null);

    private Result(Error? error) => Error = error;

    /// <inheritdoc />
    public bool IsSuccess => Error == null;

    /// <inheritdoc />
    public Error? Error { get; }

    /// <summary>A successful result.</summary>
    public static Result Success() => Ok;

    /// <summary>A failed result.</summary>
    public static Result Failure(Error error) => new Result(error ?? throw new ArgumentNullException(nameof(error)));

    /// <summary>A successful result carrying a value.</summary>
    public static Result<TValue> Success<TValue>(TValue value) => Result<TValue>.Success(value);

    /// <summary>A failed result of a value type.</summary>
    public static Result<TValue> Failure<TValue>(Error error) => Result<TValue>.Failure(error);

    /// <inheritdoc />
    public object? GetValue() => null;

    /// <summary>Converts an error into a failed result.</summary>
    public static implicit operator Result(Error error) => Failure(error);
}

/// <summary>
/// The outcome of an operation that produces a <typeparamref name="TValue"/>.
/// </summary>
/// <typeparam name="TValue">Success value type</typeparam>
public sealed class Result<TValue> : IResultBase
{
    private readonly TValue _value;

    private Result(TValue value, Error? error)
    {
        _value = value;
        Error = error;
    }

    /// <inheritdoc />
    public bool IsSuccess => Error == null;

    /// <inheritdoc />
    public Error? Error { get; }

    /// <summary>The success value. Throws when the result is a failure.</summary>
    public TValue Value => IsSuccess
        ? _value
        : throw new InvalidOperationException($"The result is a failure and has no value: {Error}");

    /// <summary>A successful result.</summary>
    public static Result<TValue> Success(TValue value) => new Result<TValue>(value, null);

    /// <summary>A failed result.</summary>
    public static Result<TValue> Failure(Error error)
        => new Result<TValue>(default!, error ?? throw new ArgumentNullException(nameof(error)));

    /// <inheritdoc />
    public object? GetValue() => IsSuccess ? _value : null;

    /// <summary>Runs <paramref name="onSuccess"/> or <paramref name="onFailure"/> depending on the outcome.</summary>
    public TOut Match<TOut>(Func<TValue, TOut> onSuccess, Func<Error, TOut> onFailure)
        => IsSuccess ? onSuccess(_value) : onFailure(Error!);

    /// <summary>Converts a value into a successful result.</summary>
    public static implicit operator Result<TValue>(TValue value) => Success(value);

    /// <summary>Converts an error into a failed result.</summary>
    public static implicit operator Result<TValue>(Error error) => Failure(error);
}

/// <summary>
/// Builds a failed result for a response type that is a <see cref="Result"/> or <see cref="Result{TValue}"/>.
/// </summary>
/// <typeparam name="TResponse">The response type of a request</typeparam>
public static class ResultFailure<TResponse>
{
    private static readonly Func<Error, TResponse>? Factory = Build();

    /// <summary>True when <typeparamref name="TResponse"/> is a result type that can represent a failure.</summary>
    public static bool IsSupported => Factory != null;

    /// <summary>Creates the failed result. Check <see cref="IsSupported"/> first.</summary>
    public static TResponse Create(Error error)
        => Factory != null
            ? Factory(error)
            : throw new InvalidOperationException($"{typeof(TResponse)} is not a Result type.");

    private static Func<Error, TResponse>? Build()
    {
        var type = typeof(TResponse);

        if (type != typeof(Result) && !(type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Result<>)))
        {
            return null;
        }

        var method = type
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .FirstOrDefault(static m => m.Name == "Failure"
                                        && !m.IsGenericMethodDefinition
                                        && m.GetParameters().Length == 1
                                        && m.GetParameters()[0].ParameterType == typeof(Error));

        return (Func<Error, TResponse>?)method?.CreateDelegate(typeof(Func<Error, TResponse>));
    }
}
