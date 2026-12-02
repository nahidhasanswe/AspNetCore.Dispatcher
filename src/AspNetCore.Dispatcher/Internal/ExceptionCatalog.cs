using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher.Pipeline;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.Dispatcher.Internal;

/// <summary>
/// Decides how exception handlers and actions are found. On the JIT the reflection resolver is used: it also finds
/// open generic handlers. Under Native AOT there is no <c>MakeGenericType</c> over a runtime exception type, so the
/// catalog that the generated registration fills with compile-time typed entries is used instead.
/// </summary>
internal static class ExceptionResolution
{
    /// <summary>Lets tests run the catalog path on the JIT. Null means "decide from the runtime".</summary>
    internal static bool? ForceCatalog;

    public static bool UseCatalog
    {
        get
        {
            if (ForceCatalog.HasValue)
            {
                return ForceCatalog.Value;
            }
#if NET
            return !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;
#else
            return false;
#endif
        }
    }
}

internal readonly struct CatalogCandidate<TCall>
{
    public CatalogCandidate(object instance, TCall call, int distance)
    {
        Instance = instance;
        Call = call;
        Distance = distance;
    }

    public object Instance { get; }

    public TCall Call { get; }

    public int Distance { get; }
}

internal static class CatalogOrdering
{
    /// <summary>
    /// Entries nearest the thrown exception first, each implementation once (its closest declared exception
    /// wins), then within one distance the handler nearest the request. The same rules as the reflection resolver.
    /// </summary>
    public static List<TCall> Order<TCall, TEntry>(
        IReadOnlyList<TEntry> entries,
        Type thrownType,
        object request,
        Func<TEntry, Type> exceptionType,
        Func<TEntry, IEnumerable<(object Instance, TCall Call)>> resolve)
    {
        var applicable = entries
            .Where(entry => exceptionType(entry).IsAssignableFrom(thrownType))
            .Select(entry => (Entry: entry, Distance: Distance(thrownType, exceptionType(entry))))
            .OrderBy(static pair => pair.Distance)
            .ToList();

        var seen = new HashSet<Type>();
        var candidates = new List<CatalogCandidate<TCall>>();

        foreach (var (entry, distance) in applicable)
        {
            foreach (var (instance, call) in resolve(entry))
            {
                if (seen.Add(instance.GetType()))
                {
                    candidates.Add(new CatalogCandidate<TCall>(instance, call, distance));
                }
            }
        }

        var ordered = new List<TCall>();

        foreach (var group in candidates.GroupBy(static c => c.Distance).OrderBy(static g => g.Key))
        {
            var members = group.ToList();
            var prioritized = HandlersOrderer.Prioritize(members.Select(static m => m.Instance).ToList(), request);

            foreach (var instance in prioritized)
            {
                ordered.Add(members.First(m => ReferenceEquals(m.Instance, instance)).Call);
            }
        }

        return ordered;
    }

    private static int Distance(Type thrownType, Type declaredType)
    {
        var distance = 0;

        for (Type? current = thrownType; current != null; current = current.BaseType)
        {
            if (current == declaredType)
            {
                return distance;
            }

            distance++;
        }

        return int.MaxValue;
    }
}

// --- exception handlers: one entry per (request, response, exception) the generated code registered ---

internal delegate Task ExceptionHandlerCall<TRequest, TResponse>(TRequest request, Exception exception, RequestExceptionHandlerState<TResponse> state, CancellationToken cancellationToken);

internal abstract class ExceptionHandlerEntry<TRequest, TResponse>
    where TRequest : notnull
{
    public abstract Type ExceptionType { get; }

    public abstract IEnumerable<(object Instance, ExceptionHandlerCall<TRequest, TResponse> Call)> Resolve(IServiceProvider serviceProvider);
}

internal sealed class ExceptionHandlerEntryImpl<TRequest, TResponse, TException> : ExceptionHandlerEntry<TRequest, TResponse>
    where TRequest : notnull
    where TException : Exception
{
    public override Type ExceptionType => typeof(TException);

    public override IEnumerable<(object Instance, ExceptionHandlerCall<TRequest, TResponse> Call)> Resolve(IServiceProvider serviceProvider)
    {
        foreach (var handler in serviceProvider.GetServices<IRequestExceptionHandler<TRequest, TResponse, TException>>())
        {
            var captured = handler;

            yield return (captured, (request, exception, state, cancellationToken) => captured.Handle(request, (TException)exception, state, cancellationToken));
        }
    }
}

internal static class ExceptionHandlerCatalog<TRequest, TResponse>
    where TRequest : notnull
{
    private static readonly object Gate = new object();

    private static ExceptionHandlerEntry<TRequest, TResponse>[] _entries = new ExceptionHandlerEntry<TRequest, TResponse>[0];

    public static IReadOnlyList<ExceptionHandlerEntry<TRequest, TResponse>> Entries => _entries;

    public static void Add(ExceptionHandlerEntry<TRequest, TResponse> entry)
    {
        lock (Gate)
        {
            if (_entries.Any(existing => existing.ExceptionType == entry.ExceptionType))
            {
                return;
            }

            _entries = _entries.Concat(new[] { entry }).ToArray();
        }
    }

    public static List<ExceptionHandlerCall<TRequest, TResponse>> Resolve(IServiceProvider serviceProvider, Exception exception, TRequest request)
        => CatalogOrdering.Order(
            Entries,
            exception.GetType(),
            request,
            static entry => entry.ExceptionType,
            entry => entry.Resolve(serviceProvider));
}

// --- exception actions: one entry per (request, exception) ---

internal delegate Task ExceptionActionCall<TRequest>(TRequest request, Exception exception, CancellationToken cancellationToken);

internal abstract class ExceptionActionEntry<TRequest>
    where TRequest : notnull
{
    public abstract Type ExceptionType { get; }

    public abstract IEnumerable<(object Instance, ExceptionActionCall<TRequest> Call)> Resolve(IServiceProvider serviceProvider);
}

internal sealed class ExceptionActionEntryImpl<TRequest, TException> : ExceptionActionEntry<TRequest>
    where TRequest : notnull
    where TException : Exception
{
    public override Type ExceptionType => typeof(TException);

    public override IEnumerable<(object Instance, ExceptionActionCall<TRequest> Call)> Resolve(IServiceProvider serviceProvider)
    {
        foreach (var action in serviceProvider.GetServices<IRequestExceptionAction<TRequest, TException>>())
        {
            var captured = action;

            yield return (captured, (request, exception, cancellationToken) => captured.Execute(request, (TException)exception, cancellationToken));
        }
    }
}

internal static class ExceptionActionCatalog<TRequest>
    where TRequest : notnull
{
    private static readonly object Gate = new object();

    private static ExceptionActionEntry<TRequest>[] _entries = new ExceptionActionEntry<TRequest>[0];

    public static IReadOnlyList<ExceptionActionEntry<TRequest>> Entries => _entries;

    public static void Add(ExceptionActionEntry<TRequest> entry)
    {
        lock (Gate)
        {
            if (_entries.Any(existing => existing.ExceptionType == entry.ExceptionType))
            {
                return;
            }

            _entries = _entries.Concat(new[] { entry }).ToArray();
        }
    }

    public static List<ExceptionActionCall<TRequest>> Resolve(IServiceProvider serviceProvider, Exception exception, TRequest request)
        => CatalogOrdering.Order(
            Entries,
            exception.GetType(),
            request,
            static entry => entry.ExceptionType,
            entry => entry.Resolve(serviceProvider));
}
