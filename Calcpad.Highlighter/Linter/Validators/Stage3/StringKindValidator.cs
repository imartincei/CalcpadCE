using System;
using System.Collections.Generic;
using System.Linq;
using Calcpad.Core;
using Calcpad.Highlighter.Linter.Helpers;
using Calcpad.Highlighter.Linter.Models;
using Calcpad.Highlighter.Tokenizer.Models;

namespace Calcpad.Highlighter.Linter.Validators.Stage3
{
    /// <summary>
    /// CPD-3216: a name the type tracker knows is a table used as a string, or a known string used as a table.
    /// A name whose kind varies (Various) is left alone.
    /// </summary>
    public class StringKindValidator
    {
        private const string Code = "CPD-3216";

        private static readonly string[] ConditionKeywords = ["#if", "#else if", "#while", "#repeat", "#for"];
        private static readonly string[] ComparisonOperators = ["≡", "≠", "==", "!=", "<", ">", "≤", "≥", "<=", ">="];

        public void Validate(Stage3Context stage3, LinterResult result, TokenizedLineProvider tokenProvider)
        {
            var tracker = stage3.TypeTracker;
            for (var i = 0; i < stage3.Lines.Count; i++)
            {
                if (!tokenProvider.IsCpdMode(i) || stage3.Runtime?.ReportedError(i, Code) == true)
                    continue;

                var line = stage3.Lines[i];
                var trimmed = line.AsSpan().TrimStart();
                VariableInfo Info(string name) => name.EndsWith('$') && tracker.Variables.ContainsKey(name)
                    ? tracker.GetVariableInfoAt(name, i)
                    : null;

                if (trimmed.StartsWith("#write", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith("#append", StringComparison.OrdinalIgnoreCase))
                {
                    CheckWrite(line, i, Info, result);
                    continue;
                }
                if (trimmed.Length > 0 && trimmed[0] == '#' && !IsConditionLine(trimmed))
                    continue;

                CheckElementTarget(line, i, Info, result);
                CheckTokens(line, i, tokenProvider.GetTokensForLine(i), Info, result);
            }
        }

        private static bool IsConditionLine(ReadOnlySpan<char> trimmed)
        {
            foreach (var keyword in ConditionKeywords)
                if (trimmed.StartsWith(keyword, StringComparison.OrdinalIgnoreCase) &&
                    (trimmed.Length == keyword.Length || char.IsWhiteSpace(trimmed[keyword.Length])))
                    return true;

            return false;
        }

        private static void CheckWrite(string line, int row, Func<string, VariableInfo> info, LinterResult result)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !parts[1].EndsWith('$'))
                return;

            var name = parts[1];
            var start = line.IndexOf(name, line.IndexOf(parts[0], StringComparison.Ordinal) + parts[0].Length, StringComparison.Ordinal);
            var type = StringSyntax.ReadTypeOption(line);
            if (start < 0)
                return;

            if (type == 'X' && KindOf(info, name) == CalcpadType.Table)
                result.AddError(row, start, start + name.Length, Code, TableAsString(name));
            else if (type == 'T' && KindOf(info, name) == CalcpadType.String)
                result.AddError(row, start, start + name.Length, Code, NotATable(name));
        }

        // A table put in a cell: t$(i; j) = table
        private static void CheckElementTarget(string line, int row, Func<string, VariableInfo> info, LinterResult result)
        {
            if (!StringSyntax.TryReadElementTarget(line, out var name, out _, out var rhsStart) || KindOf(info, name) == CalcpadType.Unknown)
                return;

            var end = StringSyntax.ReadStringExpression(line, rhsStart, n => KindOf(info, n) != CalcpadType.Unknown, out _, out _);
            var rhs = line[rhsStart..end];
            if (!StringSyntax.IsTableShape(rhs, n => KindOf(info, n) == CalcpadType.Table))
                return;

            var start = rhsStart + rhs.Length - rhs.TrimStart().Length;
            result.AddError(row, start, rhsStart + rhs.TrimEnd().Length, Code, $"a table cannot be put in a cell of {name}");
        }

        private static void CheckTokens(string line, int row, List<Token> tokens, Func<string, VariableInfo> info, LinterResult result)
        {
            var targetEnd = StringSyntax.TryReadAssignmentTarget(line, out _, out var rhs) ? rhs : 0;
            var literals = StringSyntax.FindLiterals(line);
            foreach (var token in tokens)
                if (token.Type == TokenType.StringVariable)
                    CheckName(line, row, token, targetEnd, IsInText(line, token.Column, literals), literals, info, result);
                else if (token.Type == TokenType.Function && StringCalculator.ReturnsTable(token.Text) &&
                    IsInText(line, token.Column, literals))
                    CheckTextCall(line, row, token, literals, result);
        }

        // Whether a ' or " text segment is still open at the column
        private static bool IsInText(string line, int column, List<(int Start, int End)> literals)
        {
            var open = '\0';
            for (var i = 0; i < column; i++)
            {
                var literal = open == '\0' ? literals.FindIndex(l => l.Start == i) : -1;
                if (literal >= 0)
                    i = literals[literal].End - 1;
                else if (line[i] is '\'' or '"')
                {
                    if (open == '\0')
                        open = line[i];
                    else if (line[i] == open)
                    {
                        if (i + 1 < column && line[i + 1] == open)
                            i++;
                        else
                            open = '\0';
                    }
                }
            }
            return open != '\0';
        }

