using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

using WordFinder.Functions.Resources;

namespace WordFinder.Functions;

/// <summary>
/// GET /api/anagrams?dictionary=...&amp;letters=...&amp;maxAdded=...&amp;limit=...
/// Streams every word that uses all the given letters plus 0 to <c>maxAdded</c> extra ones, as Server-Sent Events:
/// one <c>word</c> event per word (JSON <c>{word, added}</c>, <c>added</c> being the positions of the added letters), then a single <c>done</c> or <c>error</c> event.
/// </summary>
public sealed class AnagramsFunction(ILogger<AnagramsFunction> logger)
{
    [Function("anagrams")]
    public async Task Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "anagrams")] HttpRequest request)
    {
        HttpResponse response = request.HttpContext.Response;
        CancellationToken aborted = request.HttpContext.RequestAborted;
        RequestLanguage.Apply(request);

        IQueryCollection query = request.Query;
        int count = 0;
        try
        {
            // Send headers now, so the client sees the stream open and can drop it before the first match.
            await ServerSentEvents.StartAsync(response, aborted);

            AnagramQuery.Request parsed = AnagramQuery.Parse(query["dictionary"], query["letters"], query["maxAdded"], query["limit"]);

            // The search stops when the client disconnects or the time budget runs out, even between matches.
            using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(aborted);
            budget.CancelAfter(WordsFunction.TimeBudget);

            bool truncated = false;
            try
            {
                foreach (AnagramQuery.Anagram anagram in AnagramQuery.Search(parsed, budget.Token))
                {
                    if (count == parsed.Limit)
                    {
                        truncated = true;
                        break;
                    }

                    await ServerSentEvents.SendJson(response, "word", anagram, aborted);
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
            logger.LogError(ex, "Anagram search failed for letters {Letters} after {Count} words", query["letters"].ToString(), count);
            await ServerSentEvents.SendJson(response, "error", new { error = WordQuery.Localized(Messages.SearchFailed) }, aborted);
        }
    }
}
