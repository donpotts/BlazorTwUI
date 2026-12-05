namespace BlazorTwUI.Services;

using System.Globalization;
using System.Text;

/// <summary>How a column is summarised in the footer and in group headers.</summary>
public enum GridSummary
{
    None,
    Count,
    Sum,
    Average,
    Min,
    Max
}

/// <summary>Aggregates for the data grid. Non-numeric and null values are ignored (Count counts non-null values).</summary>
public static class GridAggregate
{
    public static double? Compute(GridSummary kind, IEnumerable<object?> values)
    {
        if (kind == GridSummary.None) return null;
        var present = values.Where(v => v is not null).ToList();
        if (kind == GridSummary.Count) return present.Count;

        var numbers = new List<double>();
        foreach (var v in present)
        {
            if (TryNumber(v, out var d)) numbers.Add(d);
        }
        if (numbers.Count == 0) return null;

        return kind switch
        {
            GridSummary.Sum => numbers.Sum(),
            GridSummary.Average => numbers.Average(),
            GridSummary.Min => numbers.Min(),
            GridSummary.Max => numbers.Max(),
            _ => null
        };
    }

    public static bool TryNumber(object? value, out double number)
    {
        number = 0;
        switch (value)
        {
            case null: return false;
            case bool: return false;
            case string s: return double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out number);
            case IConvertible c when value is not DateTime and not char:
                try { number = c.ToDouble(CultureInfo.InvariantCulture); return true; }
                catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException) { return false; }
            default: return false;
        }
    }

    public static string Label(GridSummary kind) => kind switch
    {
        GridSummary.Count => "Count",
        GridSummary.Sum => "Sum",
        GridSummary.Average => "Avg",
        GridSummary.Min => "Min",
        GridSummary.Max => "Max",
        _ => ""
    };

    /// <summary>Formats a summary value; without a format, whole numbers have no decimals and others show up to two.</summary>
    public static string Format(double value, string? format, IFormatProvider? provider = null) =>
        string.IsNullOrEmpty(format) ? value.ToString("#,##0.##", provider ?? CultureInfo.CurrentCulture) : value.ToString(format, provider ?? CultureInfo.CurrentCulture);
}

/// <summary>CSV export that is safe to open in a spreadsheet.</summary>
public static class GridCsv
{
    /// <summary>
    /// Quotes a field when needed and neutralises spreadsheet formulas: a cell that starts with =, +, -, @, tab or carriage return
    /// is prefixed with an apostrophe so it is read as text, not executed.
    /// </summary>
    public static string Escape(string? field)
    {
        var s = field ?? "";
        if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t' or '\r' && !LooksLikeNumber(s)) s = "'" + s;
        return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 || s.StartsWith(' ') || s.EndsWith(' ')
            ? "\"" + s.Replace("\"", "\"\"") + "\""
            : s;
    }

    // "-5" or "+3.2" are numbers, not formulas, and should stay numeric in the sheet.
    private static bool LooksLikeNumber(string s) =>
        s[0] is '-' or '+' && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    public static string Build(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(',', headers.Select(Escape))).Append("\r\n");
        foreach (var row in rows)
            sb.Append(string.Join(',', row.Select(Escape))).Append("\r\n");
        return sb.ToString();
    }
}

/// <summary>A minimal, dependency-free .xlsx writer (one sheet, text cells), so an Excel export needs no extra package or licence.</summary>
public static class GridXlsx
{
    public static byte[] Build(string sheetName, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows)
    {
        using var ms = new System.IO.MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            Add(zip, "[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
            Add(zip, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Add(zip, "xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"" + Esc(SafeName(sheetName)) + "\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Add(zip, "xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            var sb = new System.Text.StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
            Row(sb, headers);
            foreach (var r in rows) Row(sb, r);
            sb.Append("</sheetData></worksheet>");
            Add(zip, "xl/worksheets/sheet1.xml", sb.ToString());
        }
        return ms.ToArray();
    }

    private static void Row(System.Text.StringBuilder sb, IReadOnlyList<string?> cells)
    {
        sb.Append("<row>");
        foreach (var c in cells) sb.Append("<c t=\"inlineStr\"><is><t xml:space=\"preserve\">").Append(Esc(c ?? "")).Append("</t></is></c>");
        sb.Append("</row>");
    }

    private static void Add(System.IO.Compression.ZipArchive zip, string path, string xml)
    {
        var e = zip.CreateEntry(path);
        using var w = new System.IO.StreamWriter(e.Open(), new System.Text.UTF8Encoding(false));
        w.Write(xml);
    }

    // Excel sheet names: at most 31 characters, none of : \ / ? * [ ]
    private static string SafeName(string n)
    {
        var clean = new string(n.Where(ch => ":\\/?*[]".IndexOf(ch) < 0).ToArray()).Trim();
        return clean.Length == 0 ? "Data" : clean.Length > 31 ? clean[..31] : clean;
    }

    // Strip characters XML 1.0 forbids, then escape the five markup characters.
    private static string Esc(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch == 9 || ch == 10 || ch == 13 || (ch >= 32 && ch != 0xFFFE && ch != 0xFFFF && !char.IsSurrogate(ch)) || char.IsSurrogate(ch))
                sb.Append(ch switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", '\'' => "&apos;", _ => ch.ToString() });
        }
        return sb.ToString();
    }
}
