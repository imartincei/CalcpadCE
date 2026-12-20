using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Calcpad.OpenXml;

namespace Calcpad.Core
{
    public partial class ExpressionParser
    {
        private static class DataExchange
        {
            internal static string[][] Read(ReadWriteOptions options)
            {
                if (!options.Data.IsEmpty)
                    return ReadEmbedded(options);

                var fileName = $"{options.Path}.{options.Ext}";
                if (fileName == ".")
                    throw Exceptions.MissingFileName();

                var fullPath = options.FullPath;
                if (!File.Exists(fullPath))
                    throw Exceptions.FileNotFound(fileName);

                try
                {
                    if (options.IsExcel)
                    {
                        if (!ExcelData.IsExcelFile(options.Ext.ToString()))
                            throw Exceptions.FileFormatNotSupported(options.Ext.ToString());

                        return ReadExcel(options);
                    }
                    return ReadCSV(options);
                }
                catch (Exception e) when (e is not MathParserException)
                {
                    throw new MathParserException(e.Message, "CPD-5707", CalcpadErrorKind.Values);
                }
            }

            /// <summary>
            /// Reads TYPE=X: the file as text. Row bounds pick lines; column bounds do not apply.
            /// A spreadsheet is read as a range and joined, with the separator between cells.
            /// </summary>
            internal static string ReadText(ReadWriteOptions options)
            {
                if (options.IsExcel)
                    return StringTable.FromRows(Read(options)).Join("\n", options.Separator.ToString());

                string content;
                if (!options.Data.IsEmpty)
                {
                    var bytes = new byte[options.Data.Length / 4 * 3];
                    if (!Convert.TryFromBase64Chars(options.Data, bytes, out var length))
                        throw Exceptions.InvalidSyntax(DataUri);

                    content = Encoding.UTF8.GetString(bytes, 0, length);
                }
                else
                {
                    if ($"{options.Path}.{options.Ext}" == ".")
                        throw Exceptions.MissingFileName();

                    if (!File.Exists(options.FullPath))
                        throw Exceptions.FileNotFound($"{options.Path}.{options.Ext}");

                    try
                    {
                        content = File.ReadAllText(options.FullPath);
                    }
                    catch (Exception e)
                    {
                        throw new MathParserException(e.Message, "CPD-5707", CalcpadErrorKind.Values);
                    }
                }
                content = content.Replace("\r\n", "\n").Replace('\r', '\n');
                var (start, end) = ParseBounds(options.Start, options.End);
                if (start.row <= 1 && end.row <= 0)
                    return content;

                var lines = content.Split('\n');
                var from = Math.Max(0, start.row - 1);
                var to = end.row > 0 ? Math.Min(lines.Length, end.row) : lines.Length;
                return from >= to ? string.Empty : string.Join('\n', lines[from..to]);
            }

            /// <summary>
            /// Reads the data the directive carries itself, taking the same sheet and range as a
            /// file would. Everything past this point is what a read off the disk does.
            /// </summary>
            private static string[][] ReadEmbedded(ReadWriteOptions options)
            {
                var bytes = new byte[options.Data.Length / 4 * 3];
                if (!Convert.TryFromBase64Chars(options.Data, bytes, out var length))
                    throw Exceptions.InvalidSyntax(DataUri);

                try
                {
                    if (options.IsExcel)
                        return ExcelData.ReadFromMemory(bytes[..length], options.Sheet.ToString(),
                            options.Start.ToString(), options.End.ToString());

                    return ReadCSVFromString(options, Encoding.UTF8.GetString(bytes, 0, length));
                }
                catch (Exception e) when (e is not MathParserException)
                {
                    throw new MathParserException(e.Message, "CPD-5707", CalcpadErrorKind.Values);
                }
            }

            private static string[][] ReadCSVFromString(ReadWriteOptions options, string content)
            {
                if (options.Type == 'T')
                    return ReadCSVQuoted(options, content);

                int i = 0;
                var (start, end) = ParseBounds(options.Start, options.End);
                var lines = new List<string>();
                using var reader = new StringReader(content);
                while (reader.ReadLine() is string line)
                {
                    ++i;
                    if (i >= start.row)
                    {
                        if (end.row > 0 && i > end.row)
                            break;

                        lines.Add(line);
                    }
                }
                return FormatCSVData(options, lines, start, end);
            }

