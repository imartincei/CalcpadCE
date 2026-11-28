using Calcpad.Server.Services;

namespace Calcpad.Tests;

/// <summary>
/// The server follows the same locale rules as the frontend: exact tags and language
/// variants select a catalog; Chinese script/region selects Simplified or Traditional;
/// bare "pt" and "pt-PT" remain unsupported.
/// </summary>
public class UiCultureMiddlewareTests
{
    [Theory]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("pt_BR", "pt-BR")]
    [InlineData("pt-br", "pt-BR")]
    [InlineData("pt-BR-x", "pt-BR")]
    [InlineData("zh-CN", "zh")]
    [InlineData("zh_Hans", "zh")]
    [InlineData("zh-TW", "zh-Hant")]
    [InlineData("zh_HK", "zh-Hant")]
    [InlineData("zh-Hant", "zh-Hant")]
    [InlineData("zh-Hans-HK", "zh")]
    [InlineData("zh-Hans-TW", "zh")]
    [InlineData("zh-Hant-HK", "zh-Hant")]
    [InlineData("en-US", "en")]
    [InlineData("bg-BG", "bg")]
    [InlineData("cs-CZ", "cs")]
    [InlineData("de-AT", "de")]
    [InlineData("es-419", "es")]
    [InlineData("fr-CA", "fr")]
    [InlineData("it-IT", "it")]
    [InlineData("ja-JP", "ja")]
    [InlineData("ko-KR", "ko")]
    [InlineData("pl-PL", "pl")]
    [InlineData("ru-RU", "ru")]
    [InlineData("tr-TR", "tr")]
    [InlineData("pt-PT, pt-BR;q=0.9", "pt-BR")]
    [InlineData("fr-FR, pt-BR;q=0.9", "fr")]
    [InlineData("fr-FR;q=0.1, pt-BR;q=1", "pt-BR")]
    [InlineData("fr;q=0, pt-BR;q=1", "pt-BR")]
    [InlineData("de;q=0.2, fr;q=0.9", "fr")]
    [InlineData("pt-BR;q=0.5, fr;q=0.5", "pt-BR")]
    [InlineData("pt-BR;Q=0.4, fr;q=0.8", "fr")]
    [InlineData("fr;q=1.000, pt-BR;q=0.9", "fr")]
    [InlineData("fr;q=0.123, pt-BR;q=0.12", "fr")]
    [InlineData("fr;q=1.5, pt-BR;q=0.9", "pt-BR")]
    [InlineData("fr;q=invalid, pt-BR;q=0.9", "pt-BR")]
    [InlineData("fr;q=1.001, pt-BR;q=0.9", "pt-BR")]
    [InlineData("fr;q=0.1234, pt-BR;q=0.5", "pt-BR")]
    [InlineData("fr;q=, pt-BR;q=0.9", "pt-BR")]
    [InlineData("fr;q, pt-BR;q=0.9", "pt-BR")]
    public void Match_SelectsSupportedLocale(string header, string expected)
    {
        Assert.Equal(expected, UiCultureMiddleware.Match(header)?.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("*")]
    [InlineData("pt")]
    [InlineData("pt-PT")]
    [InlineData("qps-ploc")]
    [InlineData("pt-PT, qps-ploc")]
    [InlineData("fr;q=0, pt-BR;q=0")]
    [InlineData("fr;q=0, *;q=1")]
    [InlineData("fr;q=1.5, pt-PT")]
    [InlineData("fr;q=invalid, *")]
    public void Match_LeavesAmbiguousOrUnsupportedTagsUnset(string header)
    {
        Assert.Null(UiCultureMiddleware.Match(header));
    }
}
