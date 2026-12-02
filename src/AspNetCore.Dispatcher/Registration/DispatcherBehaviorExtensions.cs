using AspNetCore.Dispatcher.Behaviors;
using AspNetCore.Dispatcher.Registration;

namespace AspNetCore.Dispatcher;

/// <summary>
/// Registers the behaviors that ship with the dispatcher. A behavior registered first is the outermost
/// one, so call these in the order you want them to wrap the handler.
/// </summary>
public static class DispatcherBehaviorExtensions
{
    /// <summary>Adds <see cref="LoggingBehavior{TRequest, TResponse}"/> to every request.</summary>
    public static DispatcherServiceConfiguration AddLoggingBehavior(this DispatcherServiceConfiguration configuration)
        => configuration.AddOpenBehavior(typeof(LoggingBehavior<,>), new LoggingBehaviorCloser());

    /// <summary>Adds <see cref="ValidationBehavior{TRequest, TResponse}"/> to every request.</summary>
    public static DispatcherServiceConfiguration AddValidationBehavior(this DispatcherServiceConfiguration configuration)
        => configuration.AddOpenBehavior(typeof(ValidationBehavior<,>), new ValidationBehaviorCloser());

    /// <summary>Adds <see cref="TracingBehavior{TRequest, TResponse}"/> to every request.</summary>
    public static DispatcherServiceConfiguration AddTracingBehavior(this DispatcherServiceConfiguration configuration)
        => configuration.AddOpenBehavior(typeof(TracingBehavior<,>), new TracingBehaviorCloser());
}
