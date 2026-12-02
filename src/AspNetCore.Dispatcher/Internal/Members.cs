using System.Diagnostics.CodeAnalysis;

namespace AspNetCore.Dispatcher.Internal;

/// <summary>
/// The members the trimmer must keep on a type that is registered with the container: its constructors,
/// so it can be created, and its interfaces, so the registration can be validated.
/// </summary>
internal static class Members
{
    public const DynamicallyAccessedMemberTypes Handler = DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces;
}