            private static string[][] ReadCSV(ReadWriteOptions options)
            {
                if (options.Type == 'T')
                    return ReadCSVQuoted(options, File.ReadAllText(options.FullPath));

                int i = 0;
                var (start, end) = ParseBounds(options.Start, options.End);
                var lines = new List<string>();
                using var reader = new StreamReader(options.FullPath);
                while (!reader.EndOfStream)
                {
                    var line = reader.ReadLine();
                    ++i;
                    if (i >= start.row)
                    {
                        if (end.row > 0 && i > end.row)
                            break;

                        lines.Add(line);
                    }
                }
                return FormatCSVData(options, lines, start, end);
            }

            private static string[][] ReadCSVQuoted(ReadWriteOptions options, string content)
            {
                var (start, end) = ParseBounds(options.Start, options.End);
                var records = new List<List<string>>();
                var row = new List<string>();
                var field = new StringBuilder();
                var sep = options.Separator;
                var quoted = false;
                var wasQuoted = false;
                var pending = false;
                for (int i = 0; i < content.Length; ++i)
                {
                    var c = content[i];
                    if (quoted)
                    {
                        if (c != '"')
                            field.Append(c);
                        else if (i + 1 < content.Length && content[i + 1] == '"')
                        {
                            field.Append('"');
                            ++i;
                        }
                        else
                            quoted = false;
                    }
                    else if (c == '"' && field.Length == 0 && !wasQuoted)
                    {
                        quoted = wasQuoted = pending = true;
                    }
                    else if (c == sep)
                    {
                        row.Add(wasQuoted ? field.ToString() : field.ToString().Trim());
                        field.Clear();
                        wasQuoted = false;
                        pending = true;
                    }
                    else if (c is '\r' or '\n')
                    {
                        if (c == '\r' && i + 1 < content.Length && content[i + 1] == '\n')
                            ++i;

                        row.Add(wasQuoted ? field.ToString() : field.ToString().Trim());
                        records.Add(row);
                        row = [];
                        field.Clear();
                        wasQuoted = pending = false;
                    }
                    else
                    {
                        field.Append(c);
                        pending = true;
                    }
                }
                if (pending || field.Length > 0 || row.Count > 0)
                {
                    row.Add(wasQuoted ? field.ToString() : field.ToString().Trim());
                    records.Add(row);
                }
                var data = new List<string[]>();
                var j0 = Math.Max(0, start.col - 1);
                for (int i = Math.Max(0, start.row - 1); i < records.Count; ++i)
                {
                    if (end.row > 0 && i >= end.row)
                        break;

                    var values = records[i];
                    if (start.col == 0 && end.col == 0)
                    {
                        data.Add([.. values]);
                        continue;
                    }
                    var m = values.Count - j0;
                    if (end.col > 0)
                        m = Math.Min(m, end.col - j0);

                    data.Add(m > 0 ? [.. values.GetRange(j0, m)] : []);
                }
                return [.. data];
            }

            private static string[][] FormatCSVData(ReadWriteOptions options, List<string> lines, (int row, int col) start, (int row, int col) end)
            {
                string[][] data = new string[lines.Count][];
                var j0 = Math.Max(0, start.col - 1);
                var n = lines.Count;
                for (int i = 0; i < n; ++i)
                {
                    if (start.col == 0 && end.col == 0)
                        data[i] = lines[i].Split(options.Separator, StringSplitOptions.TrimEntries);
                    else
                    {
                        var rowValues = lines[i].Split(options.Separator, StringSplitOptions.TrimEntries);
                        var m = rowValues.Length - j0;
                        if (end.col > 0)
                            m = Math.Min(m, end.col - j0);
                        if (m > 0)
                        {
                            data[i] = new string[m];
                            for (int j = 0; j < m; ++j)
                                data[i][j] = rowValues[j + j0];
                        }
                        else
                            data[i] = [];
                    }
                }
                return data;
            }

            private static ((int row, int col) start, (int row, int col) end) ParseBounds(ReadOnlySpan<char> startSpan, ReadOnlySpan<char> endSpan)
            {
                var start = ParseBound(startSpan);
                var end = ParseBound(endSpan);

                if (start.row > end.row && end.row > 0)
                    (start.row, end.row) = (end.row, start.row);

                if (start.col > end.col && end.col > 0)
                    (start.col, end.col) = (end.col, start.col);

                return (start, end);
            }

            private static (int col, int row) ParseBound(ReadOnlySpan<char> s)
            {
                if (s.IsEmpty)
                    return (0, 0);

                var ir = s.IndexOf('R') + 1;
                var ic = s.IndexOf('C') + 1;
                if (ir == 0) ir = s.Length + 1;
                if (ic == 0) ic = s.Length + 1;
                if (ir != 1 && ic != 1)
                    throw Exceptions.InvalidSyntax(s.ToString());

                ReadOnlySpan<char> sr, sc;
                if (ir < ic)
                {
                    sr = s[ir..(ic - 1)];
                    sc = ic < s.Length ? s[ic..] : "0";
                }
                else
                {
                    sc = s[ic..(ir - 1)];
                        sr = ir < s.Length ? s[ir..] : "0";
                }
                if (int.TryParse(sc, out var col) && int.TryParse(sr, out var row))
                    return (row, col);

                throw Exceptions.InvalidSyntax(s.ToString());
            }

