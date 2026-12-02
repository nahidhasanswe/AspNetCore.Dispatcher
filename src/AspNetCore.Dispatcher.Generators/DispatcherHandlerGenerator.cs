using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace AspNetCore.Dispatcher.Generators;

/// <summary>
/// Emits <c>Add{Assembly}DispatcherHandlers</c>, registering every handler declared in the compilation.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class DispatcherHandlerGenerator : IIncrementalGenerator
{
    private const string RequestHandler2 = "AspNetCore.Dispatcher.IRequestHandler`2";
    private const string RequestHandler1 = "AspNetCore.Dispatcher.IRequestHandler`1";
    private const string StreamHandler = "AspNetCore.Dispatcher.IStreamRequestHandler`2";
    private const string NotificationHandler = "AspNetCore.Dispatcher.INotificationHandler`1";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var handlers = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax { BaseList: not null },
                static (syntaxContext, cancellationToken) => Analyze(syntaxContext, cancellationToken))
            .Where(static model => model != null)
            .Select(static (model, _) => model!)
            .Collect();

        var assemblyName = context.CompilationProvider.Select(static (compilation, _) => compilation.AssemblyName ?? "Assembly");

        context.RegisterSourceOutput(
            handlers.Combine(assemblyName),
            static (productionContext, pair) => Emit(productionContext, pair.Left, pair.Right));
    }

    private static HandlerModel? Analyze(GeneratorSyntaxContext context, System.Threading.CancellationToken cancellationToken)
    {
        if (context.SemanticModel.GetDeclaredSymbol((ClassDeclarationSyntax)context.Node, cancellationToken) is not INamedTypeSymbol type)
        {
            return null;
        }

        if (type.IsAbstract || type.IsStatic || IsGeneric(type))
        {
            return null;
        }

        var compilation = context.SemanticModel.Compilation;

        var requestHandler2 = compilation.GetTypeByMetadataName(RequestHandler2);
        var requestHandler1 = compilation.GetTypeByMetadataName(RequestHandler1);
        var streamHandler = compilation.GetTypeByMetadataName(StreamHandler);
        var notificationHandler = compilation.GetTypeByMetadataName(NotificationHandler);

        // The compilation does not reference the dispatcher, so there is nothing to register.
        if (requestHandler2 == null || requestHandler1 == null || streamHandler == null || notificationHandler == null)
        {
            return null;
        }

        if (!IsAccessible(compilation, type))
        {
            return null;
        }

        var implementation = Display(type);
        var code = new StringBuilder();

        foreach (var contract in type.AllInterfaces)
        {
            var definition = contract.OriginalDefinition;

            if (!contract.TypeArguments.All(argument => IsAccessible(compilation, argument)))
            {
                continue;
            }

            if (SymbolEqualityComparer.Default.Equals(definition, requestHandler2))
            {
                var request = Display(contract.TypeArguments[0]);
                var response = Display(contract.TypeArguments[1]);

                code.AppendLine($"            services.TryAdd(new ServiceDescriptor(typeof(global::AspNetCore.Dispatcher.IRequestHandler<{request}, {response}>), typeof({implementation}), lifetime));");
                code.AppendLine($"            global::AspNetCore.Dispatcher.DispatcherGeneratedRegistry.AddRequest<{request}, {response}>();");
            }
            else if (SymbolEqualityComparer.Default.Equals(definition, requestHandler1))
            {
                var request = Display(contract.TypeArguments[0]);

                code.AppendLine($"            services.TryAdd(new ServiceDescriptor(typeof(global::AspNetCore.Dispatcher.IRequestHandler<{request}>), typeof({implementation}), lifetime));");
                code.AppendLine($"            services.TryAdd(new ServiceDescriptor(typeof(global::AspNetCore.Dispatcher.IRequestHandler<{request}, global::AspNetCore.Dispatcher.Unit>), typeof(global::AspNetCore.Dispatcher.Internal.VoidRequestHandlerAdapter<{request}>), lifetime));");
                code.AppendLine($"            global::AspNetCore.Dispatcher.DispatcherGeneratedRegistry.AddRequest<{request}, global::AspNetCore.Dispatcher.Unit>();");
            }
            else if (SymbolEqualityComparer.Default.Equals(definition, streamHandler))
            {
                var request = Display(contract.TypeArguments[0]);
                var response = Display(contract.TypeArguments[1]);

                code.AppendLine($"            services.TryAdd(new ServiceDescriptor(typeof(global::AspNetCore.Dispatcher.IStreamRequestHandler<{request}, {response}>), typeof({implementation}), lifetime));");
                code.AppendLine($"            global::AspNetCore.Dispatcher.DispatcherGeneratedRegistry.AddStream<{request}, {response}>();");
            }
            else if (SymbolEqualityComparer.Default.Equals(definition, notificationHandler))
            {
                var notification = Display(contract.TypeArguments[0]);

                code.AppendLine($"            services.TryAddEnumerable(new ServiceDescriptor(typeof(global::AspNetCore.Dispatcher.INotificationHandler<{notification}>), typeof({implementation}), lifetime));");
                code.AppendLine($"            global::AspNetCore.Dispatcher.DispatcherGeneratedRegistry.AddNotification<{notification}>();");
            }
        }

        return code.Length == 0 ? null : new HandlerModel(implementation, code.ToString());
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<HandlerModel> handlers, string assemblyName)
    {
        var identifier = ToIdentifier(assemblyName);

        var builder = new StringBuilder();
        builder.AppendLine("// <auto-generated/>");
        builder.AppendLine("#nullable enable");
        builder.AppendLine("using Microsoft.Extensions.DependencyInjection.Extensions;");
        builder.AppendLine();
        builder.AppendLine("namespace Microsoft.Extensions.DependencyInjection");
        builder.AppendLine("{");
        builder.AppendLine($"    /// <summary>Registers the dispatcher handlers declared in assembly <c>{assemblyName}</c>.</summary>");
        builder.AppendLine($"    public static class {identifier}DispatcherRegistration");
        builder.AppendLine("    {");
        builder.AppendLine($"        /// <summary>Registers every request, notification and stream handler of <c>{assemblyName}</c> without scanning.</summary>");
        builder.AppendLine($"        public static IServiceCollection Add{identifier}DispatcherHandlers(this IServiceCollection services, ServiceLifetime lifetime = ServiceLifetime.Transient)");
        builder.AppendLine("        {");

        // Distinct by implementation, then ordered, so the output is stable between builds.
        foreach (var handler in handlers.GroupBy(static h => h.Implementation).Select(static g => g.First()).OrderBy(static h => h.Implementation, StringComparer.Ordinal))
        {
            builder.Append(handler.Code);
        }

        builder.AppendLine("            return services;");
        builder.AppendLine("        }");
        builder.AppendLine("    }");
        builder.AppendLine("}");

        context.AddSource("DispatcherHandlers.g.cs", SourceText.From(builder.ToString(), Encoding.UTF8));
    }

    private static bool IsGeneric(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current != null; current = current.ContainingType)
        {
            if (current.IsGenericType)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The generated code lives in the compiling assembly, so it can name only what that assembly can see.
    /// </summary>
    private static bool IsAccessible(Compilation compilation, ITypeSymbol type)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                return IsAccessible(compilation, array.ElementType);
            case ITypeParameterSymbol:
                return false;
            case INamedTypeSymbol named:
                return compilation.IsSymbolAccessibleWithin(named, compilation.Assembly)
                       && named.TypeArguments.All(argument => IsAccessible(compilation, argument));
            default:
                return false;
        }
    }

    private static string Display(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static string ToIdentifier(string assemblyName)
    {
        var builder = new StringBuilder();

        foreach (var character in assemblyName)
        {
            if (char.IsLetterOrDigit(character) || character == '_')
            {
                builder.Append(character);
            }
        }

        if (builder.Length == 0 || char.IsDigit(builder[0]))
        {
            builder.Insert(0, '_');
        }

        return builder.ToString();
    }

    private sealed class HandlerModel : IEquatable<HandlerModel>
    {
        public HandlerModel(string implementation, string code)
        {
            Implementation = implementation;
            Code = code;
        }

        public string Implementation { get; }

        public string Code { get; }

        public bool Equals(HandlerModel? other) => other != null && Implementation == other.Implementation && Code == other.Code;

        public override bool Equals(object? obj) => Equals(obj as HandlerModel);

        public override int GetHashCode() => (Implementation, Code).GetHashCode();
    }
}
