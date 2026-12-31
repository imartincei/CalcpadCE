using System;

namespace Calcpad.Core
{
    public partial class ExpressionParser
    {
        /// <summary>Marks a source that carries base64 data instead of naming a file</summary>
        internal const string DataUri = "data:";
        /// <summary>How much of a malformed source an error quotes, so a payload is not printed whole.</summary>
        private const int DataUriErrorLength = 32;
        private const string CsvMime = "text/csv";
        private const string XlsxMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
        private const string XlsmMime = "application/vnd.ms-excel.sheet.macroEnabled.12";
        public bool AllowDataWrite { get; set; } = true;

        /// <summary>The extension an embedded source stands for, read from its MIME type.</summary>
        private static ReadOnlySpan<char> MimeExtension(ReadOnlySpan<char> mime) =>
            mime.StartsWith(CsvMime, StringComparison.OrdinalIgnoreCase) ? "csv" :
            mime.StartsWith(XlsxMime, StringComparison.OrdinalIgnoreCase) ? "xlsx" :
            mime.StartsWith(XlsmMime, StringComparison.OrdinalIgnoreCase) ? "xlsm" :
            throw Exceptions.FileFormatNotSupported(mime.ToString());

        /// <summary>The MIME type a file is embedded under, from its extension.</summary>
        internal static string ExtensionMime(ReadOnlySpan<char> ext) =>
            ext.Equals("xlsx", StringComparison.OrdinalIgnoreCase) ? XlsxMime :
            ext.Equals("xlsm", StringComparison.OrdinalIgnoreCase) ? XlsmMime :
            CsvMime;

