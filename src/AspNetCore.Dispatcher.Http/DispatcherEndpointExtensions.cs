using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AspNetCore.Dispatcher.Behaviors;
using AspNetCore.Dispatcher.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace AspNetCore.Dispatcher.Http;

/// <summary>
/// Maps request types to minimal API endpoints. GET and DELETE bind the request from the route and
/// query string (<c>[AsParameters]</c>); POST, PUT and PATCH bind it from the JSON body.
/// </summary>
public static class DispatcherEndpointExtensions
{
    /// <summary>Maps a GET endpoint that sends <typeparamref name="TRequest"/> and returns its response.</summary>
    public static RouteHandlerBuilder MapGetRequest<TRequest, TResponse>(this IEndpointRouteBuilder endpoints, string pattern)
        where TRequest : IRequest<TResponse>
        => endpoints.MapGet(pattern, Query<TRequest, TResponse>);

    /// <summary>Maps a DELETE endpoint that sends <typeparamref name="TRequest"/> and returns its response.</summary>
    public static RouteHandlerBuilder MapDeleteRequest<TRequest, TResponse>(this IEndpointRouteBuilder endpoints, string pattern)
        where TRequest : IRequest<TResponse>
        => endpoints.MapDelete(pattern, Query<TRequest, TResponse>);

    /// <summary>Maps a POST endpoint that sends the request in the JSON body and returns its response.</summary>
    public static RouteHandlerBuilder MapPostRequest<TRequest, TResponse>(this IEndpointRouteBuilder endpoints, string pattern)
        where TRequest : IRequest<TResponse>
        => endpoints.MapPost(pattern, Body<TRequest, TResponse>);

    /// <summary>Maps a PUT endpoint that sends the request in the JSON body and returns its response.</summary>
    public static RouteHandlerBuilder MapPutRequest<TRequest, TResponse>(this IEndpointRouteBuilder endpoints, string pattern)
        where TRequest : IRequest<TResponse>
        => endpoints.MapPut(pattern, Body<TRequest, TResponse>);

    /// <summary>Maps a PATCH endpoint that sends the request in the JSON body and returns its response.</summary>
    public static RouteHandlerBuilder MapPatchRequest<TRequest, TResponse>(this IEndpointRouteBuilder endpoints, string pattern)
        where TRequest : IRequest<TResponse>
        => endpoints.MapPatch(pattern, Body<TRequest, TResponse>);

    /// <summary>Maps a GET endpoint for a request without a response (204 on success).</summary>
    public static RouteHandlerBuilder MapGetRequest<TRequest>(this IEndpointRouteBuilder endpoints, string pattern)
        where TRequest : IRequest
        => endpoints.MapGet(pattern, VoidQuery<TRequest>);

    /// <summary>Maps a DELETE endpoint for a request without a response (204 on success).</summary>
    public static RouteHandlerBuilder MapDeleteRequest<TRequest>(this IEndpointRouteBuilder endpoints, string pattern)
        where TRequest : IRequest
        => endpoints.MapDelete(pattern, VoidQuery<TRequest>);

    /// <summary>Maps a POST endpoint for a request without a response (204 on success).</summary>
    public static RouteHandlerBuilder MapPostRequest<TRequest>(this IEndpointRouteBuilder endpoints, string pattern)
        where TRequest : IRequest
        => endpoints.MapPost(pattern, VoidBody<TRequest>);

    /// <summary>Maps a PUT endpoint for a request without a response (204 on success).</summary>
    public static RouteHandlerBuilder MapPutRequest<TRequest>(this IEndpointRouteBuilder endpoints, string pattern)
        where TRequest : IRequest
        => endpoints.MapPut(pattern, VoidBody<TRequest>);

    /// <summary>Maps a PATCH endpoint for a request without a response (204 on success).</summary>
    public static RouteHandlerBuilder MapPatchRequest<TRequest>(this IEndpointRouteBuilder endpoints, string pattern)
        where TRequest : IRequest
        => endpoints.MapPatch(pattern, VoidBody<TRequest>);

    private static Task<IResult> Query<TRequest, TResponse>([AsParameters] TRequest request, ISender sender, CancellationToken cancellationToken)
        where TRequest : IRequest<TResponse>
        => Execute<TResponse>(() => sender.Send(request, cancellationToken));

    private static Task<IResult> Body<TRequest, TResponse>([FromBody] TRequest request, ISender sender, CancellationToken cancellationToken)
        where TRequest : IRequest<TResponse>
        => Execute<TResponse>(() => sender.Send(request, cancellationToken));

    private static Task<IResult> VoidQuery<TRequest>([AsParameters] TRequest request, ISender sender, CancellationToken cancellationToken)
        where TRequest : IRequest
        => Execute<Unit>(() => sender.Send<Unit>(request, cancellationToken));

    private static Task<IResult> VoidBody<TRequest>([FromBody] TRequest request, ISender sender, CancellationToken cancellationToken)
        where TRequest : IRequest
        => Execute<Unit>(() => sender.Send<Unit>(request, cancellationToken));

    private static async Task<IResult> Execute<TResponse>(Func<Task<TResponse>> send)
    {
        try
        {
            return ToHttpResult(await send().ConfigureAwait(false));
        }
        catch (ValidationException exception)
        {
            return ValidationProblem(exception.Failures);
        }
    }

    /// <summary>
    /// Converts a dispatcher response into an HTTP result. Exposed for hosts that map by hand.
    /// </summary>
    /// <param name="response">The response returned by the dispatcher</param>
    public static IResult ToHttpResult(object? response)
    {
        switch (response)
        {
            case Unit:
                return Microsoft.AspNetCore.Http.Results.NoContent();

            case IResultBase { IsSuccess: true } success:
                var value = success.GetValue();
                return value == null
                    ? Microsoft.AspNetCore.Http.Results.NoContent()
                    : Microsoft.AspNetCore.Http.Results.Ok(value);

            case IResultBase failed:
                return ToProblem(failed.Error!);

            default:
                return Microsoft.AspNetCore.Http.Results.Ok(response);
        }
    }

    private static IResult ToProblem(Error error)
    {
        switch (error.Type)
        {
            case ErrorType.Validation:
                return ValidationProblem(error.ValidationFailures);
            case ErrorType.NotFound:
                return Problem(error, StatusCodes.Status404NotFound);
            case ErrorType.Conflict:
                return Problem(error, StatusCodes.Status409Conflict);
            case ErrorType.Unauthorized:
                return Problem(error, StatusCodes.Status401Unauthorized);
            case ErrorType.Forbidden:
                return Problem(error, StatusCodes.Status403Forbidden);
            default:
                return Problem(error, StatusCodes.Status400BadRequest);
        }
    }

    private static IResult Problem(Error error, int statusCode)
        => Microsoft.AspNetCore.Http.Results.Problem(
            detail: error.Message,
            statusCode: statusCode,
            extensions: new System.Collections.Generic.Dictionary<string, object?> { ["code"] = error.Code });

    private static IResult ValidationProblem(System.Collections.Generic.IReadOnlyList<ValidationFailure> failures)
        => Microsoft.AspNetCore.Http.Results.ValidationProblem(
            failures
                .GroupBy(static f => f.PropertyName)
                .ToDictionary(static g => g.Key, static g => g.Select(static f => f.Message).ToArray()));
}
