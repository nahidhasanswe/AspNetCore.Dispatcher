using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher.Behaviors;
using AspNetCore.Dispatcher.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace AspNetCore.Dispatcher.Http.Tests;

public class EndpointTests
{
    public record GetItem(int Id) : IRequest<Result<string>>;
    public record CreateItem(string Name) : IRequest<Result<string>>;
    public record Ping(string Text) : IRequest<string>;
    public record Touch(int Id) : IRequest;

    public class GetItemHandler : IRequestHandler<GetItem, Result<string>>
    {
        public Task<Result<string>> Handle(GetItem request, CancellationToken ct)
            => Task.FromResult(request.Id == 1 ? Result.Success("item-1") : Error.NotFound("item.missing", "No such item"));
    }

    public class CreateItemHandler : IRequestHandler<CreateItem, Result<string>>
    {
        public Task<Result<string>> Handle(CreateItem request, CancellationToken ct) => Task.FromResult(Result.Success(request.Name));
    }

    public class CreateItemValidator : IRequestValidator<CreateItem>
    {
        public Task<IReadOnlyList<ValidationFailure>> Validate(CreateItem request, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<ValidationFailure>>(
                string.IsNullOrEmpty(request.Name) ? new[] { new ValidationFailure("Name", "Name is required") } : new ValidationFailure[0]);
    }

    public class PingHandler : IRequestHandler<Ping, string>
    {
        public Task<string> Handle(Ping request, CancellationToken ct) => Task.FromResult("pong:" + request.Text);
    }

    public class TouchHandler : IRequestHandler<Touch>
    {
        public Task Handle(Touch request, CancellationToken ct) => Task.CompletedTask;
    }

    private static async Task<HttpClient> CreateClient()
    {
        var host = await new HostBuilder()
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddDispatcher(c =>
                    {
                        c.RegisterServicesFromAssemblyContaining<EndpointTests>();
                        c.TypeEvaluator = t => t.DeclaringType == typeof(EndpointTests);
                        c.AddValidationBehavior();
                    });
                })
                .Configure(app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(e =>
                    {
                        e.MapGetRequest<GetItem, Result<string>>("/items/{id}");
                        e.MapPostRequest<CreateItem, Result<string>>("/items");
                        e.MapGetRequest<Ping, string>("/ping");
                        e.MapDeleteRequest<Touch>("/touch/{id}");
                    });
                }))
            .StartAsync();

        return host.GetTestClient();
    }

    [Fact]
    public async Task Maps_a_successful_result_to_200_with_the_value()
    {
        var client = await CreateClient();
        var response = await client.GetAsync("/items/1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("item-1", await response.Content.ReadFromJsonAsync<string>());
    }

    [Fact]
    public async Task Maps_a_not_found_error_to_404_problem_details()
    {
        var client = await CreateClient();
        var response = await client.GetAsync("/items/2");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("item.missing", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Maps_a_validation_failure_to_a_400_validation_problem()
    {
        var client = await CreateClient();
        var response = await client.PostAsJsonAsync("/items", new CreateItem(""));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Name is required", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Binds_a_body_and_binds_query_strings()
    {
        var client = await CreateClient();

        var created = await client.PostAsJsonAsync("/items", new CreateItem("widget"));
        Assert.Equal("widget", await created.Content.ReadFromJsonAsync<string>());

        var pong = await client.GetAsync("/ping?text=hi");
        Assert.Equal("pong:hi", await pong.Content.ReadFromJsonAsync<string>());
    }

    [Fact]
    public async Task Maps_a_void_request_to_204()
    {
        var client = await CreateClient();
        var response = await client.DeleteAsync("/touch/5");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }
}
