using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace WordFinder.Functions;

/// <summary>Shared Server-Sent Events plumbing for the streaming endpoints.</summary>
internal static class ServerSentEvents
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Sets the status and headers for an unbuffered <c>text/event-stream</c> response.</summary>
    public static async Task StartAsync(HttpResponse response, CancellationToken cancellationToken)
    {
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "text/event-stream; charset=utf-8";
        response.Headers.CacheControl = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no";
        response.HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        // An SSE comment (ignored by EventSource) as the first bytes: the Azure front end holds the response until
        // body data arrives, so headers alone would not open the stream.
        await response.WriteAsync(": open\n\n", cancellationToken);
        await response.Body.FlushAsync(cancellationToken);
    }

    public static async Task Send(HttpResponse response, string eventName, string data, CancellationToken cancellationToken)
    {
        await response.WriteAsync($"event: {eventName}\ndata: {data}\n\n", cancellationToken);
        await response.Body.FlushAsync(cancellationToken);
    }

    public static Task SendJson<T>(HttpResponse response, string eventName, T data, CancellationToken cancellationToken)
        => Send(response, eventName, JsonSerializer.Serialize(data, Json), cancellationToken);
}