        // Text cannot show the table an outermost call returns
        private static void CheckTextCall(string line, int row, Token token, List<(int Start, int End)> literals, LinterResult result)
        {
            var open = line.IndexOf('(', token.EndColumn);
            var close = open < 0 ? -1 : StringSyntax.FindClose(line, open);
            if (close < 0)
                return;

            var (call, argument) = EnclosingCalls(line, token, literals).FirstOrDefault();
            SkipKeyword(line.AsSpan(0, token.Column).TrimEnd(), call, ref argument);
            if (TakesTable(call, argument))
                return;

            result.AddError(row, token.Column, close + 1, Code, TableAsString(line[token.Column..(close + 1)]));
        }

        private static void CheckName(string line, int row, Token token, int targetEnd, bool inText, List<(int Start, int End)> literals,
            Func<string, VariableInfo> info, LinterResult result)
        {
            var type = KindOf(info, token.Text);
            if (type is not (CalcpadType.Table or CalcpadType.String))
                return;

            var before = line.AsSpan(0, token.Column).TrimEnd();
            var after = line.AsSpan(token.EndColumn).TrimStart();
            if (after.Length > 0 && after[0] == '(')
            {
                if (type == CalcpadType.String && !inText &&
                    IsElementIndex(line, line.IndexOf('(', token.EndColumn)))
                    result.AddError(row, token.Column, token.EndColumn, Code, NotATable(token.Text));

                return;
            }
            if (type != CalcpadType.Table || token.Column < targetEnd)
                return;

            var (call, argument) = EnclosingCalls(line, token, literals).FirstOrDefault();
            before = SkipKeyword(before, call, ref argument);
            if (inText && IsWholeArgument(before, after) && TakesTable(call, argument))
                return;

            var used = inText || EndsWithAny(before, ComparisonOperators) || StartsWithAny(after, ComparisonOperators) ||
                before.Length > 0 && before[^1] == '+' || after.Length > 0 && after[0] == '+' ||
                IsWholeScalarArgument(call, before, after);
            if (used)
                result.AddError(row, token.Column, token.EndColumn, Code, TableAsString(token.Text));
        }

        private static CalcpadType KindOf(Func<string, VariableInfo> info, string name) =>
            info(name)?.Type ?? CalcpadType.Unknown;

        // Two arguments between the parentheses at openPos, as in s$(1; 1)
        private static bool IsElementIndex(string line, int openPos)
        {
            var close = StringSyntax.FindClose(line, openPos);
            return close > 0 && StringSyntax.SplitTopLevel(line[(openPos + 1)..close], ';').Count == 2;
        }

        // The text before "name =", with the position of the parameter it names
        private static ReadOnlySpan<char> SkipKeyword(ReadOnlySpan<char> before, string call, scoped ref int argument)
        {
            if (call is null || before.IsEmpty || before[^1] != '=')
                return before;

            var name = before[..^1].TrimEnd();
            var start = name.Length;
            while (start > 0 && StringSyntax.IsNameChar(name[start - 1]))
                --start;

            var index = StringCalculator.IndexOfParameter(call, name[start..]);
            if (index < 0)
                return before;

            argument = index;
            return name[..start].TrimEnd();
        }

        private static bool TakesTable(string call, int argument) =>
            call is "augmentT$" or "stackT$" || argument == 0 && call is not null && StringCalculator.TakesTable(call);

        private static bool IsWholeScalarArgument(string call, ReadOnlySpan<char> before, ReadOnlySpan<char> after) =>
            call is not null && StringCalculator.IsScalar(call) && IsWholeArgument(before, after);

        private static bool IsWholeArgument(ReadOnlySpan<char> before, ReadOnlySpan<char> after) =>
            before.Length > 0 && before[^1] is '(' or ';' &&
            after.Length > 0 && after[0] is ')' or ';';

        // The parentheses open at the token, innermost first, with the argument the token is in
        private static IEnumerable<(string Name, int Argument)> EnclosingCalls(string line, Token token, List<(int Start, int End)> literals)
        {
            var stack = new Stack<(string Name, int Argument)>();
            for (var i = 0; i < token.Column; i++)
            {
                var literal = literals.FindIndex(l => l.Start == i);
                if (literal >= 0)
                {
                    i = literals[literal].End - 1;
                    continue;
                }
                if (line[i] == '(')
                {
                    var end = i;
                    while (end > 0 && line[end - 1] == ' ')
                        --end;

                    var start = end;
                    while (start > 0 && (StringSyntax.IsNameChar(line[start - 1]) || line[start - 1] == '$'))
                        --start;

                    stack.Push((line[start..end], 0));
                }
                else if (line[i] == ')' && stack.Count > 0)
                    stack.Pop();
                else if (line[i] == ';' && stack.Count > 0)
                {
                    var (name, argument) = stack.Pop();
                    stack.Push((name, argument + 1));
                }
            }
            return stack;
        }

        private static bool EndsWithAny(ReadOnlySpan<char> s, string[] values)
        {
            foreach (var v in values)
                if (s.EndsWith(v, StringComparison.Ordinal))
                    return true;

            return false;
        }

        private static bool StartsWithAny(ReadOnlySpan<char> s, string[] values)
        {
            foreach (var v in values)
                if (s.StartsWith(v, StringComparison.Ordinal))
                    return true;

            return false;
        }

        private static string TableAsString(string name) =>
            $"{name} is a table and cannot be used as a string";

        private static string NotATable(string name) =>
            $"{name} is not a table";
    }
}
