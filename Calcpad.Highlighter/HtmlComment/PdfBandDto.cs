using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Calcpad.Core;

namespace Calcpad.Highlighter.HtmlComment
{
    public enum PdfBandKey
    {
        Style,
        PaddingTop,
        PaddingRight,
        PaddingBottom,
        PaddingLeft,
        Items
    }

    public enum PdfItemKey
    {
        Text,
        Position,
        X,
        Y,
        Align,
        Wrap,
        MaxWidth,
        Style
    }

    /// <summary>
    /// The <c>header</c> or <c>footer</c> object of the PDF settings. Binding never throws:
    /// bad values are left null and reported by <c>Validate</c>.
    /// </summary>
    public sealed class PdfBandDto : DirectiveDto<PdfBandDto, PdfBandKey>
    {
        public string Style { get; set; }
        public string PaddingTop { get; set; }
        public string PaddingRight { get; set; }
        public string PaddingBottom { get; set; }
        public string PaddingLeft { get; set; }

        /// <summary>Null unless the band is custom.</summary>
        public List<PdfItemDto> Items { get; set; }

        /// <summary>The key this band sits under, used to prefix messages.</summary>
        [JsonIgnore]
        public string Path { get; set; } = "header";

        internal List<(string Name, string Problem)> Problems { get; } = new();

        internal static PdfBandDto Read(JsonElement element)
        {
            var band = new PdfBandDto();
            if (element.ValueKind != JsonValueKind.Object)
            {
                band.Problems.Add((null, "must be an object"));
                return band;
            }

            foreach (var prop in element.EnumerateObject())
            {
                if (!Enum.TryParse<PdfBandKey>(prop.Name, true, out var key) || !KnownKeys.Contains(prop.Name))
                {
                    band.Problems.Add((prop.Name, "is not a recognized PDF setting"));
                    continue;
                }

                if (key == PdfBandKey.Items)
                {
                    band.ReadItems(prop.Value);
                    continue;
                }

                var text = PdfJson.String(prop.Value, prop.Name, band.Problems);
                switch (key)
                {
                    case PdfBandKey.Style: band.Style = text; break;
                    case PdfBandKey.PaddingTop: band.PaddingTop = text; break;
                    case PdfBandKey.PaddingRight: band.PaddingRight = text; break;
                    case PdfBandKey.PaddingBottom: band.PaddingBottom = text; break;
                    case PdfBandKey.PaddingLeft: band.PaddingLeft = text; break;
                }
            }

            return band;
        }

        private void ReadItems(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Null)
                return;

            if (element.ValueKind != JsonValueKind.Array)
            {
                Problems.Add(("items", "must be an array"));
                return;
            }

            Items = new();
            var index = 0;
            foreach (var item in element.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                    Items.Add(PdfItemDto.Read(item, index));
                else
                    Problems.Add(($"items[{index}]", "must be an object"));
                index++;
            }
        }

        protected override void Validate(List<DirectiveError<PdfBandKey>> errors)
        {
            foreach (var (name, problem) in Problems)
                errors.Add(new(default, $"'{(name is null ? Path : $"{Path}.{name}")}' {problem}"));

            CheckLength(errors, PdfBandKey.PaddingTop, "paddingTop", PaddingTop);
            CheckLength(errors, PdfBandKey.PaddingRight, "paddingRight", PaddingRight);
            CheckLength(errors, PdfBandKey.PaddingBottom, "paddingBottom", PaddingBottom);
            CheckLength(errors, PdfBandKey.PaddingLeft, "paddingLeft", PaddingLeft);

            if (!PdfFields.ClassTokens(Style).All(PdfFields.IsClassName))
                errors.Add(new(PdfBandKey.Style, $"'{Path}.style' must hold CSS class names separated by spaces"));

            foreach (var item in Items ?? new())
            {
                item.Path = $"{Path}.items[{item.Index}]";
                foreach (var error in item.Validate())
                    errors.Add(new(PdfBandKey.Items, error.Message));
            }
        }

