using AspNetCore.Dispatcher.Behaviors;
using AspNetCore.Dispatcher.Pipeline;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.Dispatcher.Registration;

// One closer per built-in behavior. Each names its closed generic type at compile time, so Native AOT
// compiles the instantiation for every request the generated registration visits.

internal sealed class ExceptionActionBehaviorCloser : IBehaviorCloser
{
    public void Close<TRequest, TResponse>(IServiceCollection services, ServiceLifetime lifetime)
        where TRequest : notnull
        => services.AddPipelineBehavior<TRequest, TResponse, RequestExceptionActionProcessorBehavior<TRequest, TResponse>>(lifetime);
}

internal sealed class ExceptionHandlerBehaviorCloser : IBehaviorCloser
{
    public void Close<TRequest, TResponse>(IServiceCollection services, ServiceLifetime lifetime)
        where TRequest : notnull
        => services.AddPipelineBehavior<TRequest, TResponse, RequestExceptionProcessorBehavior<TRequest, TResponse>>(lifetime);
}

internal sealed class PreProcessorBehaviorCloser : IBehaviorCloser
{
    public void Close<TRequest, TResponse>(IServiceCollection services, ServiceLifetime lifetime)
        where TRequest : notnull
        => services.AddPipelineBehavior<TRequest, TResponse, RequestPreProcessorBehavior<TRequest, TResponse>>(lifetime);
}

internal sealed class PostProcessorBehaviorCloser : IBehaviorCloser
{
    public void Close<TRequest, TResponse>(IServiceCollection services, ServiceLifetime lifetime)
        where TRequest : notnull
        => services.AddPipelineBehavior<TRequest, TResponse, RequestPostProcessorBehavior<TRequest, TResponse>>(lifetime);
}

internal sealed class LoggingBehaviorCloser : IBehaviorCloser
{
    public void Close<TRequest, TResponse>(IServiceCollection services, ServiceLifetime lifetime)
        where TRequest : notnull
        => services.AddPipelineBehavior<TRequest, TResponse, LoggingBehavior<TRequest, TResponse>>(lifetime);
}

internal sealed class ValidationBehaviorCloser : IBehaviorCloser
{
    public void Close<TRequest, TResponse>(IServiceCollection services, ServiceLifetime lifetime)
        where TRequest : notnull
        => services.AddPipelineBehavior<TRequest, TResponse, ValidationBehavior<TRequest, TResponse>>(lifetime);
}

internal sealed class TracingBehaviorCloser : IBehaviorCloser
{
    public void Close<TRequest, TResponse>(IServiceCollection services, ServiceLifetime lifetime)
        where TRequest : notnull
        => services.AddPipelineBehavior<TRequest, TResponse, TracingBehavior<TRequest, TResponse>>(lifetime);
}
