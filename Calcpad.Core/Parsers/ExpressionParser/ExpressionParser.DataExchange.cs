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
            internal static string Write(ReadWriteOptions options, string[][] data, bool allowWrite, string worksheet)
            {
                if ($"{options.Path}.{options.Ext}" == ".")
                    throw Exceptions.MissingFileName();

                var error = FileReferences.OutputError(options.FullPath, $"{options.Path}.{options.Ext}".TrimEnd('.'));
                if (error is not null)
                    throw new MathParserException(error, "CPD-5707", CalcpadErrorKind.Values);

                // An S3 output's folders are made as needed
                var isOutput = FileReferences.IsOutput(options.FullPath);
                var dir = Path.GetDirectoryName(options.FullPath);
                if (!isOutput && !Directory.Exists(dir))
                    throw Exceptions.PathNotFound(dir);

                if (options.IsExcel &&
                    !options.Ext.Equals("xlsx", StringComparison.OrdinalIgnoreCase) &&
                    !options.Ext.Equals("xlsm", StringComparison.OrdinalIgnoreCase))
                    throw Exceptions.FileFormatNotSupported(options.Ext.ToString());

                if (!allowWrite)
                    return null;

                // The options can't be captured by a lambda
                var (excel, append, separator) = (options.IsExcel, options.Append, options.Separator);
                var (sheet, start, end) = (options.Sheet.ToString(), options.Start.ToString(), options.End.ToString());
                void WriteTo(string path)
                {
                    if (excel)
                        ExcelData.Write(path, sheet, start, end, data, append);
                    else
                        WriteCSV(path, data, start, end, separator, append);
                }

                try
                {
                    if (isOutput)
                        return FileReferences.RemoteProvider.WriteOutput(options.FullPath, worksheet, append, WriteTo);

                    WriteTo(options.FullPath);
                    return options.FullPath;
                }
                catch (Exception e) when (e is not MathParserException)
                {
                    throw new MathParserException(e.Message, "CPD-5707", CalcpadErrorKind.Values);
                }
            }

            private static void WriteCSV(string path, string[][] data, string rangeStart, string rangeEnd, char separator, bool append)
            {
                var (start, end) = ParseBounds(rangeStart, rangeEnd);
                var i0 = Math.Max(0, start.row - 1);
                var n = data.Length;
                if (end.row > 0)
                    n = Math.Min(n, end.row);

                using var writer = new StreamWriter(path, append);
                var j0 = Math.Max(0, start.col - 1);
                for (int i = i0; i < n; ++i)
                {
                    var m = data[i].Length - j0;
                    if (end.col > 0)
                        m = Math.Min(m, end.col - j0);

                    if (m > 0)
                    {
                        var row = new ArraySegment<string>(data[i], j0, m);
                        writer.WriteLine(string.Join<string>(separator, row));
                    }
                    else
                        writer.WriteLine();
                }
                writer.Close();
            }
        }
    }
}
