using System.Diagnostics;

namespace AspNetCore.Dispatcher.Diagnostics;

/// <summary>
/// OpenTelemetry-compatible tracing. Subscribe to <see cref="ActivitySourceName"/>, for example
/// <c>tracing.AddSource(DispatcherDiagnostics.ActivitySourceName)</c>. With no listener the cost is a null check.
/// </summary>
public static class DispatcherDiagnostics
{
    /// <summary>The name of the <see cref="System.Diagnostics.ActivitySource"/> the dispatcher emits to.</summary>
    public const string ActivitySourceName = "AspNetCore.Dispatcher";

    /// <summary>The activity source.</summary>
    public static readonly ActivitySource ActivitySource = new ActivitySource(ActivitySourceName);
}
