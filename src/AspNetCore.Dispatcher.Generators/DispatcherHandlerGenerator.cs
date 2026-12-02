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
/// Emits <c>Add{Assembly}DispatcherHandlers</c>, registering every handler, validator, exception handler,
/// exception action and request processor declared in the compilation.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class DispatcherHandlerGenerator : IIncrementalGenerator
{
    private const string Category = "AspNetCore.Dispatcher";

    internal static readonly DiagnosticDescriptor DuplicateHandler = new DiagnosticDescriptor(
        "DISP001",
        "More than one handler for a request",
        "Multiple handlers handle '{0}': {1}. Only '{2}' is registered.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor NotAccessible = new DiagnosticDescriptor(
        "DISP002",
        "Handler is not accessible to the generated registration",
        "'{0}' is not accessible from the generated registration, so it is not registered. Make it public or internal, or register it yourself.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor UnsupportedGeneric = new DiagnosticDescriptor(
        "DISP003",
        "Generic handler is not generated",
        "'{0}' is a generic handler the generator cannot register. Register its assembly with AddDispatcher, or register it yourself.",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor OpenExceptionHandler = new DiagnosticDescriptor(
        "DISP004",
        "Open generic exception handler does not run under Native AOT",
        "'{0}' is an open generic exception handler or action. It is registered, and works on the JIT, but Native AOT cannot match it to a thrown exception, so it will not run there. Declare it for specific request and exception types instead.",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    // Scanning registers processors only when AutoRegisterRequestProcessors is on; so does the generated code.
    private const string ProcessorGuard = "            if (global::AspNetCore.Dispatcher.DispatcherGeneratedRegistry.ProcessorsEnabled(plan))";

    private static readonly ContractSpec[] Specs =
    {
        new ContractSpec("AspNetCore.Dispatcher.IRequestHandler`2", Kind.Request, unique: true, wrapper: true, openAllowed: false),
        new ContractSpec("AspNetCore.Dispatcher.IRequestHandler`1", Kind.VoidRequest, unique: true, wrapper: true, openAllowed: false),
        new ContractSpec("AspNetCore.Dispatcher.IStreamRequestHandler`2", Kind.Stream, unique: true, wrapper: true, openAllowed: false),
        new ContractSpec("AspNetCore.Dispatcher.INotificationHandler`1", Kind.Notification, unique: false, wrapper: true, openAllowed: true),
        new ContractSpec("AspNetCore.Dispatcher.Behaviors.IRequestValidator`1", Kind.Validator, unique: false, wrapper: false, openAllowed: true),
        new ContractSpec("AspNetCore.Dispatcher.Pipeline.IRequestExceptionHandler`3", Kind.ExceptionHandler, unique: false, wrapper: false, openAllowed: true),
        new ContractSpec("AspNetCore.Dispatcher.Pipeline.IRequestExceptionAction`2", Kind.ExceptionAction, unique: false, wrapper: false, openAllowed: true),
        new ContractSpec("AspNetCore.Dispatcher.Pipeline.IRequestPreProcessor`1", Kind.PreProcessor, unique: false, wrapper: false, openAllowed: true),
        new ContractSpec("AspNetCore.Dispatcher.Pipeline.IRequestPostProcessor`2", Kind.PostProcessor, unique: false, wrapper: false, openAllowed: true),
    };

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var handlers = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is TypeDeclarationSyntax { BaseList: not null } and (ClassDeclarationSyntax or RecordDeclarationSyntax),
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
        var declaration = (TypeDeclarationSyntax)context.Node;

        if (context.SemanticModel.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol type)
        {
            return null;
        }

        if (type.IsAbstract || type.IsStatic || type.IsValueType)
        {
            return null;
        }

        var compilation = context.SemanticModel.Compilation;

        // Without the dispatcher itself there is nothing to register. The newer contracts may be missing
        // from an older dispatcher version, so each is looked up on its own (once per compilation, see ResolveContracts).
        var contracts = ResolveContracts(compilation);

        if (contracts[0] == null)
        {
            return null;
        }

        var matches = new List<(ContractSpec Spec, INamedTypeSymbol Contract)>();

        foreach (var contract in type.AllInterfaces)
        {
            for (var i = 0; i < Specs.Length; i++)
            {
                var symbol = contracts[i];

                if (symbol != null && SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, symbol))
                {
                    matches.Add((Specs[i], contract));
                }
            }
        }

        if (matches.Count == 0)
        {
            return null;
        }

        var implementation = type.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var location = declaration.Identifier.GetLocation();
        var model = new HandlerModel(implementation, location);

        if (IsGeneric(type))
        {
            AnalyzeGeneric(compilation, type, matches, model);
        }
        else
        {
            AnalyzeClosed(compilation, type, implementation, matches, model);
        }

        return model;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Compilation, INamedTypeSymbol?[]> ContractCache
        = new System.Runtime.CompilerServices.ConditionalWeakTable<Compilation, INamedTypeSymbol?[]>();

    /// <summary>
    /// The contract symbols, in <see cref="Specs"/> order, looked up once per compilation instead of once per class.
    /// The table is keyed weakly, so a replaced compilation is not kept alive.
    /// </summary>
    private static INamedTypeSymbol?[] ResolveContracts(Compilation compilation)
        => ContractCache.GetValue(compilation, static c => Specs.Select(spec => c.GetTypeByMetadataName(spec.MetadataName)).ToArray());

    private static void AnalyzeClosed(
        Compilation compilation,
        INamedTypeSymbol type,
        string implementation,
        List<(ContractSpec Spec, INamedTypeSymbol Contract)> matches,
        HandlerModel model)
    {
        if (!IsAccessible(compilation, type))
        {
            model.Diagnostics.Add(new DiagnosticInfo(NotAccessible, implementation));
            return;
        }

        var skipped = false;

        foreach (var (spec, contract) in matches)
        {
            if (!contract.TypeArguments.All(argument => IsAccessible(compilation, argument)))
            {
                skipped = true;
                continue;
            }

            var arguments = contract.TypeArguments.Select(Display).ToArray();
            var service = Display(contract);
            var code = new StringBuilder();

            switch (spec.Kind)
            {
                case Kind.VoidRequest:
                    code.AppendLine($"            services.TryAdd(new ServiceDescriptor(typeof({service}), typeof({implementation}), effectiveLifetime));");
                    code.AppendLine($"            services.TryAdd(new ServiceDescriptor(typeof(global::AspNetCore.Dispatcher.IRequestHandler<{arguments[0]}, global::AspNetCore.Dispatcher.Unit>), typeof(global::AspNetCore.Dispatcher.Internal.VoidRequestHandlerAdapter<{arguments[0]}>), effectiveLifetime));");
                    code.AppendLine($"            global::AspNetCore.Dispatcher.DispatcherGeneratedRegistry.AddRequest<{arguments[0]}, global::AspNetCore.Dispatcher.Unit>(services, plan);");
                    break;

                case Kind.Request:
                    code.AppendLine($"            services.TryAdd(new ServiceDescriptor(typeof({service}), typeof({implementation}), effectiveLifetime));");
                    code.AppendLine($"            global::AspNetCore.Dispatcher.DispatcherGeneratedRegistry.AddRequest<{arguments[0]}, {arguments[1]}>(services, plan);");
                    break;

                case Kind.Stream:
                    code.AppendLine($"            services.TryAdd(new ServiceDescriptor(typeof({service}), typeof({implementation}), effectiveLifetime));");
                    code.AppendLine($"            global::AspNetCore.Dispatcher.DispatcherGeneratedRegistry.AddStream<{arguments[0]}, {arguments[1]}>();");
                    break;

                case Kind.Notification:
                    code.AppendLine($"            services.TryAddEnumerable(new ServiceDescriptor(typeof({service}), typeof({implementation}), effectiveLifetime));");
                    code.AppendLine($"            global::AspNetCore.Dispatcher.DispatcherGeneratedRegistry.AddNotification<{arguments[0]}>();");
                    break;

                case Kind.ExceptionHandler:
                    code.AppendLine($"            services.TryAddEnumerable(new ServiceDescriptor(typeof({service}), typeof({implementation}), effectiveLifetime));");
                    code.AppendLine($"            global::AspNetCore.Dispatcher.DispatcherGeneratedRegistry.AddExceptionHandler<{arguments[0]}, {arguments[1]}, {arguments[2]}>();");
                    break;

                case Kind.ExceptionAction:
                    code.AppendLine($"            services.TryAddEnumerable(new ServiceDescriptor(typeof({service}), typeof({implementation}), effectiveLifetime));");
                    code.AppendLine($"            global::AspNetCore.Dispatcher.DispatcherGeneratedRegistry.AddExceptionAction<{arguments[0]}, {arguments[1]}>();");
                    break;

                case Kind.PreProcessor:
                case Kind.PostProcessor:
                    code.AppendLine(ProcessorGuard);
                    code.AppendLine($"                services.TryAddEnumerable(new ServiceDescriptor(typeof({service}), typeof({implementation}), effectiveLifetime));");
                    break;

                default:
                    code.AppendLine($"            services.TryAddEnumerable(new ServiceDescriptor(typeof({service}), typeof({implementation}), effectiveLifetime));");
                    break;
            }

            model.Registrations.Add(new Registration(spec.Unique ? service : null, code.ToString()));
        }

        if (skipped)
        {
            model.Diagnostics.Add(new DiagnosticInfo(NotAccessible, implementation));
        }
    }

    /// <summary>
    /// An open generic handler is registered as an open generic service only when its type parameters map
    /// straight onto the interface (<c>Handler&lt;T&gt; : INotificationHandler&lt;T&gt;</c>), the same rule the
    /// assembly scan applies. Anything else is left to <c>AddDispatcher</c>.
    /// </summary>
    private static void AnalyzeGeneric(
        Compilation compilation,
        INamedTypeSymbol type,
        List<(ContractSpec Spec, INamedTypeSymbol Contract)> matches,
        HandlerModel model)
    {
        var implementationDisplay = type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
        var canRegister = !IsContainerGeneric(type) && compilation.IsSymbolAccessibleWithin(type, compilation.Assembly);
        var unsupported = false;

        foreach (var (spec, contract) in matches)
        {
            if (!canRegister || !spec.OpenAllowed || !MapsOntoItself(type, contract))
            {
                unsupported = true;
                continue;
            }

            var service = contract.OriginalDefinition.ConstructUnboundGenericType().ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var implementation = type.ConstructUnboundGenericType().ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            var code = new StringBuilder();

            if (spec.Kind == Kind.PreProcessor || spec.Kind == Kind.PostProcessor)
            {
                code.AppendLine(ProcessorGuard);
                code.AppendLine($"                services.TryAddEnumerable(new ServiceDescriptor(typeof({service}), typeof({implementation}), effectiveLifetime));");
            }
            else
            {
                code.AppendLine($"            services.TryAddEnumerable(new ServiceDescriptor(typeof({service}), typeof({implementation}), effectiveLifetime));");
            }

            model.Registrations.Add(new Registration(null, code.ToString()));

            if (spec.Kind == Kind.ExceptionHandler || spec.Kind == Kind.ExceptionAction)
            {
                model.Diagnostics.Add(new DiagnosticInfo(OpenExceptionHandler, implementationDisplay));
            }
        }

        if (unsupported)
        {
            model.Diagnostics.Add(new DiagnosticInfo(UnsupportedGeneric, implementationDisplay));
        }
    }

    private static bool MapsOntoItself(INamedTypeSymbol type, INamedTypeSymbol contract)
    {
        if (contract.TypeArguments.Length != type.TypeParameters.Length)
        {
            return false;
        }

        for (var i = 0; i < type.TypeParameters.Length; i++)
        {
            if (!SymbolEqualityComparer.Default.Equals(contract.TypeArguments[i], type.TypeParameters[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<HandlerModel> handlers, string assemblyName)
    {
        var identifier = ToIdentifier(assemblyName);

        // A partial class is analysed once per declaration; keep one model per implementation, ordered
        // so the output is stable between builds.
        var models = handlers
            .GroupBy(static h => h.Implementation)
            .Select(static g => g.First())
            .OrderBy(static h => h.Implementation, StringComparer.Ordinal)
            .ToList();

        foreach (var model in models)
        {
            foreach (var diagnostic in model.Diagnostics)
            {
                context.ReportDiagnostic(Diagnostic.Create(diagnostic.Descriptor, model.CreateLocation(), diagnostic.Argument));
            }
        }

        ReportDuplicates(context, models);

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
        builder.AppendLine($"        /// <summary>Registers every handler, validator, exception handler, exception action and request processor of <c>{assemblyName}</c> without scanning.</summary>");
        builder.AppendLine($"        public static IServiceCollection Add{identifier}DispatcherHandlers(this IServiceCollection services, ServiceLifetime? lifetime = null)");
        builder.AppendLine("        {");
        builder.AppendLine("            var plan = global::AspNetCore.Dispatcher.DispatcherGeneratedRegistry.GetBehaviorPlan(services);");
        builder.AppendLine("            var effectiveLifetime = lifetime ?? plan?.Lifetime ?? ServiceLifetime.Transient;");

        foreach (var model in models)
        {
            foreach (var registration in model.Registrations)
            {
                builder.Append(registration.Code);
            }
        }

        builder.AppendLine("            return services;");
        builder.AppendLine("        }");
        builder.AppendLine("    }");
        builder.AppendLine("}");

        context.AddSource("DispatcherHandlers.g.cs", SourceText.From(builder.ToString(), Encoding.UTF8));
    }

    /// <summary>
    /// One request has one handler. When several are declared the first (by name) wins, because the
    /// registration uses TryAdd, so tell the author which ones are being ignored.
    /// </summary>
    private static void ReportDuplicates(SourceProductionContext context, List<HandlerModel> models)
    {
        var byService = new Dictionary<string, List<HandlerModel>>();

        foreach (var model in models)
        {
            foreach (var service in model.Registrations.Where(static r => r.UniqueKey != null).Select(static r => r.UniqueKey!).Distinct())
            {
                if (!byService.TryGetValue(service, out var list))
                {
                    byService[service] = list = new List<HandlerModel>();
                }

                list.Add(model);
            }
        }

        foreach (var pair in byService.OrderBy(static p => p.Key, StringComparer.Ordinal))
        {
            if (pair.Value.Count < 2)
            {
                continue;
            }

            var names = string.Join(", ", pair.Value.Select(static m => m.Implementation));

            foreach (var ignored in pair.Value.Skip(1))
            {
                context.ReportDiagnostic(Diagnostic.Create(DuplicateHandler, ignored.CreateLocation(), pair.Key, names, pair.Value[0].Implementation));
            }
        }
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

    private static bool IsContainerGeneric(INamedTypeSymbol type)
    {
        for (var current = type.ContainingType; current != null; current = current.ContainingType)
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

    private enum Kind
    {
        Request,
        VoidRequest,
        Stream,
        Notification,
        Validator,
        ExceptionHandler,
        ExceptionAction,
        PreProcessor,
        PostProcessor,
    }

    private sealed class ContractSpec
    {
        public ContractSpec(string metadataName, Kind kind, bool unique, bool wrapper, bool openAllowed)
        {
            MetadataName = metadataName;
            Kind = kind;
            Unique = unique;
            Wrapper = wrapper;
            OpenAllowed = openAllowed;
        }

        public string MetadataName { get; }

        public Kind Kind { get; }

        /// <summary>One implementation per service type (request handlers) rather than many.</summary>
        public bool Unique { get; }

        public bool Wrapper { get; }

        /// <summary>May be registered as an open generic service.</summary>
        public bool OpenAllowed { get; }
    }

    private sealed class Registration
    {
        public Registration(string? uniqueKey, string code)
        {
            UniqueKey = uniqueKey;
            Code = code;
        }

        /// <summary>The service type when only one handler may exist for it, otherwise null.</summary>
        public string? UniqueKey { get; }

        public string Code { get; }
    }

    private sealed class DiagnosticInfo
    {
        public DiagnosticInfo(DiagnosticDescriptor descriptor, string argument)
        {
            Descriptor = descriptor;
            Argument = argument;
        }

        public DiagnosticDescriptor Descriptor { get; }

        public string Argument { get; }
    }

    private sealed class HandlerModel : IEquatable<HandlerModel>
    {
        public HandlerModel(string implementation, Location location)
        {
            Implementation = implementation;
            Location = location;
        }

        public string Implementation { get; }

        // Deliberate trade-off: a location tied to the syntax tree, so `#pragma warning disable DISP002` and
        // .editorconfig severities apply to the diagnostics reported against it.
        public Location Location { get; }

        public List<Registration> Registrations { get; } = new List<Registration>();

        public List<DiagnosticInfo> Diagnostics { get; } = new List<DiagnosticInfo>();

        public Location CreateLocation() => Location;

        private string Signature
            => Implementation + "|" + string.Concat(Registrations.Select(static r => r.Code)) + "|" + string.Join(",", Diagnostics.Select(static d => d.Descriptor.Id)) + "|" + Location.SourceSpan;

        public bool Equals(HandlerModel? other) => other != null && Signature == other.Signature;

        public override bool Equals(object? obj) => Equals(obj as HandlerModel);

        public override int GetHashCode() => Signature.GetHashCode();
    }
}
