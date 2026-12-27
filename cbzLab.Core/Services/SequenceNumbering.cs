using System.Globalization;
using cbzLab.ViewModels;

namespace cbzLab.Services;

/// <summary>Consecutive issue numbers for several books, in the order their file names count ("2" before "10").</summary>
public static class SequenceNumbering
{
    public static List<(ComicFileViewModel File, string Number)> Plan(IEnumerable<ComicFileViewModel> files, int first)
    {
        var ordered = files.ToList();
        ordered.Sort((a, b) => ArchiveService.NaturalCompare(a.FileName, b.FileName));
        return ordered.Select((f, i) => (f, (first + i).ToString(CultureInfo.InvariantCulture))).ToList();
    }
}
