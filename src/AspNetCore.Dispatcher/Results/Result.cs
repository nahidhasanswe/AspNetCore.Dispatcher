using System;
using System.Diagnostics.CodeAnalysis;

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

    static Result() => ResultFailure<Result<TValue>>.Factory = static error => Failure(error);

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
/// Reflection-free, so it works under trimming and Native AOT.
/// </summary>
/// <typeparam name="TResponse">The response type of a request</typeparam>
public static class ResultFailure<TResponse>
{
    private static Func<Error, TResponse>? _factory;

    // Written by the static constructor of Result<TValue>, which knows how to build its own failure. There is no
    // static constructor here: the two types would initialize each other, and concurrent first use could see one half done.
    internal static Func<Error, TResponse>? Factory
    {
        get => _factory ?? Load();
        set => _factory = value;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2059", Justification = "Result<TValue> is always instantiated by the handler that returns it, so its static constructor is preserved; for other types the call is a no-op.")]
    private static Func<Error, TResponse>? Load()
    {
        if (typeof(TResponse) == typeof(Result))
        {
            _factory = static error => (TResponse)(object)Result.Failure(error);
        }
        else
        {
            // For Result<T> this runs (or waits for) its static constructor, which fills the factory. For any other type it does nothing.
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(TResponse).TypeHandle);
        }

        return _factory;
    }

    /// <summary>True when <typeparamref name="TResponse"/> is a result type that can represent a failure.</summary>
    public static bool IsSupported => Factory != null;

    /// <summary>Creates the failed result. Check <see cref="IsSupported"/> first.</summary>
    public static TResponse Create(Error error)
        => Factory != null
            ? Factory(error)
            : throw new InvalidOperationException($"{typeof(TResponse)} is not a Result type.");
}
