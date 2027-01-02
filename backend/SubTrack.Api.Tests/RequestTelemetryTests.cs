using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Logging;
using SubTrack.Api;
using Xunit;

namespace SubTrack.Api.Tests;

public sealed class RequestTelemetryTests
{
    private sealed class CaptureLogger : ILogger<RequestTelemetry>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception), exception));
    }

    private static RouteEndpoint Endpoint(string template) => new(
        _ => Task.CompletedTask, RoutePatternFactory.Parse(template), 0, EndpointMetadataCollection.Empty, "test");

    [Fact]
    public async Task LogsRouteTemplateNotRequestSecrets()
    {
        var logger = new CaptureLogger();
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/api/subscriptions/private-id";
        context.Request.QueryString = new QueryString("?code=private-code");
        context.Request.Headers.Authorization = "Bearer private-token";
        context.SetEndpoint(Endpoint("/api/subscriptions/{id}"));
        context.Response.StatusCode = 403;

        await new RequestTelemetry(_ => Task.CompletedTask, logger).InvokeAsync(context);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("/api/subscriptions/{id}", entry.Message);
        Assert.Contains("403", entry.Message);
        Assert.DoesNotContain("private-", entry.Message);
        Assert.Null(entry.Exception);
    }

    [Theory]
    [InlineData(200, false)]
    [InlineData(503, true)]
    public async Task HealthCheckOnlyLogsFailures(int status, bool shouldLog)
    {
        var logger = new CaptureLogger();
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.SetEndpoint(Endpoint("/health"));
        context.Response.StatusCode = status;

        await new RequestTelemetry(_ => Task.CompletedTask, logger).InvokeAsync(context);

        Assert.Equal(shouldLog ? 1 : 0, logger.Entries.Count);
        if (shouldLog) Assert.Equal(LogLevel.Error, logger.Entries[0].Level);
    }

    [Fact]
    public async Task HandledExceptionLogsTypeWithoutMessageOrStack()
    {
        var logger = new CaptureLogger();
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Features.Set<IExceptionHandlerFeature>(new ExceptionHandlerFeature
        {
            Error = new InvalidOperationException("private-password"),
            Endpoint = Endpoint("/api/auth/login")
        });
        context.Response.StatusCode = 500;

        await new RequestTelemetry(_ => Task.CompletedTask, logger).InvokeAsync(context);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains("/api/auth/login", entry.Message);
        Assert.Contains("InvalidOperationException", entry.Message);
        Assert.DoesNotContain("private-password", entry.Message);
        Assert.Null(entry.Exception);
    }
}
