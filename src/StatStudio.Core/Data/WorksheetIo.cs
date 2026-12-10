using System.Text;
using ClosedXML.Excel;

namespace StatStudio.Core.Data;

/// <summary>
/// Reads and writes a <see cref="Worksheet"/> as delimited text (CSV / TSV).
/// Delimiter and a header row are auto-detected. (xlsx support is added in Phase 5.)
/// </summary>
public static class WorksheetIo
{
    private static readonly char[] Delimiters = { ',', '\t', ';' };

    internal static StreamReader OpenText(string path)
    {
        var input = File.OpenRead(path);
        try
        {
            if (input.Length > 64L * 1024 * 1024) throw new FormatException("Text file exceeds 64 MiB.");
            Span<byte> prefix = stackalloc byte[4];
            int n = input.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
            var bytes = prefix[..n];
            Encoding[] encodings = {
                new UTF32Encoding(false, true, true), new UTF32Encoding(true, true, true),
                new UnicodeEncoding(false, true, true), new UnicodeEncoding(true, true, true),
                new UTF8Encoding(true, true)
            };
            foreach (var encoding in encodings)
            {
                if (!bytes.StartsWith(encoding.Preamble)) continue;
                input.Position = 0;
                return new StreamReader(input, encoding, detectEncodingFromByteOrderMarks: false);
            }
            input.Position = 0;
            return new StreamReader(input, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false);
        }
        catch { input.Dispose(); throw; }
    }

    public static Worksheet ReadCsv(string path, bool? hasHeader = null, bool detectDelimiter = false)
    {
        using var reader = OpenText(path);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        char? delimiter = ext switch { ".tsv" => '\t', ".csv" => ',', _ => null };
        var ws = ReadDelimited(reader, hasHeader, detectDelimiter ? null : delimiter);
        ws.Name = Path.GetFileNameWithoutExtension(path);
        return ws;
    }

    public static Worksheet ReadCsv(TextReader reader, bool? hasHeader = null) =>
        ReadDelimited(reader, hasHeader, null);

    private static Worksheet ReadDelimited(TextReader reader, bool? hasHeader, char? delimiter)
    {
        var text = reader.ReadToEnd();
        if (text.Length == 0) return new Worksheet();

        char delim = delimiter ?? DetectDelimiter(text);
        var rows = ParseRecords(text, delim);
        while (rows.Count > 0 && rows[^1].All(string.IsNullOrEmpty)) rows.RemoveAt(rows.Count - 1);
        if (rows.Count == 0) return new Worksheet();

        bool header = hasHeader ?? LooksLikeHeader(rows);
        return FromRows(rows, header);
    }

    public static void WriteCsv(Worksheet ws, string path, char delim = ',')
    {
        AtomicFile.Write(path, temp =>
        {
            using var writer = new StreamWriter(temp, false, new UTF8Encoding(false));
            WriteCsv(ws, writer, delim);
        });
    }

    public static void WriteCsv(Worksheet ws, TextWriter writer, char delim = ',')
    {
        writer.WriteLine(string.Join(delim, ws.Columns.Select(c => Escape(c.Name, delim))));
        for (int r = 0; r < ws.RowCount; r++)
        {
            var cells = ws.Columns.Select(c => Escape(c[r] ?? string.Empty, delim));
            writer.WriteLine(string.Join(delim, cells));
        }
    }

    // ---- Excel (.xlsx) -----------------------------------------------------

    public static Worksheet ReadXlsx(string path, bool? hasHeader = null)
    {
        using var input = File.OpenRead(path);
        if (input.Length > 64L * 1024 * 1024) throw new FormatException("Workbook exceeds 64 MiB.");
        using (var archive = new System.IO.Compression.ZipArchive(input,
                   System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true))
            if (archive.Entries.Sum(entry => entry.Length) > 128L * 1024 * 1024)
                throw new FormatException("Expanded workbook exceeds 128 MiB.");
        input.Position = 0;
        using var wb = new XLWorkbook(input);
        var sheet = wb.Worksheets.First();
        var range = sheet.RangeUsed();
        var result = new Worksheet { Name = Path.GetFileNameWithoutExtension(path) };
        if (range is null) return result;

        int nRows = range.RowCount(), nCols = range.ColumnCount();
        Worksheet.CheckSize(nRows, nCols);
        var rows = new List<List<string>>(nRows);
        for (int r = 1; r <= nRows; r++)
        {
            var cells = new List<string>(nCols);
            for (int c = 1; c <= nCols; c++) cells.Add(range.Cell(r, c).GetString());
            rows.Add(cells);
        }
        bool header = hasHeader ?? LooksLikeHeader(rows);
        var ws = FromRows(rows, header);
        ws.Name = result.Name;
        return ws;
    }

    public static void WriteXlsx(Worksheet ws, string path)
    {
        using var wb = new XLWorkbook();
        var sheet = wb.AddWorksheet(SafeSheetName(ws.Name));
        for (int j = 0; j < ws.ColumnCount; j++)
            sheet.Cell(1, j + 1).Value = ws.Columns[j].Name;

        for (int r = 0; r < ws.RowCount; r++)
            for (int j = 0; j < ws.ColumnCount; j++)
            {
                var raw = ws.Columns[j][r];
                if (string.IsNullOrEmpty(raw)) continue;
                if (ws.Columns[j].Type == ColumnType.Numeric && DataColumn.TryParse(raw, out var num))
                    sheet.Cell(r + 2, j + 1).Value = num;
                else
                    sheet.Cell(r + 2, j + 1).Value = raw;
            }
        sheet.Row(1).Style.Font.Bold = true;
        sheet.Columns().AdjustToContents();
        AtomicFile.Write(path, temp => wb.SaveAs(temp));
    }

