using System;
using System.Globalization;
using System.Linq;
using Microsoft.AspNetCore.Builder;

namespace Calcpad.Server.Services
{
    /// <summary>Sets CurrentUICulture from Accept-Language; CurrentCulture (math/output numbers) is left alone.</summary>
    public static class UiCultureMiddleware
    {
        private static readonly string[] Supported =
            ["en", "bg", "cs", "de", "es", "fr", "it", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh", "zh-Hant"];

        public static IApplicationBuilder UseUiCulture(this IApplicationBuilder app) =>
            app.Use(async (context, next) =>
            {
                var culture = Match(context.Request.Headers.AcceptLanguage.ToString());
                if (culture is null)
                {
                    await next();
                    return;
                }

                var previous = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = culture;
                try
                {
                    await next();
                }
                finally
                {
                    CultureInfo.CurrentUICulture = previous;
                }
            });

        internal static CultureInfo? Match(string header)
        {
            var candidates = header
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select((part, index) =>
                {
                    var pieces = part.Split(';', StringSplitOptions.TrimEntries);
                    return (Tag: pieces[0].Trim(), Quality: TryParseQuality(pieces, out var quality) ? quality : 0, Index: index);
                })
                .Where(candidate => candidate.Quality > 0)
                .OrderByDescending(candidate => candidate.Quality)
                .ThenBy(candidate => candidate.Index);
            foreach (var candidate in candidates)
            {
                var culture = MatchTag(candidate.Tag);
                if (culture is not null)
                    return culture;
            }
            return null;
        }

        private static bool TryParseQuality(string[] pieces, out double quality)
        {
            quality = 1;
            for (var index = 1; index < pieces.Length; index++)
            {
                var parameter = pieces[index];
                var separator = parameter.IndexOf('=');
                if (separator < 0)
                {
                    if (!parameter.Equals("q", StringComparison.OrdinalIgnoreCase)) continue;
                    quality = 0;
                    return false;
                }
                var name = parameter[..separator].Trim();
                if (!name.Equals("q", StringComparison.OrdinalIgnoreCase)) continue;
                return TryParseQValue(parameter[(separator + 1)..].Trim(), out quality);
            }
            return true;
        }

        private static bool TryParseQValue(string value, out double quality)
        {
            quality = 0;
            var separator = value.IndexOf('.');
            var whole = separator < 0 ? value : value[..separator];
            var fraction = separator < 0 ? string.Empty : value[(separator + 1)..];
            if (whole is not ("0" or "1") || fraction.Length > 3)
                return false;
            foreach (var digit in fraction)
                if (digit is < '0' or > '9')
                    return false;
            if (whole == "1")
            {
                if (fraction.Any(digit => digit != '0'))
                    return false;
                quality = 1;
                return true;
            }
            quality = fraction.Length == 0 ? 0 : double.Parse("0." + fraction, CultureInfo.InvariantCulture);
            return true;
        }

        private static CultureInfo? MatchTag(string tag)
        {
            if (tag.Length == 0 || tag == "*") return null;
            var normalized = tag.Replace('_', '-');
            var lower = normalized.ToLowerInvariant();
            if (lower == "zh" || lower.StartsWith("zh-", StringComparison.Ordinal))
            {
                var simplified = lower.Contains("-hans", StringComparison.Ordinal);
                var traditional = lower.Contains("-hant", StringComparison.Ordinal)
                    || (!simplified && (lower.Contains("-tw", StringComparison.Ordinal)
                        || lower.Contains("-hk", StringComparison.Ordinal)
                        || lower.Contains("-mo", StringComparison.Ordinal)));
                return CultureInfo.GetCultureInfo(traditional ? "zh-Hant" : "zh");
            }
            // Bare "pt" is ambiguous (Portugal vs Brazil); require an explicit pt-BR tag.
            if (lower == "pt" || lower.StartsWith("pt-", StringComparison.Ordinal))
            {
                if (lower == "pt-br" || lower.StartsWith("pt-br-", StringComparison.Ordinal))
                    return CultureInfo.GetCultureInfo("pt-BR");
                return null;
            }
            var match = Supported.FirstOrDefault(candidate =>
                string.Equals(normalized, candidate, StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith(candidate + "-", StringComparison.OrdinalIgnoreCase));
            return match is null ? null : CultureInfo.GetCultureInfo(match);
        }
    }
}
