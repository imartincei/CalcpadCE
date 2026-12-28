using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web;

namespace Calcpad.Core
{
    /// <summary>
    /// A rectangular grid of text. The indexer and <see cref="Rows"/> are 0-based.
    /// The methods that take row and column numbers are 1-based and throw on a number out of range.
    /// </summary>
    public sealed class StringTable
    {
        private readonly string[,] _cells;

        public int RowCount => _cells.GetLength(0);
        public int ColCount => _cells.GetLength(1);

        public StringTable(int rows, int cols)
        {
            _cells = new string[rows, cols];
            for (var r = 0; r < rows; ++r)
                for (var c = 0; c < cols; ++c)
                    _cells[r, c] = string.Empty;
        }

        /// <summary>A table from rows of cells. Short rows are padded with empty cells.</summary>
        public static StringTable FromRows(IReadOnlyList<IReadOnlyList<string>> rows)
        {
            var cols = 0;
            foreach (var row in rows)
                cols = Math.Max(cols, row.Count);

            var table = new StringTable(rows.Count, cols);
            for (var r = 0; r < rows.Count; ++r)
                for (var c = 0; c < rows[r].Count; ++c)
                    table._cells[r, c] = rows[r][c] ?? string.Empty;

            return table;
        }

        public string this[int row, int col]
        {
            get => _cells[row, col];
            set => _cells[row, col] = value ?? string.Empty;
        }

        public IEnumerable<string[]> Rows()
        {
            for (var r = 0; r < RowCount; ++r)
            {
                var row = new string[ColCount];
                for (var c = 0; c < row.Length; ++c)
                    row[c] = _cells[r, c];

                yield return row;
            }
        }

        public StringTable Clone()
        {
            var t = new StringTable(RowCount, ColCount);
            Array.Copy(_cells, t._cells, _cells.Length);
            return t;
        }

        public string Cell(string who, int row, int col)
        {
            CheckRow(who, row);
            CheckCol(who, col);
            return _cells[row - 1, col - 1];
        }

        public void SetCell(string who, int row, int col, string value)
        {
            CheckRow(who, row);
            CheckCol(who, col);
            _cells[row - 1, col - 1] = value ?? string.Empty;
        }

        public static StringTable Split(string text, string rowDelimiter, string columnDelimiter)
        {
            var rows = string.IsNullOrEmpty(rowDelimiter) ? [text] : text.Split(rowDelimiter);
            var cells = new List<IReadOnlyList<string>>(rows.Length);
            foreach (var row in rows)
                cells.Add(string.IsNullOrEmpty(columnDelimiter) ? [row] : row.Split(columnDelimiter));

            return FromRows(cells);
        }

        /// <summary>Rows are joined with the row delimiter. Without a column delimiter every cell is joined with it.</summary>
        public string Join(string rowDelimiter, string columnDelimiter)
        {
            var sb = new StringBuilder();
            if (string.IsNullOrEmpty(columnDelimiter))
            {
                var first = true;
                foreach (var cell in _cells)
                {
                    if (!first)
                        sb.Append(rowDelimiter);

                    sb.Append(cell);
                    first = false;
                }
                return sb.ToString();
            }
            for (var r = 0; r < RowCount; ++r)
            {
                if (r > 0)
                    sb.Append(rowDelimiter);

                for (var c = 0; c < ColCount; ++c)
                {
                    if (c > 0)
                        sb.Append(columnDelimiter);

                    sb.Append(_cells[r, c]);
                }
            }
            return sb.ToString();
        }

        public StringTable Row(string who, int row) => ExtractRows(who, [row]);

        public StringTable Col(string who, int col) => ExtractCols(who, [col]);

        public StringTable ExtractRows(string who, IReadOnlyList<int> rows)
        {
            var t = new StringTable(rows.Count, ColCount);
            for (var i = 0; i < rows.Count; ++i)
            {
                CheckRow(who, rows[i]);
                for (var c = 0; c < ColCount; ++c)
                    t._cells[i, c] = _cells[rows[i] - 1, c];
            }
            return t;
        }

        public StringTable ExtractCols(string who, IReadOnlyList<int> cols)
        {
            var t = new StringTable(RowCount, cols.Count);
            for (var j = 0; j < cols.Count; ++j)
            {
                CheckCol(who, cols[j]);
                for (var r = 0; r < RowCount; ++r)
                    t._cells[r, j] = _cells[r, cols[j] - 1];
            }
            return t;
        }

        /// <summary>The cells from (r1; c1) to (r2; c2). Corners given in reverse order are swapped.</summary>
        public StringTable SubTable(string who, int r1, int c1, int r2, int c2)
        {
            if (r2 < r1)
                (r1, r2) = (r2, r1);

            if (c2 < c1)
                (c1, c2) = (c2, c1);

            CheckRow(who, r1);
            CheckRow(who, r2);
            CheckCol(who, c1);
            CheckCol(who, c2);
            var t = new StringTable(r2 - r1 + 1, c2 - c1 + 1);
            for (var r = 0; r < t.RowCount; ++r)
                for (var c = 0; c < t.ColCount; ++c)
                    t._cells[r, c] = _cells[r1 - 1 + r, c1 - 1 + c];

            return t;
        }

        public StringTable Transpose()
        {
            var t = new StringTable(ColCount, RowCount);
            for (var r = 0; r < RowCount; ++r)
                for (var c = 0; c < ColCount; ++c)
                    t._cells[c, r] = _cells[r, c];

            return t;
        }