            private static string[][] ReadExcel(ReadWriteOptions options)
            {
                var sheet = options.Sheet.ToString();
                var start = options.Start.ToString();
                var end = options.End.ToString();
                return ExcelData.Read(options.FullPath, sheet, start, end);
            }

            /// <summary>
            /// The target is checked whether or not <paramref name="allowWrite"/> lets the write run,
            /// so a deferred one reports what a real one would refuse.
            /// </summary>
            internal static void Write(ReadWriteOptions options, string[][] data, bool allowWrite, bool isText = false)
            {
                if ($"{options.Path}.{options.Ext}" == ".")
                    throw Exceptions.MissingFileName();

                var dir = Path.GetDirectoryName(options.FullPath);
                if (!Directory.Exists(dir))
                    throw Exceptions.PathNotFound(dir);

                if (options.IsExcel &&
                    !options.Ext.Equals("xlsx", StringComparison.OrdinalIgnoreCase) &&
                    !options.Ext.Equals("xlsm", StringComparison.OrdinalIgnoreCase))
                    throw Exceptions.FileFormatNotSupported(options.Ext.ToString());

                if (!allowWrite)
                    return;

                try
                {
                    if (options.IsExcel)
                        WriteExcel(options, data, isText);
                    else
                        WriteCSV(options, data, isText);
                }
                catch (Exception e) when (e is not MathParserException)
                {
                    throw new MathParserException(e.Message, "CPD-5707", CalcpadErrorKind.Values);
                }
            }

            /// <summary>Writes TYPE=X: the text as it is, with no line ending added. A spreadsheet cannot hold it.</summary>
            internal static void WriteText(ReadWriteOptions options, string text, bool allowWrite)
            {
                if ($"{options.Path}.{options.Ext}" == ".")
                    throw Exceptions.MissingFileName();

                var dir = Path.GetDirectoryName(options.FullPath);
                if (!Directory.Exists(dir))
                    throw Exceptions.PathNotFound(dir);

                if (options.IsExcel)
                    throw Exceptions.FileFormatNotSupported(options.Ext.ToString());

                if (!allowWrite)
                    return;

                try
                {
                    if (options.Append)
                        File.AppendAllText(options.FullPath, text);
                    else
                        File.WriteAllText(options.FullPath, text);
                }
                catch (Exception e) when (e is not MathParserException)
                {
                    throw new MathParserException(e.Message, "CPD-5707", CalcpadErrorKind.Values);
                }
            }

            private static void WriteCSV(ReadWriteOptions options, string[][] data, bool quote)
            {
                var (start, end) = ParseBounds(options.Start, options.End);
                var i0 = Math.Max(0, start.row - 1);
                var n = data.Length;
                if (end.row > 0)
                    n = Math.Min(n, end.row);

                using var writer = new StreamWriter(options.FullPath, options.Append);
                var j0 = Math.Max(0, start.col - 1);
                for (int i = i0; i < n; ++i)
                {
                    var m = data[i].Length - j0;
                    if (end.col > 0)
                        m = Math.Min(m, end.col - j0);

                    if (m > 0)
                    {
                        var row = new ArraySegment<string>(data[i], j0, m);
                        if (quote)
                        {
                            var cells = new string[m];
                            for (int j = 0; j < m; ++j)
                                cells[j] = QuoteCell(row[j], options.Separator);

                            writer.WriteLine(string.Join(options.Separator, cells));
                        }
                        else
                            writer.WriteLine(string.Join<string>(options.Separator, row));
                    }
                    else
                        writer.WriteLine();
                }
                writer.Close();
            }

            private static string QuoteCell(string cell, char sep) =>
                cell.AsSpan().IndexOfAny(sep, '"', '\n') >= 0 || cell.Contains('\r')
                    ? $"\"{cell.Replace("\"", "\"\"")}\""
                    : cell;

            private static void WriteExcel(ReadWriteOptions options, string[][] matrix, bool isText)
            {
                var sheet = options.Sheet.ToString();
                var start = options.Start.ToString();
                var end = options.End.ToString();
                ExcelData.Write(options.FullPath, sheet, start, end, matrix, options.Append, isText);
            }
        }
    }
}
