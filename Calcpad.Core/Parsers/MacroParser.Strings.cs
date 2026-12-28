using System;
using System.Collections.Generic;

namespace Calcpad.Core
{
    public partial class MacroParser
    {
        private readonly HashSet<string> _strings = new(StringComparer.Ordinal);
        private readonly HashSet<string> _warned = new(StringComparer.Ordinal);
        private readonly List<string> _newStrings = [];
        private readonly List<(string Message, string Name)> _warnings = [];
        private const string StringNameWarningCode = "CPD-3213";

        // A string assignment keeps its target as written and expands only the right-hand side
        private Mapped ApplyLine(ReadOnlySpan<char> line, Origins origins, HashSet<string> currentlyExpanding, List<string> expanded)
        {
            if (_macroCalls.Mode != MacroCallMode.Off)
            {
                if (StringSyntax.TryReadDataTarget(line, out var dataName) && !_macros.ContainsKey(dataName))
                    RegisterString(dataName);
                else if (StringSyntax.TryReadUiTarget(line, out var uiName, out var body) && !_macros.ContainsKey(uiName))
                {
                    RegisterString(uiName);
                    if (StringSyntax.SplitTopLevel(line[body..].ToString(), ';').Count > 1)
                        return new(line.ToString(), origins);

                    var tail = ApplyLine(line[body..], origins.Slice(body), currentlyExpanding, expanded);
                    var ui = new MappedBuilder(line.Length + 16, Debug);
                    ui.Append(line[..body], origins);
                    ui.Append(tail);
                    return ui.ToMapped();
                }
            }
            if (_macroCalls.Mode != MacroCallMode.Off &&
                StringSyntax.TryReadAssignmentTarget(line, out var name, out var rhs) &&
                !_macros.ContainsKey(name))
            {
                var rhsOrigins = origins.Slice(rhs);
                var temp = expanded is null ? null : new List<string>();
                var value = ParsesMacroCalls
                    ? ApplyMacros(line[rhs..], rhsOrigins, currentlyExpanding, temp, line[..rhs])
                    : new Mapped(line[rhs..].ToString(), rhsOrigins);

                var check = value.Text.AsSpan();
                var marker = check.IndexOf(FieldsMarker);
                if (marker >= 0)
                    check = check[..marker];

                var isString = StringSyntax.IsStringExpression(check, 0, _strings.Contains);
                if (isString || !EndsWithMacro(name))
                {
                    if (isString)
                        RegisterString(name);

                    if (temp is not null)
                        expanded.AddRange(temp);

                    var sb = new MappedBuilder(line.Length + 16, Debug);
                    sb.Append(line[..rhs], origins);
                    sb.Append(value);
                    return sb.ToMapped();
                }
            }
            return ParsesMacroCalls
                ? ApplyMacros(line, origins, currentlyExpanding, expanded)
                : new(line.ToString(), origins);
        }

        private bool EndsWithMacro(string name)
        {
            for (var j = 1; j < name.Length; ++j)
                if (_macros.ContainsKey(name[j..]))
                    return true;

            return false;
        }

        private void RegisterString(string name)
        {
            if (StringCalculator.IsFunction(name))
                throw Exceptions.StringNameIsFunction(name);

            if (!_strings.Add(name))
                return;

            _newStrings.Add(name);
            foreach (var macro in _macros.Keys)
                if (macro.Length < name.Length && name.EndsWith(macro, StringComparison.Ordinal))
                    WarnEndsWithMacro(name, macro, false);
        }

        private void WarnEndsWithMacro(string name, string macro, bool isParameter)
        {
            if (!_warned.Add($"{name}\0{macro}\0{isParameter}"))
                return;

            _warnings.Add((string.Format(
                isParameter ? Messages.String_name_0_ends_with_macro_parameter_1 : Messages.String_name_0_ends_with_macro_1,
                name, macro), name));
        }

        private static int FindName(ReadOnlySpan<char> line, string name)
        {
            for (var from = 0; from < line.Length;)
            {
                var i = line[from..].IndexOf(name, StringComparison.Ordinal);
                if (i < 0)
                    return -1;

                i += from;
                if (i == 0 || !StringSyntax.IsNameChar(line[i - 1]))
                    return i;

                from = i + 1;
            }
            return -1;
        }

        private bool BodyHasStringAssignment(string text)
        {
            foreach (var line in text.AsSpan().EnumerateLines())
                if (StringSyntax.TryReadDeclaredName(line, out var name) && !_macros.ContainsKey(name))
                    return true;

            return false;
        }

        private Mapped ApplyBody(Mapped body, HashSet<string> currentlyExpanding, List<string> expanded)
        {
            if (_macroCalls.Mode == MacroCallMode.Off || !BodyHasStringAssignment(body.Text))
                return ApplyMacros(body.Text, body.Origins, currentlyExpanding, expanded);

            var text = body.Text;
            var sb = new MappedBuilder(text.Length + 64, Debug);
            for (var i = 0; i < text.Length;)
            {
                var n = text.AsSpan(i).IndexOfAny('\r', '\n');
                var end = n < 0 ? text.Length : i + n;
                sb.Append(ApplyLine(text.AsSpan(i, end - i), body.Origins.Slice(i), currentlyExpanding, expanded));
                i = end;
                if (i >= text.Length)
                    break;

                var length = text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
                sb.Append(text.AsSpan(i, length), body.Origins.Slice(i));
                i += length;
            }
            return sb.ToMapped();
        }
    }
}
