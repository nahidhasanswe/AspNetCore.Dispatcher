using System;
using System.Collections.Generic;
using AspNetCore.Dispatcher.Pipeline;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AspNetCore.Dispatcher.Registration;

/// <summary>
/// Registers the dispatcher, the publisher and the built-in pipeline behaviors. Does no reflection over
/// assemblies, so it is safe under trimming and Native AOT.
/// </summary>
internal static class CoreRegistrar
{
    /// <summary>The services <c>AddDispatcher</c> registers: open generic behaviors, closed by the container on demand.</summary>
    public static void AddRequiredServices(IServiceCollection services, DispatcherServiceConfiguration configuration)
    {
        AddDispatcherAndPublisher(services, configuration);

        // Order matters: the first registered behavior is the outermost one in the pipeline.
        services.TryAddEnumerable(new ServiceDescriptor(typeof(IPipelineBehavior<,>), typeof(RequestExceptionActionProcessorBehavior<,>), ServiceLifetime.Transient));
        services.TryAddEnumerable(new ServiceDescriptor(typeof(IPipelineBehavior<,>), typeof(RequestExceptionProcessorBehavior<,>), ServiceLifetime.Transient));

        if (ProcessorsEnabled(configuration.RequestPreProcessorsToRegister, configuration))
        {
            services.TryAddEnumerable(new ServiceDescriptor(typeof(IPipelineBehavior<,>), typeof(RequestPreProcessorBehavior<,>), ServiceLifetime.Transient));
        }

        if (ProcessorsEnabled(configuration.RequestPostProcessorsToRegister, configuration))
        {
            services.TryAddEnumerable(new ServiceDescriptor(typeof(IPipelineBehavior<,>), typeof(RequestPostProcessorBehavior<,>), ServiceLifetime.Transient));
        }

        foreach (var descriptor in configuration.BehaviorsToRegister)
        {
            services.TryAddEnumerable(descriptor);
        }

        AddSharedDescriptors(services, configuration);
    }

    /// <summary>
    /// The services <c>AddDispatcherCore</c> registers. Pipeline behaviors are not registered here: they are
    /// closed per request by the generated registration, from the plan registered below.
    /// </summary>
    public static void AddCoreServices(IServiceCollection services, DispatcherServiceConfiguration configuration)
    {
        AddDispatcherAndPublisher(services, configuration);
        AddSharedDescriptors(services, configuration);
        services.TryAddSingleton(CreatePlan(configuration));
    }

    private static DispatcherBehaviorPlan CreatePlan(DispatcherServiceConfiguration configuration)
    {
        var entries = new List<DispatcherBehaviorPlan.PlanEntry>
        {
            new DispatcherBehaviorPlan.CloserEntry(new ExceptionActionBehaviorCloser(), ServiceLifetime.Transient),
            new DispatcherBehaviorPlan.CloserEntry(new ExceptionHandlerBehaviorCloser(), ServiceLifetime.Transient),
        };

        if (ProcessorsEnabled(configuration.RequestPreProcessorsToRegister, configuration))
        {
            entries.Add(new DispatcherBehaviorPlan.CloserEntry(new PreProcessorBehaviorCloser(), ServiceLifetime.Transient));
        }

        if (ProcessorsEnabled(configuration.RequestPostProcessorsToRegister, configuration))
        {
            entries.Add(new DispatcherBehaviorPlan.CloserEntry(new PostProcessorBehaviorCloser(), ServiceLifetime.Transient));
        }

        foreach (var descriptor in configuration.BehaviorsToRegister)
        {
            if (configuration.TryGetBehaviorCloser(descriptor, out var closer) && closer != null)
            {
                entries.Add(new DispatcherBehaviorPlan.CloserEntry(closer, descriptor.Lifetime));
            }
            else if (descriptor.ServiceType.IsGenericTypeDefinition)
            {
                entries.Add(new DispatcherBehaviorPlan.OpenEntry(descriptor));
            }
            else
            {
                entries.Add(new DispatcherBehaviorPlan.ClosedEntry(descriptor));
            }
        }

        return new DispatcherBehaviorPlan(entries, configuration.Lifetime, configuration.AutoRegisterRequestProcessors);
    }

    private static bool ProcessorsEnabled(List<ServiceDescriptor> processors, DispatcherServiceConfiguration configuration)
        => processors.Count > 0 || configuration.AutoRegisterRequestProcessors;

    private static void AddDispatcherAndPublisher(IServiceCollection services, DispatcherServiceConfiguration configuration)
    {
        services.TryAdd(new ServiceDescriptor(typeof(IDispatcher), configuration.DispatcherImplementationType, configuration.Lifetime));
        services.TryAdd(new ServiceDescriptor(typeof(ISender), static sp => sp.GetRequiredService<IDispatcher>(), configuration.Lifetime));
        services.TryAdd(new ServiceDescriptor(typeof(IPublisher), static sp => sp.GetRequiredService<IDispatcher>(), configuration.Lifetime));

        var notificationPublisherDescriptor = configuration.NotificationPublisherType != null
            ? new ServiceDescriptor(typeof(INotificationPublisher), configuration.NotificationPublisherType, configuration.Lifetime)
            : new ServiceDescriptor(typeof(INotificationPublisher), configuration.NotificationPublisher);

        services.TryAdd(notificationPublisherDescriptor);
    }

    private static void AddSharedDescriptors(IServiceCollection services, DispatcherServiceConfiguration configuration)
    {
        foreach (var descriptor in configuration.StreamBehaviorsToRegister)
        {
            services.TryAddEnumerable(descriptor);
        }

        foreach (var descriptor in configuration.RequestPreProcessorsToRegister)
        {
            services.TryAddEnumerable(descriptor);
        }

        foreach (var descriptor in configuration.RequestPostProcessorsToRegister)
        {
            services.TryAddEnumerable(descriptor);
        }
    }
}
