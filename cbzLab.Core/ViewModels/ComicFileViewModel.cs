using Avalonia.Media.Imaging;
using cbzLab.Services;

namespace cbzLab.ViewModels;

/// <summary>
/// One open archive: path, raw ComicInfo.xml bytes, saved vs current values,
/// dirty state, detected page count, and the derived sidebar subtitle.
/// </summary>
public class ComicFileViewModel : ViewModelBase
{
    private string _path = "";
    public string Path
    {
        get => _path;
        private set
        {
            _path = value;
            _fileName = null;
        }
    }

    //kept, because on android the name is a query to another app, and sorting and filtering ask for it a lot
    private string? _fileName;
    public string FileName => _fileName ??= ArchiveStorage.Current.Name(Path);

    //as of the last read or write here. asked for by the grid on the ui thread, so never read from disk
    //there if it can be helped: on a share that's gone quiet that would freeze the window
    public string FileSizeDisplay => Disk.Length switch
    {
        null => "",
        < 1024 => $"{Disk.Length} B",
        < 1024 * 1024 => $"{Disk.Length / 1024.0:0.#} KB",
        _ => $"{Disk.Length / (1024.0 * 1024):0.#} MB",
    };

    public long FileSize => Disk.Length ?? 0;

    public string ModifiedDisplay => Disk.Modified?.ToString("g") ?? "";

    private (long? Length, DateTime? Modified)? _disk;
    private (long? Length, DateTime? Modified) Disk => _disk ??= ReadDisk(Path);

    private static (long? Length, DateTime? Modified) ReadDisk(string path)
    {
        try
        {
            return ArchiveStorage.Current.Stat(path);
        }
        catch
        {
            return (null, null);
        }
    }

    //format of the archive as it exists on disk
    public ArchiveFormat Format { get; set; }

    //raw xml bytes as read from the archive; writes are applied on top of these
    //so complex elements such as <Pages> survive a round trip untouched
    public byte[]? RawXml { get; set; }

