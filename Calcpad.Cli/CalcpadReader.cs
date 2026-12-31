using Calcpad.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Calcpad.Cli
{
    internal static class CalcpadReader
    {
        private static readonly StringBuilder _stringBuilder = new();
        internal static string Read(string fileName)
        {
            var inputLines = ReadLines(fileName);
            var outputLines = new List<string>();
            var hasForm = false;
            foreach (var line in inputLines)
            {
                ReadOnlySpan<char> s;
                if (line.Contains('\v'))
                {
                    hasForm = true;
                    var n = line.IndexOf('\v');
                    if (n == 0)
                    {
                        SetInputFieldsFromFile(line[1..].EnumerateSplits('\t'), outputLines);
                        break;
                    }
                    else
                    {
                        SetInputFieldsFromFile(line[(n + 1)..].EnumerateSplits('\t'), outputLines);
                        s = line[..n];
                    }
                }
                else
                {
                    s = ReplaceCStyleOperators(line.TrimStart('\t'));
                    if (!hasForm)
                        hasForm = MacroParser.HasInputFields(s);
                }
                outputLines.Add(s.ToString());
            }
            return string.Join(Environment.NewLine, outputLines);
        }

        private static SpanLineEnumerator ReadLines(string fileName)
        {
            var lines = new SpanLineEnumerator();
            if (Path.GetExtension(fileName).Equals(".cpdz", StringComparison.InvariantCultureIgnoreCase))
            {
                var f = new FileInfo(fileName)
                {
                    IsReadOnly = false
                };
                using var fs = f.OpenRead();
                lines = Zip.Decompress(fs);
            }
            else
            {
                return File.ReadAllText(fileName).EnumerateLines();
            }
            return lines;
        }

        private static string ReplaceCStyleOperators(ReadOnlySpan<char> s)
        {
            if (s.IsEmpty)
                return string.Empty;

            _stringBuilder.Clear();
            var commentEnumerator = s.EnumerateComments();
            foreach (var item in commentEnumerator)
                if (!item.IsEmpty && item[0] != '"' && item[0] != '\'')
                {
                    foreach (var c in item)
                    {
                        var n = _stringBuilder.Length - 1;
                        switch (c)
                        {
                            case '=':
                                if (n < 0)
                                    _stringBuilder.Append(c);
                                else
                                    switch (_stringBuilder[n])
                                    {
                                        case '=': _stringBuilder[n] = '≡'; break;
                                        case '!': _stringBuilder[n] = '≠'; break;
                                        case '>': _stringBuilder[n] = '≥'; break;
                                        case '<': _stringBuilder[n] = '≤'; break;
                                        default: _stringBuilder.Append(c); break;
                                    }
                                break;
                            case '%':
                                ReplaceShortcut('%', '⦼');
                                break;
                            case '&':
                                ReplaceShortcut('&', '∧');
                                break;
                            case '|':
                                ReplaceShortcut('|', '∨');
                                break;
                            case '<':
                                ReplaceShortcut('<', '∠');
                                break;
                            case '*':
                                if (n >= 0 && _stringBuilder[n] == '<')
                                    _stringBuilder[n] = '←';
                                else
                                    _stringBuilder.Append('*');
                                break;
                            default:
                                _stringBuilder.Append(c);
                                break;
                        }
                    }
                }
                else
                    _stringBuilder.Append(item);

            return _stringBuilder.ToString();

            void ReplaceShortcut(char search, char replace)
            {
                var n = _stringBuilder.Length - 1;
                if (n >= 0 && _stringBuilder[n] == search)
                    _stringBuilder[n] = replace;
                else
                    _stringBuilder.Append(search);
            }
        }

        private static void SetInputFieldsFromFile(SplitEnumerator fields, List<string> lines)
        {
            if (fields.IsEmpty)
                return;

            _stringBuilder.Clear();
            var values = new Queue<string>();
            foreach (var s in fields)
                values.Enqueue(s.ToString());

            for (int i = 0, n = lines.Count; i < n; ++i)
            {
                if (MacroParser.SetLineInputFields(lines[i], _stringBuilder, values, false))
                    lines[i] = _stringBuilder.ToString();

                _stringBuilder.Clear();
                if (values.Count == 0)
                    return;
            }
        }

        internal static string Include(string fileName, Queue<string> fields)
        {
            var isLocal = false;
            var s = FileMetadata.ReadText(fileName);
            var j = s.IndexOf('\v');
            var hasForm = j > 0;
            var lines = (hasForm ? s[..j] : s).EnumerateLines();
            var getLines = new List<string>();
            var sf = hasForm ? s[(j + 1)..] : default;
            Queue<string> getFields = GetFields(sf, fields);
            foreach (var line in lines)
            {
                if (Validator.IsKeyword(line, "#local"))
                    isLocal = true;
                else if (Validator.IsKeyword(line, "#global"))
                    isLocal = false;
                else
                {
                    if (!isLocal)
                    {
                        if (Validator.IsKeyword(line, "#include"))
                        {
                            var includeFileName = GetModuleName(line);
                            getLines.Add(fields is null
                                ? Include(includeFileName, null)
                                : Include(includeFileName, new()));
                        }
                        else
                            getLines.Add(line.ToString());

                    }
                }
            }
            if (hasForm && string.IsNullOrWhiteSpace(getLines[^1]))
                getLines.RemoveAt(getLines.Count - 1);

            var len = getLines.Count;
            if (len > 0)
            {
                _stringBuilder.Clear();
                for (int i = 0; i < len; ++i)
                {
                    if (getFields is not null && getFields.Any())
                    {
                        if (MacroParser.SetLineInputFields(getLines[i].TrimEnd(), _stringBuilder, getFields, false))
                            getLines[i] = _stringBuilder.ToString();

                        _stringBuilder.Clear();
                    }
                }
            }
            return string.Join(Environment.NewLine, getLines);
        }

        private static Queue<string> GetFields(ReadOnlySpan<char> s, Queue<string> fields)
        {
            if (fields is null)
                return null;

            if (fields.Any())
            {
                if (!s.IsEmpty)
                {
                    var getFields = MacroParser.GetFields(s, '\t');
                    if (fields.Count < getFields.Count)
                    {
                        for (int i = 0; i < fields.Count; ++i)
                            getFields.Dequeue();

                        while (getFields.Any())
                            fields.Enqueue(getFields.Dequeue());
                    }
                }
                return fields;
            }
            else if (!s.IsEmpty)
                return MacroParser.GetFields(s, '\t');
            else
                return null;
        }
        private static string GetModuleName(ReadOnlySpan<char> s)
        {
            var n = s.Length;
            if (n < 9)
                return null;

            n = s.IndexOfAny('\'', '"');
            var n1 = s.LastIndexOf('#');
            if (n < 9 || n1 > 0 && n1 < n)
                n = n1;

            if (n < 9)
                n = s.Length;

            return s[8..n].Trim().ToString();
        }
    }
}