        private void CheckLength(List<DirectiveError<PdfBandKey>> errors, PdfBandKey key, string name, string value)
        {
            if (value is not null && !PdfFields.IsLength(value))
                errors.Add(new(key, $"'{Path}.{name}' must be a length with a unit, e.g. 2cm, 0.5in, or 12mm"));
        }
    }

    public sealed class PdfItemDto : DirectiveDto<PdfItemDto, PdfItemKey>
    {
        private static readonly string[] Positions = { "left", "middle", "right", "absolute" };
        private static readonly string[] Alignments = { "left", "center", "right" };

        public string Text { get; set; }
        public string Position { get; set; }
        public string X { get; set; }
        public string Y { get; set; }
        public string Align { get; set; }
        public bool? Wrap { get; set; }
        public string MaxWidth { get; set; }
        public string Style { get; set; }

        [JsonIgnore]
        public string Path { get; set; } = "item";

        /// <summary>Position in the written array, counting skipped entries.</summary>
        [JsonIgnore]
        public int Index { get; set; }

        internal List<(string Name, string Problem)> Problems { get; } = new();

        internal static PdfItemDto Read(JsonElement element, int index)
        {
            var item = new PdfItemDto { Index = index };
            foreach (var prop in element.EnumerateObject())
            {
                if (!Enum.TryParse<PdfItemKey>(prop.Name, true, out var key) || !KnownKeys.Contains(prop.Name))
                {
                    item.Problems.Add((prop.Name, "is not a recognized PDF setting"));
                    continue;
                }

                if (key == PdfItemKey.Wrap)
                {
                    if (prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        item.Wrap = prop.Value.GetBoolean();
                    else if (prop.Value.ValueKind != JsonValueKind.Null)
                        item.Problems.Add((prop.Name, "must be true or false"));
                    continue;
                }

                var text = PdfJson.String(prop.Value, prop.Name, item.Problems);
                switch (key)
                {
                    case PdfItemKey.Text: item.Text = text; break;
                    case PdfItemKey.Position: item.Position = text; break;
                    case PdfItemKey.X: item.X = text; break;
                    case PdfItemKey.Y: item.Y = text; break;
                    case PdfItemKey.Align: item.Align = text; break;
                    case PdfItemKey.MaxWidth: item.MaxWidth = text; break;
                    case PdfItemKey.Style: item.Style = text; break;
                }
            }

            return item;
        }

        protected override void Validate(List<DirectiveError<PdfItemKey>> errors)
        {
            foreach (var (name, problem) in Problems)
                errors.Add(new(default, $"'{Path}.{name}' {problem}"));

            CheckOneOf(errors, PdfItemKey.Position, "position", Position, Positions);
            CheckOneOf(errors, PdfItemKey.Align, "align", Align, Alignments);
            CheckLength(errors, PdfItemKey.X, "x", X);
            CheckLength(errors, PdfItemKey.Y, "y", Y);
            CheckLength(errors, PdfItemKey.MaxWidth, "maxWidth", MaxWidth);

            if (string.Equals(Position, "absolute", StringComparison.OrdinalIgnoreCase))
            {
                if (X is null)
                    errors.Add(new(PdfItemKey.X, $"'{Path}.x' is required for an absolute item"));
                if (Y is null)
                    errors.Add(new(PdfItemKey.Y, $"'{Path}.y' is required for an absolute item"));
            }

            if (!PdfFields.ClassTokens(Style).All(PdfFields.IsClassName))
                errors.Add(new(PdfItemKey.Style, $"'{Path}.style' must hold CSS class names separated by spaces"));
        }

        private void CheckOneOf(List<DirectiveError<PdfItemKey>> errors, PdfItemKey key, string name, string value, string[] allowed)
        {
            if (value is not null && !allowed.Contains(value, StringComparer.OrdinalIgnoreCase))
                errors.Add(new(key, $"'{Path}.{name}' must be one of: {string.Join(", ", allowed)}"));
        }

        private void CheckLength(List<DirectiveError<PdfItemKey>> errors, PdfItemKey key, string name, string value)
        {
            if (value is not null && !PdfFields.IsLengthOrPercent(value))
                errors.Add(new(key, $"'{Path}.{name}' must be a length with a unit or a percentage, e.g. 2cm or 50%"));
        }
    }

    /// <summary>The <c>properties</c> object: names to strings, matched ignoring case.</summary>
    public sealed class PdfProperties : Dictionary<string, string>
    {
        public PdfProperties() : base(StringComparer.OrdinalIgnoreCase) { }

        internal List<string> Problems { get; } = new();

        internal static PdfProperties Read(JsonElement element)
        {
            var properties = new PdfProperties();
            if (element.ValueKind != JsonValueKind.Object)
            {
                properties.Problems.Add("'properties' must be an object");
                return properties;
            }

            foreach (var prop in element.EnumerateObject())
            {
                switch (prop.Value.ValueKind)
                {
                    case JsonValueKind.String:
                        properties[prop.Name] = prop.Value.GetString();
                        break;
                    case JsonValueKind.Number:
                    case JsonValueKind.True:
                    case JsonValueKind.False:
                        properties[prop.Name] = prop.Value.GetRawText();
                        break;
                    case JsonValueKind.Null:
                        properties[prop.Name] = string.Empty;
                        break;
                    default:
                        properties.Problems.Add($"'properties.{prop.Name}' must be a string, number, or boolean");
                        break;
                }
            }

            return properties;
        }
    }

    internal static class PdfJson
    {
        internal static string String(JsonElement value, string name, List<(string, string)> problems)
        {
            if (value.ValueKind == JsonValueKind.String)
                return value.GetString();

            if (value.ValueKind != JsonValueKind.Null)
                problems.Add((name, "must be a string"));
            return null;
        }
    }

    internal sealed class PdfBandConverter : JsonConverter<PdfBandDto>
    {
        public override PdfBandDto Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            return PdfBandDto.Read(doc.RootElement);
        }

        public override void Write(Utf8JsonWriter writer, PdfBandDto value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value, options);
    }

    internal sealed class PdfPropertiesConverter : JsonConverter<PdfProperties>
    {
        public override PdfProperties Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            return PdfProperties.Read(doc.RootElement);
        }

        public override void Write(Utf8JsonWriter writer, PdfProperties value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize<Dictionary<string, string>>(writer, value, options);
    }
}