        /// <summary>Side by side. A shorter table is padded with empty cells.</summary>
        public static StringTable Augment(IReadOnlyList<StringTable> tables)
        {
            var rows = 0;
            var cols = 0;
            foreach (var t in tables)
            {
                rows = Math.Max(rows, t.RowCount);
                cols += t.ColCount;
            }
            var result = new StringTable(rows, cols);
            var offset = 0;
            foreach (var t in tables)
            {
                for (var r = 0; r < t.RowCount; ++r)
                    for (var c = 0; c < t.ColCount; ++c)
                        result._cells[r, offset + c] = t._cells[r, c];

                offset += t.ColCount;
            }
            return result;
        }

        /// <summary>One below the other. A narrower table is padded with empty cells.</summary>
        public static StringTable Stack(IReadOnlyList<StringTable> tables)
        {
            var rows = 0;
            var cols = 0;
            foreach (var t in tables)
            {
                rows += t.RowCount;
                cols = Math.Max(cols, t.ColCount);
            }
            var result = new StringTable(rows, cols);
            var offset = 0;
            foreach (var t in tables)
            {
                for (var r = 0; r < t.RowCount; ++r)
                    for (var c = 0; c < t.ColCount; ++c)
                        result._cells[offset + r, c] = t._cells[r, c];

                offset += t.RowCount;
            }
            return result;
        }

        public string RowToJson(string who, int row)
        {
            CheckRow(who, row);
            var sb = new StringBuilder();
            AppendRow(sb, row - 1);
            return sb.ToString();
        }

        public string ColToJson(string who, int col)
        {
            CheckCol(who, col);
            var sb = new StringBuilder("[");
            for (var r = 0; r < RowCount; ++r)
            {
                if (r > 0)
                    sb.Append(", ");

                AppendJson(sb, _cells[r, col - 1]);
            }
            return sb.Append(']').ToString();
        }

        public string ToJson()
        {
            var sb = new StringBuilder("[");
            for (var r = 0; r < RowCount; ++r)
            {
                if (r > 0)
                    sb.Append(", ");

                AppendRow(sb, r);
            }
            return sb.Append(']').ToString();
        }

        /// <summary>The table as a numeric matrix literal, for example <c>[1; 2 | 3; 4]</c>.</summary>
        public string ToMatrixLiteral(bool keepUnits)
        {
            if (RowCount == 1 && ColCount == 1)
                return Number(0, 0, keepUnits);

            var sb = new StringBuilder("[");
            for (var r = 0; r < RowCount; ++r)
            {
                if (r > 0)
                    sb.Append(" | ");

                for (var c = 0; c < ColCount; ++c)
                {
                    if (c > 0)
                        sb.Append("; ");

                    sb.Append(Number(r, c, keepUnits));
                }
            }
            return sb.Append(']').ToString();
        }

        /// <summary>The table as the report shows a matrix, with the text of each cell HTML-encoded.</summary>
        public string ToHtml()
        {
            var sb = new StringBuilder("<span class=\"matrix\">");
            for (var r = 0; r < RowCount; ++r)
            {
                sb.Append("<span class=\"tr\"><span class=\"td\"></span>");
                for (var c = 0; c < ColCount; ++c)
                    sb.Append("<span class=\"td\">").Append(HttpUtility.HtmlEncode(_cells[r, c])).Append("</span>");

                sb.Append("<span class=\"td\"></span></span>");
            }
            return sb.Append("</span>").ToString();
        }

        /// <summary>The table as an HTML table, with the cells HTML-encoded and the first rows as headers.</summary>
        public string ToHtmlTable(int headerRows, string cssClass = "bordered")
        {
            var sb = new StringBuilder(string.IsNullOrWhiteSpace(cssClass) ?
                "<table>" : $"<table class=\"{HttpUtility.HtmlEncode(cssClass)}\">");
            for (var r = 0; r < RowCount; ++r)
            {
                var tag = r < headerRows ? "th" : "td";
                sb.Append("<tr>");
                for (var c = 0; c < ColCount; ++c)
                    sb.Append($"<{tag}>{HttpUtility.HtmlEncode(_cells[r, c]).Replace("\n", "<br>")}</{tag}>");

                sb.Append("</tr>");
            }
            return sb.Append("</table>").ToString();
        }

        /// <summary>The table cut or padded with empty cells to the given size.</summary>
        public StringTable Resize(int rows, int cols)
        {
            var t = new StringTable(rows, cols);
            for (var r = Math.Min(rows, RowCount) - 1; r >= 0; --r)
                for (var c = Math.Min(cols, ColCount) - 1; c >= 0; --c)
                    t._cells[r, c] = _cells[r, c];

            return t;
        }

        private string Number(int row, int col, bool keepUnits)
        {
            var text = _cells[row, col].Trim();
            if (!keepUnits)
            {
                if (StringCalculator.TryParseNumber(text, out var d))
                    return d.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                for (var i = text.Length; i > 0; --i)
                    if (double.TryParse(text.AsSpan(0, i), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d))
                        return text;
            }
            throw Exceptions.TableCellNotNumber(row + 1, col + 1, _cells[row, col]);
        }

        private void AppendRow(StringBuilder sb, int row)
        {
            sb.Append('[');
            for (var c = 0; c < ColCount; ++c)
            {
                if (c > 0)
                    sb.Append(", ");

                AppendJson(sb, _cells[row, c]);
            }
            sb.Append(']');
        }

        private static void AppendJson(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < ' ')
                            sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        private void CheckRow(string who, int row)
        {
            if (row < 1 || row > RowCount)
                throw Exceptions.TableRowOutOfRange(who, row, RowCount);
        }

        private void CheckCol(string who, int col)
        {
            if (col < 1 || col > ColCount)
                throw Exceptions.TableColumnOutOfRange(who, col, ColCount);
        }
    }
}
