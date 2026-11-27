using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace WordFinder.Functions;

/// <summary>
/// GET /api/words?pattern=...&amp;letters=...&amp;minValue=...&amp;maxValue=...&amp;limit=...
/// Streams matches as Server-Sent Events, one <c>word</c> event per word as soon as WordFinder yields it,
/// then a single <c>done</c> event, or an <c>error</c> event if the request or pattern is invalid.
/// </summary>
public sealed class WordsFunction(ILogger<WordsFunction> logger)
{
    public static readonly TimeSpan TimeBudget = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Function("words")]
    public async Task Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "words")] HttpRequest request)
    {
        HttpResponse response = request.HttpContext.Response;
        CancellationToken aborted = request.HttpContext.RequestAborted;

        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "text/event-stream; charset=utf-8";
        response.Headers.CacheControl = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no";
        request.HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        IQueryCollection query = request.Query;
        int count = 0;
        try
        {
            WordQuery.Request parsed = WordQuery.Parse(
                query["pattern"], query["letters"], query["minValue"], query["maxValue"], query["limit"]);

            bool truncated = false;
            Stopwatch stopwatch = Stopwatch.StartNew();
            foreach (string word in WordQuery.Search(parsed))
            {
                if (count == parsed.Limit || stopwatch.Elapsed > TimeBudget)
                {
                    truncated = true;
                    break;
                }

                await Send(response, "word", word, aborted);
                count++;
            }

            await Send(response, "done", JsonSerializer.Serialize(new { count, truncated }, Json), aborted);
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            // Client went away; nothing left to send.
        }
        catch (WordQuery.BadRequestException ex)
        {
            await Send(response, "error", JsonSerializer.Serialize(new { error = ex.Message }, Json), aborted);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Word search failed for pattern {Pattern} after {Count} words", query["pattern"].ToString(), count);
            await Send(response, "error", JsonSerializer.Serialize(new { error = "The search failed." }, Json), aborted);
        }
    }

    private static async Task Send(HttpResponse response, string eventName, string data, CancellationToken cancellationToken)
    {
        await response.WriteAsync($"event: {eventName}\ndata: {data}\n\n", cancellationToken);
        await response.Body.FlushAsync(cancellationToken);
    }
}
