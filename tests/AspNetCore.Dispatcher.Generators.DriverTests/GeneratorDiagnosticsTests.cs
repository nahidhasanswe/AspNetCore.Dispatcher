using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using AspNetCore.Dispatcher.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace AspNetCore.Dispatcher.Generators.DriverTests;

public class GeneratorDiagnosticsTests
{
    private const string Header = @"
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher;
using AspNetCore.Dispatcher.Behaviors;
using AspNetCore.Dispatcher.Pipeline;
";

    private sealed class Result
    {
        public ImmutableArray<Diagnostic> Generator { get; set; }

        public string Generated { get; set; } = string.Empty;

        public ImmutableArray<Diagnostic> CompilationErrors { get; set; }
    }

    private static Result Run(string source)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList();

        var compilation = CSharpCompilation.Create(
            "Sample",
            new[] { CSharpSyntaxTree.ParseText(Header + source) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var driver = CSharpGeneratorDriver.Create(new DispatcherHandlerGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        var generated = output.SyntaxTrees.Skip(1).Select(t => t.ToString()).SingleOrDefault() ?? string.Empty;

        return new Result
        {
            Generator = diagnostics,
            Generated = generated,
            CompilationErrors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray(),
        };
    }

    [Fact]
    public void Reports_more_than_one_handler_for_a_request_and_registers_the_first_by_name()
    {
        var result = Run(@"
public record Ping : IRequest<string>;
public class AlphaHandler : IRequestHandler<Ping, string> { public Task<string> Handle(Ping r, CancellationToken c) => Task.FromResult(""a""); }
public class BetaHandler : IRequestHandler<Ping, string> { public Task<string> Handle(Ping r, CancellationToken c) => Task.FromResult(""b""); }
");

        var duplicate = Assert.Single(result.Generator, d => d.Id == "DISP001");
        Assert.Equal(DiagnosticSeverity.Warning, duplicate.Severity);
        Assert.Contains("BetaHandler", duplicate.GetMessage()); // reported on the ignored one
        Assert.Contains("Only 'global::AlphaHandler' is registered", duplicate.GetMessage());
        Assert.Empty(result.CompilationErrors);
    }

    [Fact]
    public void Reports_a_handler_that_the_generated_code_cannot_see()
    {
        var result = Run(@"
public class Outer
{
    private record Hidden : IRequest<int>;
    private class HiddenHandler : IRequestHandler<Hidden, int> { public Task<int> Handle(Hidden r, CancellationToken c) => Task.FromResult(1); }
}
");

        var diagnostic = Assert.Single(result.Generator, d => d.Id == "DISP002");
        Assert.Contains("HiddenHandler", diagnostic.GetMessage());
        Assert.DoesNotContain("HiddenHandler", result.Generated.Replace("DispatcherHandlers", ""));
        Assert.Empty(result.CompilationErrors);
    }

    [Fact]
    public void Registers_an_identity_generic_handler_as_open_and_flags_a_wrapped_one()
    {
        var result = Run(@"
public record Wrapped<T> : INotification where T : INotification;
public class Everything<T> : INotificationHandler<T> where T : INotification { public Task Handle(T n, CancellationToken c) => Task.CompletedTask; }
public class OnlyWrapped<T> : INotificationHandler<Wrapped<T>> where T : INotification { public Task Handle(Wrapped<T> n, CancellationToken c) => Task.CompletedTask; }
");

        Assert.Contains("typeof(global::AspNetCore.Dispatcher.INotificationHandler<>), typeof(global::Everything<>)", result.Generated);
        Assert.DoesNotContain("OnlyWrapped", result.Generated);

        var info = Assert.Single(result.Generator, d => d.Id == "DISP003");
        Assert.Equal(DiagnosticSeverity.Info, info.Severity);
        Assert.Contains("OnlyWrapped", info.GetMessage());
        Assert.DoesNotContain(result.Generator, d => d.Id == "DISP003" && d.GetMessage().Contains("Everything"));
        Assert.Empty(result.CompilationErrors);
    }

    [Fact]
    public void A_partial_class_is_registered_once()
    {
        var result = Run(@"
public record Ping : IRequest<string>;
public partial class PingHandler : IRequestHandler<Ping, string> { public Task<string> Handle(Ping r, CancellationToken c) => Task.FromResult(""x""); }
public partial class PingHandler { }
");

        Assert.Equal(1, CountOf(result.Generated, "typeof(global::PingHandler)"));
        Assert.DoesNotContain(result.Generator, d => d.Id == "DISP001");
    }

    [Fact]
    public void Output_is_identical_between_runs_and_compiles()
    {
        const string source = @"
public record A : IRequest<int>;
public record B : IRequest;
public record N : INotification;
public record S : IStreamRequest<int>;
public class AHandler : IRequestHandler<A, int> { public Task<int> Handle(A r, CancellationToken c) => Task.FromResult(1); }
public class BHandler : IRequestHandler<B> { public Task Handle(B r, CancellationToken c) => Task.CompletedTask; }
public class NHandler : INotificationHandler<N> { public Task Handle(N n, CancellationToken c) => Task.CompletedTask; }
public class SHandler : IStreamRequestHandler<S, int> { public async System.Collections.Generic.IAsyncEnumerable<int> Handle(S r, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken c) { await Task.Yield(); yield return 1; } }
public class AValidator : IRequestValidator<A> { public Task<System.Collections.Generic.IReadOnlyList<AspNetCore.Dispatcher.Results.ValidationFailure>> Validate(A r, CancellationToken c) => Task.FromResult<System.Collections.Generic.IReadOnlyList<AspNetCore.Dispatcher.Results.ValidationFailure>>(new AspNetCore.Dispatcher.Results.ValidationFailure[0]); }
";

        var first = Run(source);
        var second = Run(source);

        Assert.Equal(first.Generated, second.Generated);
        Assert.Empty(first.CompilationErrors);
        Assert.Contains("IRequestValidator<global::A>", first.Generated);
    }

    [Fact]
    public void Generates_nothing_for_types_that_are_not_handlers()
    {
        var result = Run(@"
public class Plain { }
public abstract class Base : INotificationHandler<N> { public abstract Task Handle(N n, CancellationToken c); }
public record N : INotification;
");

        Assert.DoesNotContain("typeof(global::Plain)", result.Generated);
        Assert.DoesNotContain("typeof(global::Base)", result.Generated);
        Assert.Empty(result.Generator);
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;

        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
