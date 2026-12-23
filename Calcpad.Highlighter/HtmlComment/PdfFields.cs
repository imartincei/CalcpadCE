using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Calcpad.Highlighter.HtmlComment
{
    /// <summary>Syntax of custom PDF header and footer values, shared by the linter and the export.</summary>
    public static class PdfFields
    {
        public static readonly IReadOnlySet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "page", "pages", "date", "fileName", "title", "project", "author", "createdAt",
            "lastUpdatedBy", "lastUpdatedAt", "reviewedBy", "reviewedAt", "programVersion"
        };

        /// <summary><c>{{name}}</c> or <c>{{name:format}}</c>.</summary>
        public static readonly Regex Field =
            new(@"\{\{\s*(?<name>[^{}:\s](?:[^{}:]*?[^{}:\s])?)\s*(?::(?<format>[^{}]*))?\}\}", RegexOptions.Compiled);

        private static readonly Regex PropertyName =
            new(@"^[\p{L}\p{N}_.\-]+(?: +[\p{L}\p{N}_.\-]+)*\z", RegexOptions.Compiled);

        private static readonly Regex ClassName = new(@"^-?[A-Za-z_][A-Za-z0-9_\-]*\z", RegexOptions.Compiled);

        // A bare number is rejected: the export reads it as px, which is rarely meant.
        private static readonly Regex Length =
            new(@"^[0-9]*\.?[0-9]+(cm|mm|in|pt|pc|px)\z", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex LengthOrPercent =
            new(@"^[0-9]*\.?[0-9]+(cm|mm|in|pt|pc|px|%)\z", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static bool IsPropertyName(string name) => PropertyName.IsMatch(name);

        public static bool IsClassName(string token) => ClassName.IsMatch(token);

        public static string[] ClassTokens(string style) =>
            style?.Split((char[])null, StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();

        public static bool IsLength(string value) => value is not null && Length.IsMatch(value);

        public static bool IsLengthOrPercent(string value) => value is not null && LengthOrPercent.IsMatch(value);
    }
}
