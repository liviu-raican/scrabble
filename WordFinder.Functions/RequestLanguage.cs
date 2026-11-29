using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace WordFinder.Functions;

/// <summary>
/// Picks the language of error messages from the request's standard <c>Accept-Language</c> header
/// (e.g. <c>ro</c>, <c>fr-FR</c>, <c>ro-RO,ro;q=0.9,en;q=0.8</c>). Supported: English (default), Romanian, French.
/// </summary>
public static class RequestLanguage
{
    public const string Default = "en";

    public static readonly IReadOnlyList<string> Supported = [Default, "ro", "fr"];

    /// <summary>The best supported language for an <c>Accept-Language</c> value, by quality; English when none matches.</summary>
    public static string Choose(string? acceptLanguage)
    {
        if (string.IsNullOrWhiteSpace(acceptLanguage))
        {
            return Default;
        }

        var candidates = acceptLanguage.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select((entry, index) =>
            {
                string[] parts = entry.Split(';', StringSplitOptions.TrimEntries);
                double quality = 1;
                foreach (string parameter in parts.Skip(1))
                {
                    if (parameter.StartsWith("q=", StringComparison.OrdinalIgnoreCase)
                        && double.TryParse(parameter[2..], NumberStyles.Float, CultureInfo.InvariantCulture, out double q))
                    {
                        quality = q;
                    }
                }

                string language = parts[0].Split('-', '_')[0].ToLowerInvariant();
                return (language, quality, index);
            })
            .Where(candidate => candidate.quality > 0)
            .OrderByDescending(candidate => candidate.quality)
            .ThenBy(candidate => candidate.index);

        foreach (var (language, _, _) in candidates)
        {
            if (Supported.Contains(language))
            {
                return language;
            }
        }

        return Default;
    }

    /// <summary>
    /// Sets the current (UI) culture for the rest of this request, so the libraries' resource-based messages come out
    /// in the chosen language, and echoes it in <c>Content-Language</c>.
    /// </summary>
    public static void Apply(HttpRequest request)
    {
        string language = Choose(request.Headers.AcceptLanguage.ToString());
        CultureInfo culture = CultureInfo.GetCultureInfo(language);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;

        request.HttpContext.Response.Headers.ContentLanguage = language;
        request.HttpContext.Response.Headers.Vary = "Accept-Language";
    }
}
