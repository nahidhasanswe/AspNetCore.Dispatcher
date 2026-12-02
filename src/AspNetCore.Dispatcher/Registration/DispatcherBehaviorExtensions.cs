using AspNetCore.Dispatcher.Behaviors;

namespace AspNetCore.Dispatcher;

/// <summary>
/// Registers the behaviors that ship with the dispatcher. A behavior registered first is the outermost
/// one, so call these in the order you want them to wrap the handler.
/// </summary>
public static class DispatcherBehaviorExtensions
{
    /// <summary>Adds <see cref="LoggingBehavior{TRequest, TResponse}"/> to every request.</summary>
    public static DispatcherServiceConfiguration AddLoggingBehavior(this DispatcherServiceConfiguration configuration)
        => configuration.AddOpenBehavior(typeof(LoggingBehavior<,>));

    /// <summary>Adds <see cref="ValidationBehavior{TRequest, TResponse}"/> to every request.</summary>
    public static DispatcherServiceConfiguration AddValidationBehavior(this DispatcherServiceConfiguration configuration)
        => configuration.AddOpenBehavior(typeof(ValidationBehavior<,>));

    /// <summary>Adds <see cref="TracingBehavior{TRequest, TResponse}"/> to every request.</summary>
    public static DispatcherServiceConfiguration AddTracingBehavior(this DispatcherServiceConfiguration configuration)
        => configuration.AddOpenBehavior(typeof(TracingBehavior<,>));
}
