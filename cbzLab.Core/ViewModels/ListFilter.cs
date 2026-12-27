using cbzLab.Services;

namespace cbzLab.ViewModels;

/// <summary>Which of the open books the list shows: all of them, or those that still need something.</summary>
public sealed record ListFilter(string Label, Func<ComicFileViewModel, ValidationService, bool> Shows)
{
    public static readonly ListFilter Everything = new("All books", (_, _) => true);

    public static readonly IReadOnlyList<ListFilter> All = new[]
    {
        Everything,
        new ListFilter("Unsaved", (f, _) => f.IsDirty),
        new ListFilter("With problems", (f, v) => v.Validate(f.FileName, f.CurrentValues).Count > 0),
        Missing("No series", "Series"),
        Missing("No issue number", "Number"),
        Missing("No title", "Title"),
        Missing("No year", "Year"),
        Missing("No publisher", "Publisher"),
        Missing("No writer", "Writer"),
        Missing("No summary", "Summary"),
    };

    private static ListFilter Missing(string label, string tag) =>
        new(label, (f, _) => string.IsNullOrWhiteSpace(f.GetValue(tag)));

    //what a combo box shows
    public override string ToString() => Label;
}
