using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

using WordFinder.Functions.Resources;

namespace WordFinder.Functions;

/// <summary>
/// POST /api/words with a JSON body <c>{ pattern, bag: { name, amend }, minValue?, maxValue?, limit? }</c> (see <see cref="WordQuery.Body"/>).
/// Streams matches as Server-Sent Events, one <c>word</c> event per word as soon as WordFinder yields it,
/// then a single <c>done</c> event, or an <c>error</c> event if the request or pattern is invalid.
/// </summary>
public sealed class WordsFunction(ILogger<WordsFunction> logger)
{
    public static readonly TimeSpan TimeBudget = TimeSpan.FromSeconds(30);

    private const int MaxBodyBytes = 16 * 1024;

    [Function("words")]
    public async Task Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "words")] HttpRequest request)
    {
        HttpResponse response = request.HttpContext.Response;
        CancellationToken aborted = request.HttpContext.RequestAborted;
        RequestLanguage.Apply(request);

        string? pattern = null;
        int count = 0;
        try
        {
            // Send headers now, so the client sees the stream open and can drop it before the first match.
            await ServerSentEvents.StartAsync(response, aborted);

            WordQuery.Body? body = await ReadBody(request, aborted);
            pattern = body?.Pattern;
            WordQuery.Request parsed = WordQuery.Parse(body);

            // The search stops when the client disconnects or the time budget runs out, even between matches.
            using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(aborted);
            budget.CancelAfter(TimeBudget);

            bool truncated = false;
            try
            {
                foreach (WordSearch.WordFinder.ScoredWord word in WordQuery.Search(parsed, budget.Token))
                {
                    if (count == parsed.Limit)
                    {
                        truncated = true;
                        break;
                    }

                    await ServerSentEvents.SendJson(response, "word", new { word = word.ToString(), score = word.Value }, aborted);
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
            logger.LogError(ex, "Word search failed for pattern {Pattern} after {Count} words", pattern, count);
            await ServerSentEvents.SendJson(response, "error", new { error = WordQuery.Localized(Messages.SearchFailed) }, aborted);
        }
    }

    private static async Task<WordQuery.Body?> ReadBody(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaxBodyBytes)
        {
            throw new WordQuery.BadRequestException(WordQuery.Localized(Messages.BodyTooLarge, MaxBodyBytes));
        }

        try
        {
            return await JsonSerializer.DeserializeAsync<WordQuery.Body>(request.Body, ServerSentEvents.Json, cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new WordQuery.BadRequestException(WordQuery.Localized(Messages.InvalidJson), ex);
        }
    }
}