        private readonly ref struct ReadWriteOptions
        {
            internal readonly ReadOnlySpan<char> Name;
            internal readonly ReadOnlySpan<char> Path;
            internal readonly ReadOnlySpan<char> Ext;
            internal readonly ReadOnlySpan<char> Sheet;
            internal readonly ReadOnlySpan<char> Start;
            internal readonly ReadOnlySpan<char> End;
            /// <summary>The base64 payload of a "data:" source, which is read instead of a file.</summary>
            internal readonly ReadOnlySpan<char> Data;
            internal readonly string FullPath;
            internal readonly char Type = 'R';
            internal readonly char Separator = ',';
            internal readonly bool Append = false;
            internal readonly bool IsExcel;
            internal readonly bool IsHp;

            // #read Name from Path.Ext@Sheet!Start:End Type=T
            // #read M from filename.xlsx@Sheet1!A1:B2 type=[R|C|D|L|U|S]
            // #read M from filename.xlsx@Sheet1 (when range is missing the whole sheet is read)
            // #read M from filename.xlsm!A1:B2 (when sheet is missing the first sheet is read)
            // #read M from filename.xls@Sheet1!A1:B2 (when type is missing R is assumed)
            // #read M from filename.csv@R1C1:R2C2 type=[R|C|D|L|U|S] sep=,
            // #read M from filename.txt@R1C1:R2C2 type=[R|C|D|L|U|S] sep=

            // #write Name to Path.Ext@Sheet!Start:End Type=T
            // #write M to filename.xlsx@Sheet1!A1:B2 type=[Y|N]
            // #write M to filename.xlsm@Sheet1!A1:B2 (when type is missing N is assumed)
            // #write M to filename.xls@Sheet1!A1:B2

            // #write Name to Path.Ext@Sheet!Start:End Type=T sep=S
            // #write M to filename.csv@R1C1:R2C2 type=[Y|N] sep=,
            // #write M to filename.txt@R1C1:R2C2 type=[Y|N] sep=

            // #append Name to Path.Ext@Sheet!Start:End Type=T sep=S
            // #append M to filename.csv@R1C1:R2C2 type=[Y|N] sep=,
            // #append M to filename.txt@R1C1:R2C2 type=[Y|N] sep=

            private static string ResolveFullPath(string rawPath, string sourceDir, PathRoots pathRoots, bool isOutput, string worksheet)
            {
                var reference = rawPath;
                if (pathRoots != null && !pathRoots.TryExpand(rawPath, out rawPath, out var tokenError))
                    throw new MathParserException(tokenError, "CPD-1106", CalcpadErrorKind.Syntax);

                var path = Environment.ExpandEnvironmentVariables(rawPath);
                var fullPath = sourceDir != null
                    ? System.IO.Path.GetFullPath(path, sourceDir)
                    : System.IO.Path.GetFullPath(path);
                // Output targets are never looked up or fetched.
                if (isOutput)
                    return fullPath;
                fullPath = FileReferences.ResolveData(fullPath, worksheet);
                return FileReferences.ReadError(fullPath, reference) is { } error
                    ? throw new MathParserException(error, "CPD-1107", CalcpadErrorKind.Values)
                    : fullPath;
            }

            /// <summary>A source (up to its options) whose last path segment is a GUID with no extension.</summary>
            internal static bool IsIdSource(ReadOnlySpan<char> s, out int end)
            {
                end = s.IndexOfAny('@', '!');
                if (end < 0)
                    end = s.Length;
                foreach (var option in (ReadOnlySpan<string>)[" type=", " sep="])
                {
                    var i = s[..end].IndexOf(option, StringComparison.OrdinalIgnoreCase);
                    if (i >= 0)
                        end = i;
                }
                var source = s[..end].TrimEnd();
                end = source.Length;
                return Guid.TryParse(source[(source.LastIndexOfAny('/', '\\') + 1)..], out _);
            }

            internal ReadWriteOptions(ReadOnlySpan<char> s, int command, string sourceDir = null, PathRoots pathRoots = null,
                string worksheet = null)
            {
                if (command > 0)
                    Type = 'N';
                var ts = new TextSpan(s);
                var i0 = 0;
                var len = s.Length;
                Search(s, ' ');
                if (i0 == len)
                    return;

                ts.Reset(i0);
                Search(s, ' ');
                ts.ExpandTo(i0 == len ? i0 : i0 - 1);
                Name = ts.Cut();
                if (!Validator.IsVariable(Name.ToString()))
                    throw Exceptions.InvalidVariableName(Name.ToString());

                if (i0 == len)
                    return;

                ts.Reset(i0);
                Search(s, ' ');
                ts.ExpandTo(i0 == len ? i0 : i0 - 1);
                var keyword = ts.Cut();
                if (!keyword.Equals(command == 0 ? "from" : "to", StringComparison.OrdinalIgnoreCase))
                    throw Exceptions.InvalidSyntax(keyword.ToString());

                if (i0 == len)
                    throw Exceptions.MissingFileName();

                ts.Reset(i0);
                int i1;
                ReadOnlySpan<char> dataExt = default;
                string idPath = null;
                if (s[i0..].StartsWith(DataUri, StringComparison.OrdinalIgnoreCase))
                {
                    // Base64 holds none of the characters that delimit what follows the source,
                    // so a sheet and a range are written after a payload as after a file name.
                    var end = s[i0..].IndexOfAny(' ', '@', '!');
                    i1 = end < 0 ? len : i0 + end;

                    var uri = s[i0..i1];
                    var comma = uri.IndexOf(',');
                    // Data is a source to read, never a target to write to.
                    if (comma < 0 || command > 0)
                        throw Exceptions.InvalidSyntax(uri[..Math.Min(uri.Length, DataUriErrorLength)].ToString());

                    dataExt = MimeExtension(uri[DataUri.Length..comma]);
                    Data = uri[(comma + 1)..];
                    i0 = i1 - 1;
                }
                else if (IsIdSource(s[i0..], out var idEnd))
                {
                    // The file is named by id, so its extension comes from the file it resolves to.
                    i1 = i0 + idEnd;
                    Path = s[i0..i1];
                    idPath = ResolveFullPath(Path.ToString(), sourceDir, pathRoots, command > 0, worksheet);
                    dataExt = System.IO.Path.GetExtension(idPath).TrimStart('.');
                    i0 = i1 - 1;
                }
                else
                {
                    i1 = len;
                    while (i1 >= 0) { if (s[--i1] == '.') break; }
                    ts.ExpandTo(i1);
                    Path = ts.Cut();
                    ++i1;
                }
                ts.Reset(i1);
                bool HasSheet = false, hasStart = false, hasEnd = false;
                for (int i = i1; i < len; ++i)
                {
                    var c = s[i];
                    switch (c)
                    {
                        case '@':
                            HasSheet = true;
                            Ext = ts.Cut();
                            ts.Reset(i + 1);
                            break;
                        case '!':
                            hasStart = true;
                            if (HasSheet)
                                Sheet = ts.Cut();
                            else
                                Ext = ts.Cut();

                            ts.Reset(i + 1);
                            break;
                        case ':':
                            hasEnd = true;
                            Start = ts.Cut();
                            ts.Reset(i + 1);
                            break;
                        case ' ':
                            break;
                        default:
                            ts.Expand();
                            break;
                    }
                    i0 = i;
                    if (c == ' ')
                        break;
                }
                if (!Data.IsEmpty || idPath is not null)
                    Ext = dataExt;

                IsExcel = Ext.StartsWith("xls", StringComparison.OrdinalIgnoreCase);
                if (!IsExcel)
                    hasStart = HasSheet;

                if (hasEnd)
                    End = ts.Cut();
                else if (hasStart)
                    Start = ts.Cut();
                else if (HasSheet)
                    Sheet = ts.Cut();
                else if (Ext.IsEmpty)
                {
                    Ext = ts.Cut();
                    IsExcel = Ext.StartsWith("xls", StringComparison.OrdinalIgnoreCase);
                }
                if (idPath is not null)
                    FullPath = idPath;
                else if (Data.IsEmpty)
                    FullPath = ResolveFullPath($"{Path}.{Ext}", sourceDir, pathRoots, command > 0, worksheet);
                Append = command == 2;
                ++i0;
                for (int i = 0; i < 2; ++i)
                {
                    if (i0 == len)
                        return;
                    ts.Reset(i0);
                    Search(s, '=');
                    ts.ExpandTo(i0 - 1);
                    keyword = ts.Cut();
                    ts.Reset(i0);
                    Search(s, ' ');
                    ts.ExpandTo(i0 == len ? i0 : i0 - 1);
                    var option = ts.Cut();
                    if (keyword.Length > 0)
                    {
                        if (option.IsEmpty)
                            throw Exceptions.InvalidSyntax(keyword.ToString());

                        if (keyword.Equals("type", StringComparison.OrdinalIgnoreCase))
                        {
                            if (option.Length == 4)
                            {
                                if (option.EndsWith("_hp", StringComparison.OrdinalIgnoreCase))
                                    IsHp = true;
                                else
                                    throw Exceptions.InvalidSyntax(option.ToString());
                            }
                            else
                            {
                                IsHp = false;
                                if (option.Length != 1)
                                    throw Exceptions.InvalidSyntax(option.ToString());
                            }
                            Type = option[0];
                        }
                        else if (keyword.Equals("sep", StringComparison.OrdinalIgnoreCase))
                        {
                            if (option.Length != 3 || option[0] != '\'' || option[2] != '\'')
                                throw Exceptions.InvalidSyntax(option.ToString());

                            Separator = option[1];
                        }
                        else
                            throw Exceptions.InvalidSyntax(keyword.ToString());
                    }
                }
                void Search(ReadOnlySpan<char> s, char c)
                {
                    while (i0 < len) { if (s[i0++] == c) break; }
                }
            }
        }
    }
}