    private static string SafeSheetName(string name)
    {
        var clean = new string((name ?? "Sheet1").Where(c => "[]:*?/\\".IndexOf(c) < 0).ToArray());
        if (clean.Length == 0) clean = "Sheet1";
        return clean.Length > 31 ? clean[..31] : clean;
    }

    // ---- helpers -----------------------------------------------------------

    private static Worksheet FromRows(List<List<string>> rows, bool header)
    {
        var ws = new Worksheet();
        if (rows.Count == 0) return ws;

        int cols = rows.Max(r => r.Count);
        Worksheet.CheckSize(rows.Count, cols);
        int dataStart = header ? 1 : 0;

        for (int j = 0; j < cols; j++)
        {
            string name = header && j < rows[0].Count && rows[0][j].Length > 0
                ? rows[0][j]
                : Worksheet.DefaultName(j + 1);
            var col = ws.AddColumn(name);
            for (int r = dataStart; r < rows.Count; r++)
                col.Add(j < rows[r].Count ? rows[r][j] : null);
            col.Type = col.LooksNumeric() ? ColumnType.Numeric : ColumnType.Text;
        }
        return ws;
    }

    /// <summary>
    /// The first row is treated as a header when either (a) some column has a
    /// non-numeric heading sitting above numeric data, or (b) the whole first row
    /// is non-numeric labels (the conventional default, also covers all-text data).
    /// </summary>
    private static bool LooksLikeHeader(List<List<string>> rows)
    {
        if (rows.Count == 0) return false;
        int cols = rows.Max(r => r.Count);

        // (a) strong signal: a text heading above a numeric column.
        for (int j = 0; j < cols; j++)
        {
            if (j >= rows[0].Count) continue;
            bool headerNonNumeric = rows[0][j].Length > 0 && !DataColumn.TryParse(rows[0][j], out _);
            if (!headerNonNumeric) continue;
            for (int r = 1; r < rows.Count; r++)
                if (j < rows[r].Count && DataColumn.TryParse(rows[r][j], out _)) return true;
        }

        // (b) first row is entirely non-numeric labels.
        bool anyValue = false;
        foreach (var cell in rows[0])
        {
            if (cell.Length == 0) continue;
            anyValue = true;
            if (DataColumn.TryParse(cell, out _)) return false;
        }
        return anyValue;
    }

    /// <summary>
    /// Sniffs the delimiter from the first few records. Sampling only the header row
    /// misreads files whose heading has no delimiter, and an all-zero tally must resolve
    /// to comma explicitly rather than relying on the sort being stable.
    /// </summary>
    private static char DetectDelimiter(string text)
    {
        const int SampleRecords = 5;
        var counts = Delimiters.ToDictionary(d => d, _ => 0);
        bool inQuotes = false;
        int records = 0;
        for (int i = 0; i < text.Length && records < SampleRecords; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < text.Length && text[i + 1] == '"') { i++; continue; }
                inQuotes = !inQuotes;
            }
            else if (!inQuotes && (c == '\r' || c == '\n'))
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                records++;
            }
            else if (!inQuotes && counts.ContainsKey(c)) counts[c]++;
        }
        if (counts.Values.Max() == 0) return ',';
        return Delimiters.OrderByDescending(d => counts[d]).First();
    }

    /// <summary>Parses logical records, retaining newlines that occur inside quoted fields.</summary>
    private static List<List<string>> ParseRecords(string text, char delim)
    {
        var rows = new List<List<string>>();
        var fields = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        bool recordStarted = false;
        bool closedQuote = false;
        int parsedFields = 0;
        void FinishField()
        {
            if (++parsedFields > 2_000_000 || fields.Count >= 16_384)
                throw new FormatException("Delimited data exceeds the worksheet size limit.");
            fields.Add(sb.ToString());
            sb.Clear();
        }
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                    else { inQuotes = false; closedQuote = true; }
                }
                else sb.Append(c);
            }
            else if (c == '"')
            {
                if (sb.Length != 0 || closedQuote) throw new FormatException("Quote inside an unquoted field.");
                inQuotes = true;
                recordStarted = true;
            }
            else if (c == delim) { closedQuote = false; FinishField(); recordStarted = true; }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                FinishField();
                rows.Add(fields);
                fields = new List<string>();
                sb.Clear();
                recordStarted = false;
                closedQuote = false;
            }
            else if (closedQuote) throw new FormatException("Unexpected character after a closing quote.");
            else { sb.Append(c); recordStarted = true; }
        }
        if (inQuotes) throw new FormatException("Unterminated quoted field in delimited text.");
        if (recordStarted || fields.Count > 0 || sb.Length > 0)
        {
            FinishField();
            rows.Add(fields);
        }
        return rows;
    }

    private static string Escape(string value, char delim)
    {
        if (value.IndexOf(delim) < 0 && value.IndexOf('"') < 0 &&
            value.IndexOf('\n') < 0 && value.IndexOf('\r') < 0)
            return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
