using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;

namespace WordFinder.Functions;

public sealed class WordsFunction(ILogger<WordsFunction> logger)
{
    /// <summary>
    /// GET /api/words?pattern=...&amp;letters=...&amp;minValue=...&amp;maxValue=...&amp;limit=...
    /// </summary>
    [Function("words")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "words")] HttpRequestData request)
    {
        var query = System.Web.HttpUtility.ParseQueryString(request.Url.Query);

        try
        {
            WordQuery.Request parsed = WordQuery.Parse(
                query["pattern"], query["letters"], query["minValue"], query["maxValue"], query["limit"]);
            WordQuery.Result result = WordQuery.Run(parsed);
            return await Json(request, HttpStatusCode.OK, result);
        }
        catch (WordQuery.BadRequestException ex)
        {
            return await Json(request, HttpStatusCode.BadRequest, new { error = ex.Message });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Word search failed for pattern {Pattern}", query["pattern"]);
            return await Json(request, HttpStatusCode.InternalServerError, new { error = "The search failed." });
        }
    }

    private static async Task<HttpResponseData> Json<T>(HttpRequestData request, HttpStatusCode status, T body)
    {
        HttpResponseData response = request.CreateResponse();
        response.Headers.Add("Cache-Control", status == HttpStatusCode.OK ? "public, max-age=3600" : "no-store");
        await response.WriteAsJsonAsync(body);
        response.StatusCode = status;
        return response;
    }
}
