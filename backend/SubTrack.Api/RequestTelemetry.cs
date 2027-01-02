using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Routing;

namespace SubTrack.Api;

internal sealed class RequestTelemetry(RequestDelegate next, ILogger<RequestTelemetry> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var start = Stopwatch.GetTimestamp();
        Exception? escapedError = null;
        try
        {
            await next(context);
        }
        catch (Exception error)
        {
            escapedError = error;
            throw;
        }
        finally
        {
            var handled = context.Features.Get<IExceptionHandlerFeature>();
            var error = escapedError ?? handled?.Error;
            var route = ((handled?.Endpoint ?? context.GetEndpoint()) as RouteEndpoint)?.RoutePattern.RawText
                ?? "(unmatched)";
            var aborted = context.RequestAborted.IsCancellationRequested;
            // 499 is an observability convention, not a response sent to the client.
            var status = aborted ? 499 : escapedError is not null && !context.Response.HasStarted
                ? 500 : context.Response.StatusCode;
            if (!(route.TrimStart('/') == "health" && status is >= 200 and < 300 && error is null))
            {
                var method = context.Request.Method switch
                {
                    "GET" or "POST" or "PUT" or "PATCH" or "DELETE" or "HEAD" or "OPTIONS" => context.Request.Method,
                    _ => "OTHER"
                };
                var level = !aborted && (error is not null || status >= 500) ? LogLevel.Error
                    : status is 401 or 403 or 429 ? LogLevel.Warning : LogLevel.Information;
                // Only server route templates, bounded method labels and diagnostic metadata.
                // Never log raw URLs, route values, request headers, bodies, exception messages or stacks.
                logger.Log(level, "HTTP request completed: {Method} {Route} {StatusCode} in {ElapsedMs} ms; TraceId={TraceId} RequestId={RequestId} ExceptionType={ExceptionType}",
                    method, route, status, Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                    Activity.Current?.TraceId.ToString(), context.TraceIdentifier, error?.GetType().Name);
            }
        }
    }
}
