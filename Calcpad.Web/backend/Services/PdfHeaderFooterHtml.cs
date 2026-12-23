using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Calcpad.Highlighter.HtmlComment;

namespace Calcpad.Server.Services
{
    /// <summary>A report page's size in points.</summary>
    public readonly record struct PdfPageSize(double Width, double Height);

    public sealed record PdfOverlay(string Css, string Body);

    /// <summary>
    /// Builds the page that custom headers and footers are printed from: one page-sized
    /// box per report page, stamped onto the report afterwards.
    /// </summary>
    public static class PdfHeaderFooterHtml
    {
        public static bool IsCustom(PdfBandDto? band) => band?.Items is not null;

        public static bool HasCustomBand(PdfSettingsDto options) =>
            IsCustom(options.Header) || IsCustom(options.Footer);

        /// <summary>Expands <c>{{fields}}</c> in one pass. The result is plain text, not HTML.</summary>
        public static string Substitute(string text, PdfSettingsDto options, int page, int pages, DateTime now) =>
            PdfFields.Field.Replace(text, match =>
                Resolve(match.Groups["name"].Value, match.Groups["format"].Value, options, page, pages, now)
                ?? match.Value);

        private static string? Resolve(string name, string format, PdfSettingsDto options, int page, int pages, DateTime now)
        {
            if (Is(name, "page")) return page.ToString(CultureInfo.InvariantCulture);
            if (Is(name, "pages")) return pages.ToString(CultureInfo.InvariantCulture);
            if (Is(name, "date")) return FormatDate(now, format, options.DateTimeFormat);

            if (options.Properties is { } properties && properties.TryGetValue(name, out var value))
            {
                var isDate = Is(name, "createdAt") || Is(name, "lastUpdatedAt") || Is(name, "reviewedAt");
                return isDate && TryParseIso(value, out var date)
                    ? FormatDate(date, format, options.DateTimeFormat)
                    : value;
            }

            return PdfFields.Reserved.Contains(name) ? string.Empty : null;
        }

        private static bool Is(string name, string field) => name.Equals(field, StringComparison.OrdinalIgnoreCase);

        private static bool TryParseIso(string value, out DateTime local)
        {
            local = default;
            if (!Regex.IsMatch(value, @"^\d{4}-\d{2}-\d{2}($|T)")
                || !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed))
                return false;

            local = parsed.LocalDateTime;
            return true;
        }

        private static string FormatDate(DateTime date, string? format, string? fallback)
        {
            foreach (var candidate in new[] { format, fallback })
            {
                if (string.IsNullOrEmpty(candidate))
                    continue;
                try
                {
                    return date.ToString(candidate);
                }
                catch (FormatException)
                {
                }
            }
            return date.ToString("g");
        }

        public static PdfOverlay Build(PdfSettingsDto options, IReadOnlyList<PdfPageSize> pages, DateTime now)
        {
            var sizes = pages.Distinct().ToList();
            var body = new StringBuilder();

            for (var i = 0; i < pages.Count; i++)
            {
                var size = pages[i];
                body.Append("<div class=\"cpd-pdf-page cpd-pdf-s").Append(sizes.IndexOf(size))
                    .Append("\" style=\"width:").Append(Points(size.Width))
                    .Append(";height:").Append(Points(size.Height)).Append("\">");

                if (IsCustom(options.Header))
                {
                    AppendRegion(body, options.Header!, false, options, i + 1, pages.Count, now);
                    AppendLine(body, options, "header");
                }

                body.Append("<div class=\"cpd-pdf-spacer\"></div>");

                if (IsCustom(options.Footer))
                {
                    AppendRegion(body, options.Footer!, true, options, i + 1, pages.Count, now);
                    AppendLine(body, options, "footer");
                }

                body.Append("</div>");
            }

            return new PdfOverlay(BuildCss(options, sizes), body.ToString());
        }