    //last state on disk vs live edits in the form
    public Dictionary<string, string> SavedValues { get; private set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> CurrentValues { get; private set; } = new(StringComparer.Ordinal);

    public int DetectedPageCount { get; set; }

    private bool _isDirty;
    public bool IsDirty
    {
        get => _isDirty;
        private set => SetProperty(ref _isDirty, value);
    }

    private string _subtitle = "";
    public string Subtitle
    {
        get => _subtitle;
        private set => SetProperty(ref _subtitle, value);
    }

    //dims the subtitle when there is no metadata to derive it from
    private double _subtitleOpacity = 1.0;
    public double SubtitleOpacity
    {
        get => _subtitleOpacity;
        private set => SetProperty(ref _subtitleOpacity, value);
    }

    private Bitmap? _coverImage;
    public Bitmap? CoverImage
    {
        get => _coverImage;
        private set => SetProperty(ref _coverImage, value);
    }

    //true once a cover thumbnail has been decoded; used to fall back to the
    //plain placeholder slot in the sidebar and to hide the editor header banner
    public bool HasCover => CoverImage is not null;

    public ComicFileViewModel(string path, ArchiveFormat format, byte[]? rawXml,
        Dictionary<string, string> values, int detectedPageCount)
    {
        Path = path;
        Format = format;
        RawXml = rawXml;
        SavedValues = new Dictionary<string, string>(values, StringComparer.Ordinal);
        CurrentValues = new Dictionary<string, string>(values, StringComparer.Ordinal);
        DetectedPageCount = detectedPageCount;
        UpdateSubtitle();
    }

    //bumped every time the cover is asked for or released, so a decode that is still in flight
    //when a row scrolls away can tell that its result is stale and throw it away instead of
    //resurrecting a thumbnail for a row nobody is looking at any more
    private int _coverToken;

    /// <summary>Cover loads are lazy. This is the token to hand back to <see cref="ApplyCover"/>.</summary>
    public int BeginCoverLoad() => ++_coverToken;

    //decodes the archive's first image entry into a thumbnail; null bytes or a decode
    //failure just leaves CoverImage null (falls back to the placeholder slot)
    public Task LoadCoverAsync(byte[]? coverBytes)
    {
        ApplyCover(BeginCoverLoad(), coverBytes);
        return Task.CompletedTask;
    }

    /// <summary>Assigns a decoded cover, unless the request was superseded while it was decoding.</summary>
    public void ApplyCover(int token, byte[]? coverBytes)
    {
        if (token != _coverToken)
            return;
        ApplyCover(token, DecodeCover(coverBytes));
    }

    /// <summary>
    /// Assigns an already-decoded cover (decoded off the ui thread via <see cref="DecodeCover"/>). A
    /// stale one - the row scrolled away or was re-requested meanwhile - is disposed, not kept.
    /// </summary>
    public void ApplyCover(int token, Bitmap? cover)
    {
        if (token != _coverToken)
        {
            cover?.Dispose();
            return;
        }
        SetCover(cover);
    }

    //still wanted - checked before starting the archive read at all, not just after it
    public bool IsCoverLoadCurrent(int token) => token == _coverToken;

    /// <summary>Thumbnail-sized decode; safe on a background thread. Null for missing or undecodable bytes.</summary>
    public static Bitmap? DecodeCover(byte[]? coverBytes)
    {
        if (coverBytes is null || coverBytes.Length == 0)
            return null;
        try
        {
            using var stream = new MemoryStream(coverBytes);
            return Bitmap.DecodeToWidth(stream, 200);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Drops the decoded thumbnail. Called when a row scrolls out of the virtualised list: holding
    /// every cover costs ~234KB each, which is what used to put a hard ceiling on how many books
    /// could be open at once.
    /// </summary>
    public void ReleaseCover()
    {
        _coverToken++;
        SetCover(null);
    }

    //the previous bitmap owns unmanaged pixel memory, so it has to be disposed rather than just
    //dropped - waiting for a finalizer is what turns "bounded" back into "grows until GC notices"
    private void SetCover(Bitmap? bitmap)
    {
        if (ReferenceEquals(_coverImage, bitmap))
            return;

        var previous = _coverImage;
        CoverImage = bitmap;
        OnPropertyChanged(nameof(HasCover));
        previous?.Dispose();
    }

    //a field's value changed: the book, the tag, the value before and the value after ("" for none).
    //what undo is built from. not raised by SeedValue or ReloadFrom, which aren't edits
    public event Action<ComicFileViewModel, string, string, string>? ValueChanged;

    //the book was reloaded from disk, so edits made before this can no longer be undone
    public event Action<ComicFileViewModel>? Reloaded;

    //empty values are stored as removals
    public void SetValue(string tag, string value)
    {
        var before = GetValue(tag);
        if (string.IsNullOrEmpty(value))
            CurrentValues.Remove(tag);
        else
            CurrentValues[tag] = value;

        AfterValueChanged(tag);
        ValueChanged?.Invoke(this, tag, before, value ?? "");
    }

    //reverts one field to its last-saved value, leaving other pending edits alone
    public void RevertField(string tag)
    {
        var before = GetValue(tag);
        if (SavedValues.TryGetValue(tag, out var saved))
            CurrentValues[tag] = saved;
        else
            CurrentValues.Remove(tag);

        AfterValueChanged(tag);
        ValueChanged?.Invoke(this, tag, before, GetValue(tag));
    }

    //writes to both saved and current values, for programmatic fills that shouldn't count as an edit
    public void SeedValue(string tag, string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            SavedValues.Remove(tag);
            CurrentValues.Remove(tag);
        }
        else
        {
            SavedValues[tag] = value;
            CurrentValues[tag] = value;
        }

        AfterValueChanged(tag);
    }

    /// <summary>
    /// Bumped on every change to CurrentValues, so autosave can skip files it already has a current
    /// draft of. It notifies, which is what tells grid view's cells to read their value again.
    /// </summary>
    public int EditVersion
    {
        get => _editVersion;
        private set => SetProperty(ref _editVersion, value);
    }
    private int _editVersion;

    //shared tail for every single-field mutation above
    private void AfterValueChanged(string tag)
    {
        EditVersion++;
        RecomputeDirty();
        if (tag is "Series" or "Number" or "Volume")
            UpdateSubtitle();
        if (tag == ComicInfoXml.FrontCoverTag)
            OnPropertyChanged(nameof(CoverChoice));
    }

    /// <summary>The page chosen as the cover (0-based, as text), or "" for the default first/last page.</summary>
    public string CoverChoice => GetValue(ComicInfoXml.FrontCoverTag);

    public string GetValue(string tag) =>
        CurrentValues.TryGetValue(tag, out var v) ? v : "";

    //used by Paste XML
    public void ReplaceCurrentValues(Dictionary<string, string> values)
    {
        var before = CurrentValues;
        var coverBefore = CoverChoice;
        CurrentValues = new Dictionary<string, string>(values, StringComparer.Ordinal);
        EditVersion++;
        RecomputeDirty();
        UpdateSubtitle();
        if (CoverChoice != coverBefore)
            OnPropertyChanged(nameof(CoverChoice));

        if (ValueChanged is null)
            return;
        foreach (var tag in before.Keys.Union(CurrentValues.Keys).ToList())
        {
            var was = before.TryGetValue(tag, out var b) ? b : "";
            var now = GetValue(tag);
            if (!string.Equals(was, now, StringComparison.Ordinal))
                ValueChanged.Invoke(this, tag, was, now);
        }
    }

    //the file was renamed on disk; its contents and edits are untouched
    public void Rename(string newPath)
    {
        if (newPath == Path)
            return;
        Path = newPath;
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(ModifiedDisplay));
    }

    //the file's size and last write time when cbzLab last read or wrote it: a save checks the file still
    //matches, so metadata another program (a library server, another tagger) wrote meanwhile isn't
    //silently replaced. null where the storage can't say (android documents)
    public (long Length, DateTime Modified)? DiskStamp { get; private set; }

    public void RecordDiskStamp()
    {
        _disk = ReadDisk(Path);
        DiskStamp = StampOf(Disk);
    }

    //true only when both stamps are known and differ: a file that can't be checked isn't reported
    public bool ChangedOnDisk() => DiskStamp is { } then && StampOf(ReadDisk(Path)) is { } now && now != then;

    private static (long, DateTime)? StampOf((long? Length, DateTime? Modified) disk) =>
        disk is ({ } length, { } modified) ? (length, modified) : null;

    //written is what BuildWriteValues gave the save: anything typed while the save was running isn't in
    //it, and so stays an unsaved edit
    public void MarkSaved(byte[] newRawXml, string? newPath = null, ArchiveFormat? newFormat = null,
        IReadOnlyDictionary<string, string>? written = null)
    {
        RawXml = newRawXml;
        SavedValues = (written ?? CurrentValues).Where(kv => kv.Value.Length > 0)
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        //hand-edited xml is now simply the book's xml
        if (SavedValues.Remove(ComicInfoXml.EditedXmlTag, out var editedXml) && GetValue(ComicInfoXml.EditedXmlTag) == editedXml)
            CurrentValues.Remove(ComicInfoXml.EditedXmlTag);
        if (newPath is not null && newPath != Path)
        {
            Path = newPath;
            OnPropertyChanged(nameof(Path));
            OnPropertyChanged(nameof(FileName));
        }
        if (newFormat is not null)
            Format = newFormat.Value;
        RecomputeDirty();
        DiskChangedByUs();
    }

    /// <summary>This app rewrote the file: takes its new size and write time as the ones it should have.</summary>
    public void DiskChangedByUs()
    {
        RecordDiskStamp();
        OnPropertyChanged(nameof(FileSizeDisplay));
        OnPropertyChanged(nameof(ModifiedDisplay));
    }

    //used by Revert
    public void ReloadFrom(byte[]? rawXml, Dictionary<string, string> values, int detectedPageCount)
    {
        var coverBefore = CoverChoice;
        RawXml = rawXml;
        SavedValues = new Dictionary<string, string>(values, StringComparer.Ordinal);
        CurrentValues = new Dictionary<string, string>(values, StringComparer.Ordinal);
        DetectedPageCount = detectedPageCount;
        RecordDiskStamp();
        EditVersion++;
        RecomputeDirty();
        UpdateSubtitle();
        if (CoverChoice != coverBefore)
            OnPropertyChanged(nameof(CoverChoice));
        Reloaded?.Invoke(this);
    }

    //union of saved+current keys, with cleared fields as empty strings so their elements are removed
    public Dictionary<string, string> BuildWriteValues()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in SavedValues.Keys.Union(CurrentValues.Keys))
            result[key] = CurrentValues.TryGetValue(key, out var v) ? v : "";
        return result;
    }

    private void RecomputeDirty()
    {
        //missing == empty when comparing
        bool Differs()
        {
            foreach (var key in SavedValues.Keys.Union(CurrentValues.Keys))
            {
                var a = SavedValues.TryGetValue(key, out var av) ? av : "";
                var b = CurrentValues.TryGetValue(key, out var bv) ? bv : "";
                if (!string.Equals(a, b, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }
        IsDirty = Differs();
    }

    //Series+Number -> "Batman #1" (Number beats Volume); Series+Volume -> "Batman - Vol.2"
    private void UpdateSubtitle()
    {
        var series = GetValue("Series").Trim();
        var number = GetValue("Number").Trim();
        var volume = GetValue("Volume").Trim();

        string text;
        if (series.Length > 0 && number.Length > 0)
            text = $"{series} #{number}";
        else if (series.Length > 0 && volume.Length > 0)
            text = $"{series} - Vol.{volume}";
        else if (series.Length > 0)
            text = series;
        else if (number.Length > 0)
            text = $"#{number}";
        else if (volume.Length > 0)
            text = $"Vol.{volume}";
        else
            text = "no metadata";

        Subtitle = text;
        SubtitleOpacity = text == "no metadata" ? 0.55 : 1.0;
    }
}
