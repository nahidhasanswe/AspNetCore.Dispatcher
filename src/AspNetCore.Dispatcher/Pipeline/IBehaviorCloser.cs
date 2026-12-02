using System.Diagnostics.CodeAnalysis;
using AspNetCore.Dispatcher.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AspNetCore.Dispatcher;

/// <summary>
/// Registers one open generic pipeline behavior for a specific request and response, with the types known at
/// compile time. The generated registration calls it once per request, so the container never has to close
/// the open generic at runtime, which Native AOT cannot do when the response is a value type
/// (<c>int</c>, <c>Guid</c>, <see cref="Unit"/> for void requests).
/// </summary>
/// <example>
/// <code>
/// public sealed class TimingCloser : IBehaviorCloser
/// {
///     public void Close&lt;TRequest, TResponse&gt;(IServiceCollection services, ServiceLifetime lifetime) where TRequest : notnull
///         =&gt; services.AddPipelineBehavior&lt;TRequest, TResponse, TimingBehavior&lt;TRequest, TResponse&gt;&gt;(lifetime);
/// }
///
/// configuration.AddOpenBehavior(typeof(TimingBehavior&lt;,&gt;), new TimingCloser());
/// </code>
/// </example>
public interface IBehaviorCloser
{
    /// <summary>
    /// Registers the behavior as <see cref="IPipelineBehavior{TRequest, TResponse}"/> for this request and response.
    /// </summary>
    /// <param name="services">The service collection</param>
    /// <param name="lifetime">The lifetime the behavior was configured with</param>
    void Close<TRequest, TResponse>(IServiceCollection services, ServiceLifetime lifetime)
        where TRequest : notnull;
}

/// <summary>
/// Helpers for writing an <see cref="IBehaviorCloser"/>.
/// </summary>
public static class PipelineBehaviorServiceCollectionExtensions
{
    /// <summary>
    /// Registers <typeparamref name="TBehavior"/> as the pipeline behavior for one request and response.
    /// </summary>
    public static IServiceCollection AddPipelineBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Transient)
        where TRequest : notnull
        where TBehavior : class, IPipelineBehavior<TRequest, TResponse>
    {
        services.TryAddEnumerable(new ServiceDescriptor(typeof(IPipelineBehavior<TRequest, TResponse>), typeof(TBehavior), lifetime));
        return services;
    }
}