        private static string BuildCss(PdfSettingsDto options, List<PdfPageSize> sizes)
        {
            var color = options.LineColor is { } hex && PdfSettingsDto.HexColor.IsMatch(hex)
                ? hex.Trim()
                : PdfSettingsDefaults.LineColor;

            var css = new StringBuilder();
            for (var i = 0; i < sizes.Count; i++)
            {
                var size = $"size:{Points(sizes[i].Width)} {Points(sizes[i].Height)};margin:0";
                if (i == 0)
                    css.Append("@page{").Append(size).Append("}\n");
                else
                    css.Append($"@page cpd{i}{{{size}}}\n.cpd-pdf-s{i}{{page:cpd{i}}}\n");
            }

            css.Append("""
                html,body{margin:0!important;padding:0!important;border:0!important;outline:0!important;
                  width:auto!important;min-width:0!important;max-width:none!important;
                  height:auto!important;min-height:0!important;max-height:none!important;
                  display:block!important;position:static!important;overflow:visible!important;
                  background:transparent!important;box-shadow:none!important;filter:none!important;
                  transform:none!important;zoom:1!important;columns:auto!important;direction:ltr!important}
                html>:not(head):not(body),body>:not(.cpd-pdf-page){display:none!important}
                html::before,html::after,body::before,body::after{content:none!important}
                .cpd-pdf-page,.cpd-pdf-region,.cpd-pdf-spacer,.cpd-pdf-row,.cpd-pdf-slot{margin:0!important;padding:0!important;
                  border:0!important;background:transparent!important;box-shadow:none!important;min-width:0!important;max-width:none!important;direction:ltr!important}
                .cpd-pdf-page{display:flex!important;flex-direction:column!important;position:relative!important;
                  overflow:hidden!important;break-inside:avoid!important}
                .cpd-pdf-page+.cpd-pdf-page{break-before:page!important}
                .cpd-pdf-region{display:flex!important;flex-direction:column!important;flex:none!important}
                .cpd-pdf-spacer{flex:1 1 0!important}
                .cpd-pdf-header,.cpd-pdf-footer{position:static!important;display:flex!important;flex-direction:column!important;
                  flex:none!important;box-sizing:border-box!important;margin:0!important;width:auto!important;
                  min-width:0!important;max-width:none!important}
                .cpd-pdf-footer{justify-content:flex-end!important}
                .cpd-pdf-row{display:grid!important;column-gap:8pt;align-items:start;container-type:inline-size}
                .cpd-pdf-slot{display:flex!important;flex-direction:column!important}
                .cpd-pdf-left{align-items:flex-start;text-align:left}
                .cpd-pdf-middle{align-items:center;text-align:center}
                .cpd-pdf-right{align-items:flex-end;text-align:right}
                :where(.cpd-pdf-header,.cpd-pdf-footer){color:#4d4d4d;
                  font:8pt/1.25 'Segoe UI','Segoe WP',Helvetica,Arial,'Microsoft YaHei','PingFang SC','Noto Sans CJK SC','Droid Sans Fallback',sans-serif}
                div:where(.cpd-pdf-header){padding:20pt 0 0}
                div:where(.cpd-pdf-footer){padding:0 0 20pt}
                :where(.cpd-pdf-item){margin:0;padding:0;box-sizing:border-box;max-width:100%;white-space:pre-line;overflow-wrap:break-word}
                :where(.cpd-pdf-absolute){width:max-content}

                """);
            // The page margins place the bands.
            var top = PageMargin(options.MarginTop, PdfSettingsDefaults.MarginTop);
            var right = PageMargin(options.MarginRight, PdfSettingsDefaults.MarginRight);
            var bottom = PageMargin(options.MarginBottom, PdfSettingsDefaults.MarginBottom);
            var left = PageMargin(options.MarginLeft, PdfSettingsDefaults.MarginLeft);
            css.Append($".cpd-pdf-region{{padding:0 {right} 0 {left}!important}}\n")
                .Append($".cpd-pdf-header{{min-height:{top}!important}}\n")
                .Append($".cpd-pdf-footer{{min-height:{bottom}!important}}\n")
                .Append($".cpd-pdf-line{{position:absolute!important;left:{left}!important;right:{right}!important;")
                .Append("height:0!important;margin:0!important;padding:0!important;border:0!important;border-top:.5pt solid ")
                .Append(color).Append("!important}\n")
                // Script moves a line further in when its band's content reaches it.
                .Append(".cpd-pdf-line-header{top:44.75pt}\n.cpd-pdf-line-footer{bottom:44.75pt}\n");
            return css.ToString();
        }

        private static string PageMargin(string? value, string fallback) =>
            Points(PdfGeneratorService.PageMarginPoints(value, fallback));

        private static void AppendLine(StringBuilder html, PdfSettingsDto options, string side)
        {
            var mode = (options.HeaderFooterLines ?? PdfSettingsDefaults.HeaderFooterLines).ToLowerInvariant();
            if (mode != "both" && mode != side)
                return;

            html.Append("<div class=\"cpd-pdf-line cpd-pdf-line-").Append(side).Append("\"></div>");
        }

