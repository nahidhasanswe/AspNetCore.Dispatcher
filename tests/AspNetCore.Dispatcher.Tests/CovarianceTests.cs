using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AspNetCore.Dispatcher.Tests;

public class CovarianceTests
{
    public class GetName : IRequest<string> { }

    public class GetNameHandler : IRequestHandler<GetName, string>
    {
        public Task<string> Handle(GetName request, CancellationToken cancellationToken) => Task.FromResult("name");
    }

    [Fact]
    public async Task Sends_a_request_through_a_covariant_response_type_without_poisoning_the_cache()
    {
        using var provider = TestServices.Build<CovarianceTests>(c => c.TypeEvaluator = t => t == typeof(GetNameHandler));
        var dispatcher = provider.GetRequiredService<IDispatcher>();

        IRequest<object> asObject = new GetName();
        Assert.Equal("name", await dispatcher.Send(asObject));

        // The concrete send must still work afterwards.
        Assert.Equal("name", await dispatcher.Send(new GetName()));
    }
}
