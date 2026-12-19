using System.Text;
using cbzLab.ViewModels;

namespace cbzLab.Services;

//the file list as a spreadsheet: one row per book, the grid's columns after its name and path.
//RFC 4180 quoting; the caller writes it as UTF-8 with a BOM, so Excel reads accented names right
public static class CsvExport
{
    public static string Build(IEnumerable<ComicFileViewModel> files, IReadOnlyList<(string Tag, string Label)> columns)
    {
        var sb = new StringBuilder();
        AppendRow(sb, new[] { "File", "Path" }.Concat(columns.Select(c => c.Label)));
        foreach (var file in files)
            AppendRow(sb, new[] { file.FileName, file.Path }.Concat(columns.Select(c => file.GetValue(c.Tag))));
        return sb.ToString();
    }

    private static void AppendRow(StringBuilder sb, IEnumerable<string> cells)
    {
        sb.AppendJoin(',', cells.Select(Quote));
        sb.Append("\r\n");
    }

    //quoted only when it has to be: a comma, a quote, a line break, or space at either end
    public static string Quote(string value)
    {
        var needs = value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0
                    || (value.Length > 0 && (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1])));
        return needs ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}
