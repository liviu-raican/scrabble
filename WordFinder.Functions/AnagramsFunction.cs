using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace WordFinder.Functions;

/// <summary>
/// GET /api/anagrams?letters=...&amp;maxAdded=...&amp;limit=...
/// Streams every word that uses all the given letters plus 0 to <c>maxAdded</c> extra ones, as Server-Sent Events:
/// one <c>word</c> event per word (JSON <c>{word, added, addedAt}</c>), then a single <c>done</c> or <c>error</c> event.
/// </summary>
public sealed class AnagramsFunction(ILogger<AnagramsFunction> logger)
{
    [Function("anagrams")]
    public async Task Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "anagrams")] HttpRequest request)
    {
        HttpResponse response = request.HttpContext.Response;
        CancellationToken aborted = request.HttpContext.RequestAborted;
        ServerSentEvents.Start(response);

        IQueryCollection query = request.Query;
        int count = 0;
        try
        {
            AnagramQuery.Request parsed = AnagramQuery.Parse(query["letters"], query["maxAdded"], query["limit"]);

            bool truncated = false;
            Stopwatch stopwatch = Stopwatch.StartNew();
            foreach (AnagramQuery.Anagram anagram in AnagramQuery.Search(parsed))
            {
                if (count == parsed.Limit || stopwatch.Elapsed > WordsFunction.TimeBudget)
                {
                    truncated = true;
                    break;
                }

                await ServerSentEvents.SendJson(response, "word", anagram, aborted);
                count++;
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
            logger.LogError(ex, "Anagram search failed for letters {Letters} after {Count} words", query["letters"].ToString(), count);
            await ServerSentEvents.SendJson(response, "error", new { error = "The search failed." }, aborted);
        }
    }
}
