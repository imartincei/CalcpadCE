using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Calcpad.Core
{
    internal class MathMlWriter : OutputWriter
    {
        internal MathMlWriter(MathSettings settings, bool phasor) : base(settings, phasor)
        {
            AngleUnits =
            [
                "<mi mathvariant=\"normal\">°</mi>",
                string.Empty,
                ThinSpaceElement + FormatUnitsStatic("grad"),
            ];
        }

        protected override OutputFormat FormatType => OutputFormat.MathMl;
        // Not ∕, which has no side bearings in some fonts.
        internal const string UnitDivision = "<mo class=\"unit\" lspace=\"0.05em\" rspace=\"0.05em\">/</mo>";
        internal const string UnitProduct = "<mo class=\"unit\" lspace=\"0.05em\" rspace=\"0.05em\">·</mo>";
        internal const string ThinSpaceElement = "<mspace width=\"0.17em\"/>";
        private const string VectorSpace = "<mspace width=\"0.5em\"/>";

        // Longer equations become sibling <math> elements, as Chromium can't break inside one.
        private const int WrapLength = 30;

        internal static string Wrap(string s)
        {
            s = Normalize(s);
            if (s.Length == 0)
                return s;

            if (TextLength(s) <= WrapLength)
                return $"<math>{s}</math>";

            var items = new List<string>();
            OpenGroups(s, items);
            var sb = new StringBuilder(s.Length + 256);
            foreach (var piece in SplitBefore(items, (previous, item, _) => IsSumBreak(previous, item)))
            {
                if (TextLength(string.Concat(piece)) > WrapLength)
                    foreach (var part in SplitBefore(piece, IsProductBreak))
                        AppendMath(part);
                else
                    AppendMath(piece);
            }
            return sb.ToString();

            void AppendMath(List<string> piece) => sb.Append("<math>").AppendJoin(string.Empty, piece).Append("</math>");
        }

        private const string Assignment = "<mo>=</mo>";

        // The name and '=' before a UI control, which has to stay outside <math>.
        internal static string WrapName(string s, bool isFirstAssignment)
        {
            var items = Elements(Normalize(s)).ToList();
            var i = isFirstAssignment ? items.IndexOf(Assignment) : items.LastIndexOf(Assignment);
            if (i < 0)
                return string.Empty;

            items[i] = KeepInfix(items[i]);
            return Wrap(string.Concat(items.Take(i + 1)));
        }

        // What follows the value the control holds.
        internal static string WrapUnit(string s, string value)
        {
            var items = Elements(Normalize(s)).ToList();
            var i = items.LastIndexOf(Assignment) + 1;
            var length = value.Length;
            while (i < items.Count && length > 0)
                length -= TextLength(items[i++]);

            return Wrap(string.Concat(items.Skip(i)));
        }

        // Unwraps long groups without tall content, so lines can break inside them.
        private static void OpenGroups(string s, List<string> items)
        {
            foreach (var element in Elements(s))
            {
                if (element.StartsWith("<mrow", StringComparison.Ordinal) && TextLength(element) > WrapLength)
                {
                    var inner = element[(element.IndexOf('>') + 1)..^7];
                    if (inner.StartsWith("<munderover>", StringComparison.Ordinal))
                    {
                        OpenGroups(inner, items);
                        continue;
                    }
                    if (inner.StartsWith(FenceStart, StringComparison.Ordinal) && !IsTall(inner))
                    {
                        var parts = Elements(inner).ToList();
                        // Once apart, a strut keeps the fences as high as the group
                        var strut = inner.Contains("<mover") || inner.Contains("<msup") ? "<mspace height=\"1.15em\" depth=\"0.25em\"/>" : Strut;
                        parts.RemoveAll(p => p == Strut);
                        if (parts.Count > 1 && parts[^1].StartsWith(FenceStart, StringComparison.Ordinal))
                            parts[^1] = $"{PostfixStart}{strut}{parts[^1].Insert(3, " form=\"postfix\"")}</mrow>";

                        parts[0] = $"{PrefixStart}{strut}{parts[0].Insert(3, " form=\"prefix\"")}</mrow>";
                        for (int i = 1; i < parts.Count; ++i)
                            if (parts[i] == Divider)
                                parts[i] = $"<mrow>{strut}{Divider}</mrow>";

                        OpenGroups(string.Concat(parts), items);
                        continue;
                    }
                }
                items.Add(element);
            }
        }

        private const string FenceStart = "<mo symmetric=\"false\"";
        // The least height of brackets and roots
        private const string Strut = "<mspace height=\"0.85em\" depth=\"0.25em\"/>";
        // Separates matrix rows
        private const string Divider = "<mo stretchy=\"true\" symmetric=\"false\" class=\"m-divider\" lspace=\"0\" rspace=\"0\">|</mo>";
        private const string PrefixStart = "<mrow class=\"m-open\">";
        private const string PostfixStart = "<mrow class=\"m-close\">";

        private static bool IsTall(string s) =>
            s.Contains("<mfrac") || s.Contains("<msqrt") || s.Contains("<mroot") ||
            s.Contains("<mtable") || s.Contains("<munder") || s.Contains("<msubsup");

        private static IEnumerable<List<string>> SplitBefore(List<string> items, Func<string, string, string, bool> isBreak)
        {
            var piece = new List<string>();
            for (int i = 0; i < items.Count; ++i)
            {
                var item = items[i];
                if (i > 0 && isBreak(items[i - 1], item, i + 1 < items.Count ? items[i + 1] : null))
                {
                    yield return piece;
                    piece = [];
                    item = KeepInfix(item);
                }
                piece.Add(item);
            }
            yield return piece;
        }

        private static bool IsSumBreak(string previous, string item) =>
            previous == VectorSpace && !item.StartsWith(PostfixStart, StringComparison.Ordinal) || previous == "<mo>;</mo>" ||
            IsInfix(previous) && OperatorSpace(item) is "0.2778em" or "0.2222em" && item is not ("<mo>/</mo>" or "<mo>÷</mo>");

        private static bool IsProductBreak(string previous, string item, string next) =>
            IsInfix(previous) &&
            item is "<mo>·</mo>" or "<mo>×</mo>" or "<mo>/</mo>" or "<mo>÷</mo>" &&
            !(item == "<mo>×</mo>" && previous.StartsWith("<mn>", StringComparison.Ordinal) && IsPowerOfTen(next));

        // Only scientific notation has a bare 10 as the base.
        private static bool IsPowerOfTen(string s) =>
            s is not null && s.StartsWith("<msup><mn>10</mn>", StringComparison.Ordinal);

        // False after an operator, where the next one is a prefix.
        private static bool IsInfix(string previous) =>
            !previous.StartsWith(PrefixStart, StringComparison.Ordinal) &&
            !(previous.StartsWith("<mo>", StringComparison.Ordinal) || previous.StartsWith("<mo ", StringComparison.Ordinal)) || IsClosing(previous);

        // Fences and postfix marks end an operand.
        private static bool IsClosing(string mo) =>
            mo.EndsWith("</mo>", StringComparison.Ordinal) &&
            WebUtility.HtmlDecode(mo[(mo.IndexOf('>') + 1)..^5]) is [var c] &&
            ")]}|!°′″‴⁗%‰‱".Contains(c);

        private static string OperatorSpace(string item) => item switch
        {
            "<mo>=</mo>" or "<mo>←</mo>" or "<mo>≡</mo>" or "<mo>≠</mo>" or "<mo>&lt;</mo>" or "<mo>&gt;</mo>" or
            "<mo>≤</mo>" or "<mo>≥</mo>" or "<mo>and</mo>" or "<mo>or</mo>" or "<mo>xor</mo>" => "0.2778em",
            "<mo>+</mo>" or "<mo>−</mo>" or "<mo>/</mo>" or "<mo>÷</mo>" => "0.2222em",
            "<mo>·</mo>" or "<mo>×</mo>" => "0.1667em",
            _ => null
        };

        // A leading operator would otherwise lose its infix spacing.
        private static string KeepInfix(string item) =>
            OperatorSpace(item) is { } space ?
                $"<mo form=\"infix\" lspace=\"{space}\" rspace=\"{space}\">{item[4..]}" :
                item;

        // Top level elements of normalized markup.
        private static IEnumerable<string> Elements(string s)
        {
            int depth = 0, start = 0;
            for (int i = s.IndexOf('<'); i >= 0; i = s.IndexOf('<', i + 1))
            {
                var j = s.IndexOf('>', i);
                if (j < 0)
                    break;

                var tag = s.AsSpan(i, j - i + 1);
                if (tag.StartsWith("</"))
                    --depth;
                else if (!(tag.EndsWith("/>") || tag.StartsWith("<input") || tag.StartsWith("<br")))
                    ++depth;

                if (depth == 0)
                {
                    yield return s[start..(j + 1)];
                    start = j + 1;
                }
                i = j;
            }
            if (start < s.Length)
                yield return s[start..];
        }

        private static int TextLength(string s)
        {
            var n = 0;
            var isTag = false;
            foreach (var c in s)
            {
                if (c == '<')
                    isTag = true;
                else if (c == '>')
                    isTag = false;
                else if (!isTag)
                    ++n;
            }
            return n;
        }

        private static readonly Regex TokenTags = new(@"</?(mrow|mn|mi|mo|mtext)(\s[^>]*)?>|\s", RegexOptions.Compiled);

        // The same value can be marked up differently, so only text, spaces, and layout are compared.
        internal static bool LooksSame(string a, string b) =>
            a is not null && b is not null &&
            string.Equals(TokenTags.Replace(a, string.Empty), TokenTags.Replace(b, string.Empty), StringComparison.Ordinal);

        internal static string Keyword(string s) => $"<mtext class=\"cond\"> {s} </mtext>";

        private static string Row(string s)
        {
            if (string.IsNullOrEmpty(s))
                return "<mrow></mrow>";

            return s.Contains('<') ? $"<mrow>{s}</mrow>" : Token(s);
        }

        private static string Mn(string s) => $"<mn>{s}</mn>";

        internal override string UnitString(Unit units) => units.MathMl;

        internal override string FormatInput(string s, Unit units, int line, bool isCalculated)
        {
            string output;
            if (s == "?")
                output = $"<input type=\"text\" size=\"2\" name=\"Var\" class=\"input-{line}\">";
            else if (isCalculated)
                output = $"<u class=\"input-{line}\">{s}</u>";
            else
                output = $"<input type=\"text\" size=\"2\" name=\"Var\" class=\"input-{line}\" value=\"{s}\">";

            output = $"<mtext>{output}</mtext>";
            if (units is not null)
                return string.Concat(output, ThinSpaceElement, units.MathMl);

            return output;
        }

        internal override string AppendSubscript(string sa, string sb)
        {
            const string end = "</mrow></msub>";
            var i = sa.LastIndexOf(end, StringComparison.Ordinal);
            if (i < 0)
                return FormatSubscript(sa, sb);

            var s = sb.Contains('<') ? $"<mtext class=\"sub\">.</mtext>{sb}" : SubText("." + sb);
            return string.Concat(sa[..i], s, sa[i..]);
        }

        internal override string FormatSubscript(string sa, string sb) =>
            $"<msub>{Row(sa)}<mrow>{(sb.Contains('<') ? sb : SubText(sb))}</mrow></msub>";

        private static string SubText(string s) => $"<mtext class=\"sub\">{s}</mtext>";

        internal override string FormatVariable(string name, string value, bool isBold)
        {
            var isVector = name[0] == '⃗';
            if (isVector)
            {
                isBold = false;
                name = name[1..];
            }
            var cls = isBold ? "var bold" : "var";
            string sub = null;
            var i = name.IndexOf('_');
            if (i > 0 && i + 1 < name.Length)
            {
                sub = name[(i + 1)..];
                name = name[..i];
            }
            // Chromium draws no ::after on <mi>, and misplaces scripts on HTML text,
            // so the tooltip goes on an empty <var> beside it.
            var s = string.IsNullOrEmpty(value) ?
                $"<mi class=\"{cls}\" mathvariant=\"normal\">{name}</mi>" :
                $"<mrow><mi class=\"{cls} value\" mathvariant=\"normal\">{name}</mi><mtext><var class=\"value\" data-value='{value}'></var></mtext></mrow>";
            if (isVector)
                s = $"<mover accent=\"true\">{s}<mo class=\"m-vec\" lspace=\"0\" rspace=\"0\">→</mo></mover>";

            return sub is null ? s : FormatSubscript(s, sub);
        }

        internal override string FormatUnits(string s) => s == "10" ? Mn(s) : FormatUnitsStatic(s);

        private static string FormatUnitsStatic(string s) => $"<mi class=\"unit\" mathvariant=\"normal\">{s}</mi>";

        internal override string FormatFunction(string s)
        {
            var i = s.IndexOf('_');
            if (i > 0 && i + 1 < s.Length)
                return FormatSubscript(Function(s[..i]), s[(i + 1)..]);

            return Function(s);

            static string Function(string s) => $"<mi class=\"fn\" mathvariant=\"normal\">{s}</mi>";
        }

        // CSS draws the lines, as WebKitGTK misaligns its own.
        internal override string FormatRoot(string s, int level = 0, string n = "2")
        {
            var radicand = $"<mrow class=\"m-radicand\"><mi class=\"m-surd\"></mi>{s}{Strut}</mrow>";
            return n is "2" or "<mn>2</mn>" ?
                $"<msqrt>{radicand}</msqrt>" :
                $"<mroot>{radicand}{Row(n)}</mroot>";
        }

        internal override string FormatOperator(char c) => c switch
        {
            '/' or '÷' => "<mo>/</mo>",
            '*' => $"<mo>{MultiplySymbol}</mo>",
            '<' => "<mo>&lt;</mo>",
            '>' => "<mo>&gt;</mo>",
            '-' => "<mo>−</mo>",
            Calculator.NegChar => "<mo form=\"prefix\">-</mo>",
            '|' => Divider,
            '⦼' => "<mo>mod</mo>",
            '∧' => "<mo>and</mo>",
            '∨' => "<mo>or</mo>",
            '⊕' => "<mo>xor</mo>",
            _ => $"<mo>{c}</mo>"
        };

        internal override string FormatPower(string sa, string sb, int level, int order)
        {
            if (order == PowerOrder && sa.EndsWith("</msup>", StringComparison.Ordinal))
            {
                if (Elements(sa).ToArray() is [var power] && power.StartsWith("<msup><mrow>", StringComparison.Ordinal) &&
                    Elements(power[6..^7]).ToArray() is [var x, var y] && y.StartsWith("<mrow>", StringComparison.Ordinal) &&
                    IsSimple(y[6..^7]) && IsSimple(sb))
                    return $"<msup>{x}<mrow>{y[6..^7]}{FormatOperator('*')}{sb}</mrow></msup>";

                sa = AddBrackets(sa);
            }
            return $"<msup>{Row(sa)}{Row(sb)}</msup>";
        }

        // One unsigned number, identifier, or variable.
        private static bool IsSimple(string s) =>
            Elements(s).ToArray() is [var e] &&
            (e.StartsWith("<mn>", StringComparison.Ordinal) && !e.StartsWith("<mn>-", StringComparison.Ordinal) ||
             e.StartsWith("<mi", StringComparison.Ordinal) ||
             e.StartsWith("<mrow><mi ", StringComparison.Ordinal) && e.EndsWith("</var></mtext></mrow>", StringComparison.Ordinal) ||
             e.StartsWith("<msub>", StringComparison.Ordinal));

        internal override string FormatDivision(string sa, string sb, int level) =>
            level < 4 ?
                // Thinner font lines can round to nothing in WebKitGTK.
                $"<mfrac linethickness=\"1px\">{Row(sa)}{Row(sb)}</mfrac>" :
                string.Concat(sa, "<mo>÷</mo>", sb);

        internal override string FormatNary(string symbol, string sub, string sup, string expr) =>
            $"<mrow><munderover><mo class=\"m-nary{(symbol == "∫" ? " m-int" : "")}\" largeop=\"true\" movablelimits=\"false\">{symbol}</mo>{Row(sub)}{Row(sup)}</munderover>{expr}</mrow>";

        internal override string FormatValue(in IScalarValue value)
        {
            var u = value.Units;
            var s = FormatComplex(value.Re, value.Im, u?.FormatString);
            if (u is null)
                return s;

            var uMathMl = u.MathMl;
            if (string.IsNullOrEmpty(uMathMl))
                return s;

            if (!(value.IsReal || phasor && s.Contains('∠')))
                s = AddBrackets(s);

            if (u.IsAngle && u.Text.StartsWith('°'))
                return s + uMathMl;

            return string.Concat(s, ThinSpaceElement, uMathMl);
        }

        internal override string AddBrackets(string s, int level = 0, char left = '(', char right = ')') =>
            $"<mrow class=\"m-group\">{Fence(left, true)}{s}{Strut}{Fence(right, false)}</mrow>";

        private static string Fence(char c, bool isLeft) => c switch
        {
            ' ' => string.Empty,
            '<' => "<mo>&lt;</mo>",
            '>' => "<mo>&gt;</mo>",
            _ => $"{FenceStart} class=\"{(isLeft ? "m-left" : "m-right")} {FenceClass(c)}\">{c}</mo>"
        };

        private static string FenceClass(char c) => c switch
        {
            '(' or ')' => "m-paren",
            '[' or ']' => "m-bracket",
            '{' or '}' => "m-brace",
            _ => "m-bar"
        };

        internal override string FormatAbs(string s, int level = 0) => AddBrackets(s, level, '|', '|');

        internal override string FormatReal(double d, string format, bool zeroSmall)
        {
            var s = FormatNumberHelper(d, format);
            if (double.IsNaN(d) || double.IsInfinity(d))
                return $"<mtext class=\"err\">{s.Trim()}</mtext>";

            var i = s.LastIndexOf('E');
            if (i <= 0)
                return Mn(s);

            var i1 = i + 1;
            var sign = s[i1];
            if (i1 < s.Length - 1)
                ++i1;

            if (sign is '+' or '-' or '0')
            {
                if (zeroSmall && sign == '-')
                    return Mn("0");

                format ??= formatString;
                if (s[i1] == '0' && (format is null || !format.Contains('E')))
                    i1++;
            }
            var ms = s[..i];
            ms = string.Equals(ms, "1", StringComparison.Ordinal) ?
                string.Empty :
                Mn(ms) + "<mo>×</mo>";

            var es = s[i1..];
            if (sign == '+' && format is not null && (format.Contains("E+") || format.StartsWith('E')))
                es = "+" + es;
            else if (sign == '-')
                es = "-" + es;

            return $"{ms}<msup><mn>10</mn>{Mn(es)}</msup>";
        }

        internal override string FormatComplex(double re, double im, string format)
        {
            if (double.IsNaN(re) && double.IsNaN(im))
                return "<mtext class=\"err\">Undefined</mtext>";

            if (double.IsInfinity(re) && double.IsInfinity(im))
                return "<mtext class=\"err\">∞</mtext>";

            const string imaginary = "<mi mathvariant=\"normal\">i</mi>";
            var t = Complex.GetType(re, im);
            if (t == Complex.Types.Real)
                return FormatReal(re, format, false);

            if (t == Complex.Types.Imaginary)
                return FormatReal(im, format, false) + imaginary;

            if (phasor)
            {
                var abs = Math.Sqrt(re * re + im * im);
                var phase = Math.Atan2(im, re) * AngleFactors[degrees];
                return string.Concat(
                    FormatReal(abs, format, false),
                    "<mo>∠</mo>",
                    FormatReal(phase, format, false),
                    AngleUnits[degrees]);
            }
            return string.Concat(
                FormatReal(re, format, false),
                im < 0 ? "<mo>−</mo>" : "<mo>+</mo>",
                FormatReal(Math.Abs(im), format, false),
                imaginary);
        }

        internal override string FormatSwitch(string[] sa, int level = 0)
        {
            const string switchName = "<mi class=\"fn\" mathvariant=\"normal\">switch</mi>";
            var len = sa.Length;
            if (len == 1)
                return switchName + AddBrackets(sa[0], level);

            if (len == 2)
                return switchName + AddBrackets(string.Concat(sa[0], FormatOperator(';'), sa[1]), level);

            var sb = new StringBuilder("<mrow class=\"m-group\">").Append(Fence('{', true)).Append("<mtable class=\"m-cases\">")
                .Append(CaseRow("if", sa[0], sa[1]));
            for (int i = 2; i < len; i += 2)
            {
                if (len - i == 1)
                    sb.Append(ElseRow(sa[i]));
                else
                    sb.Append(CaseRow("else if", sa[i], sa[i + 1]));
            }
            return sb.Append("</mtable></mrow>").ToString();
        }

        internal override string CloseCurlyBrackets(string sa, int level) =>
            sa.EndsWith("</mtable></mrow>", StringComparison.Ordinal) ?
                string.Concat(sa[..^7], Fence('}', false), "</mrow>") :
                sa;

        internal override string FormatIf(string sc, string sa, string sb, int level = 0) =>
            $"<mrow class=\"m-group\">{Fence('{', true)}<mtable class=\"m-cases\">{CaseRow("if", sc, sa)}{ElseRow(sb)}</mtable></mrow>";

        private static string CaseRow(string keyword, string condition, string value) =>
            $"<mtr><mtd><mtext>{keyword} </mtext>{condition}<mo>:</mo></mtd><mtd>{value}</mtd></mtr>";

        private static string ElseRow(string value) =>
            $"<mtr><mtd><mtext>else:</mtext></mtd><mtd>{value}</mtd></mtr>";

        internal override string FormatMatrix(Matrix matrix)
        {
            var sb = new StringBuilder("<mrow class=\"m-group\">").Append(Fence('[', true)).Append("<mtable class=\"m-matrix\">");
            var nc = matrix.ColCount;
            var zeroThreshold = GetMaxVisibleMatrixValue(matrix, out int _, out int _) * 1e-14;
            if (matrix is not HpMatrix hp_m)
                hp_m = null;

            var units = hp_m?.Units;
            for (int i = 0, nr = matrix.RowCount; i < nr; ++i)
            {
                sb.Append("<mtr>");
                if (i == maxCount)
                {
                    sb.Insert(sb.Length, "<mtd><mo lspace=\"0\" rspace=\"0\">⋮</mo></mtd>", Math.Min(maxCount, nc));
                    if (nc > maxCount)
                        sb.Append("<mtd><mo lspace=\"0\" rspace=\"0\">⋱</mo></mtd><mtd><mo lspace=\"0\" rspace=\"0\">⋮</mo></mtd>");

                    sb.Append("</mtr><mtr>");
                    i = nr - 1;
                }
                for (int j = 0; j < nc; ++j)
                {
                    if (j == maxCount)
                    {
                        sb.Append("<mtd><mo lspace=\"0\" rspace=\"0\">⋯</mo></mtd>");
                        j = nc - 1;
                    }
                    string s;
                    if (hp_m is null)
                        s = FormatMatrixValue(matrix[i, j], zeroThreshold);
                    else
                    {
                        var d = hp_m.GetValue(i, j);
                        s = FormatReal(d, units?.FormatString, zeroSmallElements && Math.Abs(d) < zeroThreshold);
                    }
                    sb.Append("<mtd>").Append(s).Append("</mtd>");
                }
                sb.Append("</mtr>");
            }
            sb.Append("</mtable>").Append(Fence(']', false)).Append("</mrow>");
            if (units is not null)
                sb.Append(ThinSpaceElement).Append(units.MathMl);

            return sb.ToString();
        }

        internal override string FormatVector(Vector vector)
        {
            var sb = new StringBuilder();
            const double tol = 1e-14;
            var zeroThreshold = GetMaxVisibleVectorValue(vector) * tol;
            if (zeroThreshold > tol)
                zeroThreshold = tol;

            if (vector is not HpVector hp_v)
                hp_v = null;

            var units = hp_v?.Units;
            var len = vector.Length;
            for (int i = 0; i < len; ++i)
            {
                if (i > 0)
                    sb.Append(VectorSpace);

                if (i == maxCount)
                {
                    var n = len - maxCount;
                    sb.Append($"<mtext title=\"{n - Math.Sign(n - 1)} elements skipped.\">...</mtext>")
                        .Append(VectorSpace);
                    break;
                }
                AppendElement(i);
            }
            var last = len - 1;
            if (maxCount < last)
                AppendElement(last);

            var s = AddBrackets(sb.ToString(), 0, '[', ']');
            if (units is not null)
                s = string.Concat(s, ThinSpaceElement, units.MathMl);

            return s;

            void AppendElement(int index)
            {
                if (hp_v is null)
                    sb.Append(FormatMatrixValue(vector[index], zeroThreshold));
                else
                {
                    var d = hp_v.GetValue(index);
                    sb.Append(FormatReal(d, units?.FormatString, zeroSmallElements && Math.Abs(d) < zeroThreshold));
                }
            }
        }

        internal override string FormatMatrixValue(RealValue value, double zeroThreshold)
        {
            var d = value.D;
            var s = FormatReal(d, value.Units?.FormatString, zeroSmallElements && Math.Abs(d) < zeroThreshold);
            return value.Units is null ?
                s :
                string.Concat(s, ThinSpaceElement, value.Units.MathMl);
        }

        internal override string FormatBlock(string[] sa)
        {
            var sb = new StringBuilder("<mtable class=\"m-block\">");
            foreach (var s in sa)
                if (!string.IsNullOrEmpty(s))
                    sb.Append("<mtr><mtd>").Append(s).Append("</mtd></mtr>");

            return sb.Append("</mtable>").ToString();
        }

        // MathML drops text outside token elements.
        internal static string Normalize(string s)
        {
            var sb = new StringBuilder(s.Length + 32);
            var text = new StringBuilder();
            var depth = 0;
            var i = 0;
            var n = s.Length;
            while (i < n)
            {
                var c = s[i];
                if (c != '<')
                {
                    if (depth > 0)
                        sb.Append(c);
                    else
                        text.Append(c);

                    ++i;
                    continue;
                }
                var j = s.IndexOf('>', i);
                if (j < 0)
                    j = n - 1;

                if (depth == 0)
                    FlushText();

                var tag = s.AsSpan(i, j - i + 1);
                if (IsTokenTag(tag, out var isClosing))
                    depth += isClosing ? -1 : 1;

                sb.Append(tag);
                i = j + 1;
            }
            FlushText();
            return sb.ToString();

            void FlushText()
            {
                if (text.Length == 0)
                    return;

                var t = text.ToString();
                text.Clear();
                if (t.Contains('&'))
                    t = WebUtility.HtmlDecode(t);

                t = t.Trim();
                if (t.Length > 0)
                    sb.Append(Token(t));
            }
        }

        private static bool IsTokenTag(ReadOnlySpan<char> tag, out bool isClosing)
        {
            isClosing = tag.Length > 1 && tag[1] == '/';
            if (tag.EndsWith("/>"))
                return false;

            var name = tag[(isClosing ? 2 : 1)..];
            var end = name.IndexOfAny(" >\t\n");
            if (end >= 0)
                name = name[..end];

            return name is "mi" or "mn" or "mo" or "mtext" or "ms";
        }

        private static string Token(string s)
        {
            var e = WebUtility.HtmlEncode(s);
            if (IsNumber(s))
                return Mn(e);

            if (s.Length == 1)
                return char.IsLetter(s[0]) ? $"<mi>{e}</mi>" : $"<mo>{e}</mo>";

            return s.AsSpan().IndexOfAnyExcept("+−-=·,;:()[]{}|/∕…∈∠.×÷") < 0 ?
                $"<mo>{e}</mo>" :
                $"<mtext>{e}</mtext>";
        }

        private static bool IsNumber(string s)
        {
            var hasDigit = false;
            for (int i = 0; i < s.Length; ++i)
            {
                var c = s[i];
                if (char.IsDigit(c))
                    hasDigit = true;
                else if (!(c == '.' || c == ',' || i == 0 && c == '-'))
                    return false;
            }
            return hasDigit;
        }
    }
}