        private static void AppendRegion(StringBuilder html, PdfBandDto band, bool footer,
            PdfSettingsDto options, int page, int pages, DateTime now)
        {
            var style = new StringBuilder();
            AddStyle(style, "padding-top", Length(band.PaddingTop));
            AddStyle(style, "padding-right", Length(band.PaddingRight));
            AddStyle(style, "padding-bottom", Length(band.PaddingBottom));
            AddStyle(style, "padding-left", Length(band.PaddingLeft));

            html.Append("<div class=\"cpd-pdf-region\">");
            OpenDiv(html, footer ? "cpd-pdf-footer" : "cpd-pdf-header", band.Style, style);

            var items = band.Items!;
            var left = items.Where(i => Slot(i) == "left").ToList();
            var middle = items.Where(i => Slot(i) == "middle").ToList();
            var right = items.Where(i => Slot(i) == "right").ToList();

            if (left.Count + middle.Count + right.Count > 0)
            {
                var sides = left.Count > 0 || right.Count > 0;
                // Equal side columns keep the middle slot centred.
                var columns = middle.Count > 0
                    ? sides ? "minmax(0,1fr) fit-content(50%) minmax(0,1fr)" : "minmax(0,1fr)"
                    : left.Count > 0 && right.Count > 0 ? "auto auto;justify-content:space-between" : "minmax(0,1fr)";
                html.Append("<div class=\"cpd-pdf-row\" style=\"grid-template-columns:").Append(columns).Append("\">");

                var centred = middle.Count > 0 && sides;
                var pair = middle.Count == 0 && left.Count > 0 && right.Count > 0;
                foreach (var (name, slot, column) in new[] { ("left", left, 1), ("middle", middle, 2), ("right", right, centred ? 3 : 2) })
                {
                    if (slot.Count == 0)
                        continue;

                    html.Append("<div class=\"cpd-pdf-slot cpd-pdf-").Append(name)
                        .Append("\" style=\"grid-row:1;grid-column:").Append(centred || pair ? column : 1).Append("\">");
                    foreach (var item in slot)
                        AppendItem(html, item, false, options, page, pages, now);
                    html.Append("</div>");
                }

                html.Append("</div>");
            }

            foreach (var item in items.Where(i => Slot(i) == "absolute"))
                AppendItem(html, item, true, options, page, pages, now);

            html.Append("</div></div>");
        }

        private static string Slot(PdfItemDto item) => item.Position?.ToLowerInvariant() switch
        {
            "middle" => "middle",
            "right" => "right",
            "absolute" => "absolute",
            _ => "left"
        };

        private static void AppendItem(StringBuilder html, PdfItemDto item, bool absolute,
            PdfSettingsDto options, int page, int pages, DateTime now)
        {
            var align = item.Align?.ToLowerInvariant() switch
            {
                "left" => "left",
                "center" => "center",
                "right" => "right",
                _ => null
            };
            var wrap = item.Wrap ?? true;
            var style = new StringBuilder();

            if (absolute)
            {
                AddStyle(style, "position", "absolute");
                AddStyle(style, "left", LengthOrPercent(item.X) ?? "0");
                AddStyle(style, "top", LengthOrPercent(item.Y) ?? "0");
                // 'translate' rather than 'transform', which a class may be using.
                AddStyle(style, "translate", align switch { "center" => "-50% 0", "right" => "-100% 0", _ => null });
                AddStyle(style, "text-align", align);
            }
            else if (align is not null)
            {
                AddStyle(style, "align-self", align switch { "center" => "center", "right" => "flex-end", _ => "flex-start" });
                AddStyle(style, "text-align", align);
            }

            if (!wrap)
            {
                AddStyle(style, "white-space", "pre");
                AddStyle(style, "max-width", "none");
            }
            else if (LengthOrPercent(item.MaxWidth) is { } maxWidth)
            {
                // A slot item's percentage is of the band's content width.
                AddStyle(style, "max-width", !absolute && maxWidth.EndsWith('%') ? maxWidth[..^1] + "cqw" : maxWidth);
            }

            OpenDiv(html, absolute ? "cpd-pdf-item cpd-pdf-absolute" : "cpd-pdf-item", item.Style, style);
            var text = Substitute(item.Text ?? string.Empty, options, page, pages, now).ReplaceLineEndings("\n");
            html.Append(WebUtility.HtmlEncode(text)).Append("</div>");
        }

        private static void OpenDiv(StringBuilder html, string classes, string? userClasses, StringBuilder style)
        {
            html.Append("<div class=\"").Append(classes);
            foreach (var token in PdfFields.ClassTokens(userClasses).Where(PdfFields.IsClassName))
                html.Append(' ').Append(WebUtility.HtmlEncode(token));
            html.Append('"');
            if (style.Length > 0)
                html.Append(" style=\"").Append(WebUtility.HtmlEncode(style.ToString())).Append('"');
            html.Append('>');
        }

        private static void AddStyle(StringBuilder style, string name, string? value)
        {
            if (value is not null)
                style.Append(name).Append(':').Append(value).Append(';');
        }

        private static string? Length(string? value) => PdfFields.IsLength(value) ? value : null;

        private static string? LengthOrPercent(string? value) => PdfFields.IsLengthOrPercent(value) ? value : null;

        private static string Points(double value) => value.ToString("0.####", CultureInfo.InvariantCulture) + "pt";
    }
}
