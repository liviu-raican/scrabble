using Microsoft.AspNetCore.Http;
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

    [Function("words")]
    public async Task Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "words")] HttpRequest request)
    {
        HttpResponse response = request.HttpContext.Response;
        CancellationToken aborted = request.HttpContext.RequestAborted;

        IQueryCollection query = request.Query;
        int count = 0;
        try
        {
            // Send headers now, so the client sees the stream open and can drop it before the first match.
            await ServerSentEvents.StartAsync(response, aborted);

            WordQuery.Request parsed = WordQuery.Parse(
                query["pattern"], query["letters"], query["minValue"], query["maxValue"], query["limit"]);

            // The search stops when the client disconnects or the time budget runs out, even between matches.
            using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(aborted);
            budget.CancelAfter(TimeBudget);

            bool truncated = false;
            try
            {
                foreach (string word in WordQuery.Search(parsed, budget.Token))
                {
                    if (count == parsed.Limit)
                    {
                        truncated = true;
                        break;
                    }

                    await ServerSentEvents.Send(response, "word", word, aborted);
                    count++;
                }
            }
            catch (OperationCanceledException) when (!aborted.IsCancellationRequested)
            {
                truncated = true; // Time budget used up.
            }

            await ServerSentEvents.SendJson(response, "done", new { count, truncated }, aborted);
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            // Client went away; nothing left to send.
        }
        catch (WordQuery.BadRequestException ex)
        {
            await ServerSentEvents.SendJson(response, "error", new { error = ex.Message }, aborted);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Word search failed for pattern {Pattern} after {Count} words", query["pattern"].ToString(), count);
            await ServerSentEvents.SendJson(response, "error", new { error = "The search failed." }, aborted);
        }
    }
}
