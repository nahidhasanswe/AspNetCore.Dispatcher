using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AspNetCore.Dispatcher;

/// <summary>
/// The ordered list of pipeline behaviors that the generated registration closes for each request. Built by
/// <c>AddDispatcherCore</c>; the order is the pipeline order, outermost first, exactly as with
/// <c>AddDispatcher</c>. Infrastructure, not intended to be used directly.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class DispatcherBehaviorPlan
{
    private readonly List<PlanEntry> _entries;

    internal DispatcherBehaviorPlan(List<PlanEntry> entries, ServiceLifetime lifetime, bool processorsEnabled)
    {
        _entries = entries;
        Lifetime = lifetime;
        ProcessorsEnabled = processorsEnabled;
    }

    /// <summary>The lifetime configured for <c>AddDispatcherCore</c>, used for generated handlers unless one is passed.</summary>
    public ServiceLifetime Lifetime { get; }

    /// <summary>Whether scanned or generated pre and post processors are registered (<c>AutoRegisterRequestProcessors</c>).</summary>
    public bool ProcessorsEnabled { get; }

    internal void Apply<TRequest, TResponse>(IServiceCollection services)
        where TRequest : notnull
    {
        foreach (var entry in _entries)
        {
            entry.Apply<TRequest, TResponse>(services);
        }
    }

    internal abstract class PlanEntry
    {
        public abstract void Apply<TRequest, TResponse>(IServiceCollection services)
            where TRequest : notnull;
    }

    /// <summary>A behavior that closes itself: the Native AOT friendly path.</summary>
    internal sealed class CloserEntry : PlanEntry
    {
        private readonly IBehaviorCloser _closer;
        private readonly ServiceLifetime _lifetime;

        public CloserEntry(IBehaviorCloser closer, ServiceLifetime lifetime)
        {
            _closer = closer;
            _lifetime = lifetime;
        }

        public override void Apply<TRequest, TResponse>(IServiceCollection services) => _closer.Close<TRequest, TResponse>(services, _lifetime);
    }

    /// <summary>A behavior registered for one specific request and response.</summary>
    internal sealed class ClosedEntry : PlanEntry
    {
        private readonly ServiceDescriptor _descriptor;

        public ClosedEntry(ServiceDescriptor descriptor) => _descriptor = descriptor;

        public override void Apply<TRequest, TResponse>(IServiceCollection services)
        {
            if (_descriptor.ServiceType == typeof(IPipelineBehavior<TRequest, TResponse>))
            {
                services.TryAddEnumerable(_descriptor);
            }
        }
    }

    /// <summary>
    /// An open generic behavior with no closer. It is closed here with reflection, which the JIT allows and
    /// Native AOT does not, so under AOT it fails with a message that says what to do.
    /// </summary>
    internal sealed class OpenEntry : PlanEntry
    {
        private const string Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported: under Native AOT this throws before closing anything. On the JIT the behavior type is not trimmed.";

        private readonly ServiceDescriptor _descriptor;

        public OpenEntry(ServiceDescriptor descriptor) => _descriptor = descriptor;

        [UnconditionalSuppressMessage("AOT", "IL3050", Justification = Justification)]
        [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = Justification)]
        [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = Justification)]
        public override void Apply<TRequest, TResponse>(IServiceCollection services)
        {
#if NET
            if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
            {
                throw new InvalidOperationException(
                    $"The open generic behavior '{_descriptor.ImplementationType}' cannot be closed at runtime under Native AOT. " +
                    "Register it with AddOpenBehavior(type, closer), where the closer is an IBehaviorCloser, so it is closed per request at compile time.");
            }
#endif
            Type closed;

            try
            {
                closed = _descriptor.ImplementationType!.MakeGenericType(typeof(TRequest), typeof(TResponse));
            }
            catch (ArgumentException)
            {
                // The request or response does not satisfy the behavior's generic constraints: it does not apply.
                return;
            }

            services.TryAddEnumerable(new ServiceDescriptor(typeof(IPipelineBehavior<TRequest, TResponse>), closed, _descriptor.Lifetime));
        }
    }
}
