using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Scrabble.Definition;

namespace WordFinder.Functions;

/// <summary>
/// GET /api/dictionaries: <c>{ "LOC5": { "A": 11, "B": 2, ..., "?": 2 } }</c>, each dictionary name with the
/// stone count of every letter in its bag. <c>"?"</c> is the number of blanks (left out when the bag has none).
/// </summary>
public sealed class DictionariesFunction
{
    private static readonly Dictionary<string, Dictionary<string, uint>> Catalog = DictionaryCatalog.ByName.ToDictionary(
        entry => entry.Key,
        entry => Counts(DictionaryCatalog.BagFor(entry.Value)));

    [Function("dictionaries")]
    public IActionResult Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "dictionaries")] HttpRequest request)
    {
        request.HttpContext.Response.Headers.CacheControl = "public, max-age=3600";
        return new JsonResult(Catalog);
    }

    private static Dictionary<string, uint> Counts(LetterBag bag)
    {
        Dictionary<string, uint> counts = bag.Letters.ToDictionary(letter => letter.Key.ToString(), letter => letter.Value.Count);
        if (bag.Jokers > 0)
        {
            counts[WordQuery.BlankKey] = bag.Jokers;
        }

        return counts;
    }
}
