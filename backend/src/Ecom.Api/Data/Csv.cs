using System.Text;

namespace Ecom.Api.Data;

/// <summary>Minimal RFC 4180 reader/writer. Accepts , or ; as the separator (Excel in Vietnamese locales writes ;).</summary>
public static class Csv
{
    public static List<List<string>> Parse(string text)
    {
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var firstLineEnd = text.IndexOfAny(new[] { '\r', '\n' });
        var header = firstLineEnd < 0 ? text : text[..firstLineEnd];
        var sep = header.Contains(';') && !header.Contains(',') ? ';' : ',';

        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(c);
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == sep) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                if (row.Count > 1 || row[0].Length > 0) rows.Add(row); // skip blank lines
                row = new List<string>();
            }
            else cell.Append(c);
        }
        if (quoted) throw new FormatException("A quoted value is not closed");
        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
        }
        return rows;
    }

    /// <summary>Quotes when needed and defuses spreadsheet formulas (a cell starting with = + - @ would run in Excel).</summary>
    public static string Cell(object? value)
    {
        var s = value switch
        {
            null => "",
            DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss"),
            bool b => b ? "true" : "false",
            _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "",
        };
        if (s.Length > 0 && (s[0] is '=' or '+' or '@' || (s[0] == '-' && !long.TryParse(s, out _)))) s = "'" + s;
        if (s.IndexOfAny(new[] { ',', ';', '"', '\r', '\n' }) >= 0) s = "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }

    public static string Write(IEnumerable<string> header, IEnumerable<IEnumerable<object?>> rows)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(",", header)).Append("\r\n");
        foreach (var r in rows) sb.Append(string.Join(",", r.Select(Cell))).Append("\r\n");
        return sb.ToString();
    }
}
