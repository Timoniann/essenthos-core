using System.Text.Json;
using Essenthos.Core.Endpoints;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing.Patterns;

namespace Essenthos.Core.Ai;

/// <summary>
/// The site's own read endpoints, asked from inside the process: the AI search's tools read exactly
/// what a page reads, with the same checks and the same answers, without a socket, the rate limits or
/// a second copy of any query. An endpoint is found by its route pattern and run on a request made
/// here, in a scope of its own, so a tool's database work is its own as a page's is.
/// </summary>
public interface ILocalApi
{
    /// <param name="route">The route pattern as mapped, <c>/v1/strong/{number}</c>.</param>
    /// <param name="values">The route's parameters, by name.</param>
    /// <param name="query">The query, without its leading <c>?</c>, values already escaped.</param>
    Task<LocalAnswer> Get(string route, IReadOnlyDictionary<string, string>? values, string? query, CancellationToken cancellationToken);
}

/// <param name="Body">The JSON the endpoint wrote, or its text when it wrote none.</param>
public sealed record LocalAnswer(int Status, string Body)
{
    public bool Ok => Status is >= 200 and < 300;

    public JsonElement Json() => JsonDocument.Parse(Body).RootElement.Clone();

    /// <summary>The message of a refusal, as the endpoint wrote it.</summary>
    public string Problem()
    {
        try
        {
            return JsonDocument.Parse(Body).RootElement.TryGetProperty("message", out var message) ? message.GetString() ?? Body : Body;
        }
        catch (JsonException)
        {
            return Body;
        }
    }
}

internal sealed partial class LocalApi(EndpointDataSource endpoints, IServiceScopeFactory scopes) : ILocalApi
{
    private Dictionary<string, RouteEndpoint>? _byRoute;

    public async Task<LocalAnswer> Get(string route, IReadOnlyDictionary<string, string>? values, string? query, CancellationToken cancellationToken)
    {
        _byRoute ??= endpoints.Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains(HttpMethods.Get) ?? false)
            .GroupBy(e => Key(e.RoutePattern.RawText ?? ""))
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        if (!_byRoute.TryGetValue(Key(route), out var endpoint))
        {
            throw new InvalidOperationException($"No GET endpoint is mapped at {route}.");
        }

        await using var scope = scopes.CreateAsyncScope();
        using var body = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider, RequestAborted = cancellationToken };
        context.Features.Set<IHttpResponseBodyFeature>(new StreamResponseBodyFeature(body));
        context.Request.Method = HttpMethods.Get;
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("localhost");
        context.Request.Path = Path(endpoint.RoutePattern, values);
        context.Request.QueryString = query is { Length: > 0 } ? new QueryString("?" + query) : QueryString.Empty;
        foreach (var (name, value) in values ?? new Dictionary<string, string>())
        {
            context.Request.RouteValues[name] = value;
        }

        LanguageCodes.Rewrite(context.Request);
        context.SetEndpoint(endpoint);
        await endpoint.RequestDelegate!(context);
        return new LocalAnswer(context.Response.StatusCode, System.Text.Encoding.UTF8.GetString(body.ToArray()));
    }

    /// <summary>A route as the tools name it: each parameter without its constraint, <c>{chapter:int}</c> as <c>{chapter}</c>.</summary>
    internal static string Key(string route) => Constraint().Replace(route, "{$1}");

    [System.Text.RegularExpressions.GeneratedRegex(@"\{([^:}]+)(:[^}]*)?\}")]
    private static partial System.Text.RegularExpressions.Regex Constraint();

    private static string Path(RoutePattern pattern, IReadOnlyDictionary<string, string>? values)
    {
        var parts = new List<string>();
        foreach (var segment in pattern.PathSegments)
        {
            parts.Add(string.Concat(segment.Parts.Select(part => part switch
            {
                RoutePatternLiteralPart literal => literal.Content,
                RoutePatternParameterPart parameter => Uri.EscapeDataString(values?.GetValueOrDefault(parameter.Name) ?? ""),
                _ => "",
            })));
        }

        return "/" + string.Join('/', parts);
    }
}
