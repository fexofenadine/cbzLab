using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace cbzLab.Services;

/// <summary>Reads/writes ComicInfo.xml. Complex elements (e.g. &lt;Pages&gt;) are preserved verbatim.</summary>
public static class ComicInfoXml
{
    private static readonly XNamespace Xsd = "http://www.w3.org/2001/XMLSchema";
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    //returns empty rather than throwing - a mangled ComicInfo.xml should still be openable
    public static Dictionary<string, string> Parse(byte[]? raw) => Parse(raw, out _);

    //unreadable is IsUnreadable's answer, from the same parse: opening a library asks both of every book
    public static Dictionary<string, string> Parse(byte[]? raw, out bool unreadable)
    {
        unreadable = false;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (raw is null || raw.Length == 0)
            return values;

        try
        {
            var doc = LoadSafe(raw);
            if (doc.Root is null)
            {
                unreadable = true;
                return values;
            }

            //first occurrence wins, matching Build(), which edits the first matching element - taking
            //the last here showed one duplicate while saving to another, so edits seemed not to stick
            foreach (var el in doc.Root.Elements())
            {
                if (!el.HasElements)
                    values.TryAdd(el.Name.LocalName, el.Value);
            }

            if (FindFrontCover(doc.Root) is { } cover)
                values[FrontCoverTag] = cover.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch
        {
            //unparseable xml is treated as no metadata
            unreadable = true;
        }
        return values;
    }

    //applies values on top of the original document; empty values remove their element
    public static byte[] Build(byte[]? originalRaw, IReadOnlyDictionary<string, string> values)
    {
        if (values.TryGetValue(EditedXmlTag, out var edited) && edited.Length > 0)
            originalRaw = Encoding.UTF8.GetBytes(WithoutInvalidChars(edited));

        XDocument doc;
        try
        {
            doc = originalRaw is { Length: > 0 } ? LoadSafe(originalRaw) : NewDocument();
            if (doc.Root is null)
                doc = NewDocument();
        }
        catch
        {
            doc = NewDocument();
        }

        var root = doc.Root!;
        var ns = root.Name.Namespace;

        foreach (var (tag, rawValue) in values)
        {
            if (tag == EditedXmlTag)
                continue;
            var value = WithoutInvalidChars(rawValue);
            if (tag == FrontCoverTag)
            {
                SetFrontCover(root, value);
                continue;
            }

            var el = root.Elements().FirstOrDefault(e => e.Name.LocalName == tag && !e.HasElements);
            if (string.IsNullOrEmpty(value))
            {
                el?.Remove();
            }
            else if (el is not null)
            {
                el.Value = value;
            }
            else
            {
                InsertInSchemaOrder(root, new XElement(ns + tag, value));
            }
        }

        return Serialise(doc);
    }

    /// <summary>
    /// Drops characters xml 1.0 can't hold at all, escaped or not: control characters pasted in from
    /// elsewhere, and half a surrogate pair. One of them would otherwise make the whole save fail.
    /// </summary>
    public static string WithoutInvalidChars(string value)
    {
        if (value.All(XmlConvert.IsXmlChar))
            return value;

        var kept = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (XmlConvert.IsXmlChar(value[i]))
                kept.Append(value[i]);
            else if (i + 1 < value.Length && char.IsSurrogatePair(value[i], value[i + 1]))
                kept.Append(value[i]).Append(value[++i]);
        }
        return kept.ToString();
    }

    /// <summary>
    /// Not an element: the page marked Type="FrontCover" in &lt;Pages&gt;, as its 0-based Image index.
    /// It travels with the flat values so a cover choice gets undo, dirty tracking, revert and
    /// autosave like any field. The '@' can't start an xml element name, so it never meets a real tag.
    /// </summary>
    public const string FrontCoverTag = "@FrontCover";

    /// <summary>
    /// Not an element either: the whole document as edited by hand in the raw xml view, when the edit
    /// reached parts no field stands for (page entries, attributes, comments). Build starts from it in
    /// place of what's on disk. A save makes it the book's own xml, so it only lives until then.
    /// </summary>
    public const string EditedXmlTag = "@EditedXml";

    /// <summary>
    /// The values that hand-edited xml stands for, with <see cref="EditedXmlTag"/> only if the fields alone
    /// wouldn't reproduce it on top of <paramref name="raw"/>. Null, with why, for text that won't do.
    /// </summary>
    public static Dictionary<string, string>? FromEdited(byte[]? raw, string text, out string problem)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var values = Parse(bytes, out var unreadable);
        problem = unreadable ? "That is not well-formed XML."
            : LoadSafe(bytes).Root?.Name.LocalName != "ComicInfo" ? "That is not ComicInfo XML (its outermost element isn't ComicInfo)."
            : values.Count == 0 ? "No recognised fields were found in that."
            : "";
        if (problem.Length > 0)
            return null;

        //fields the text no longer has are removals, as they will be when it's saved
        var onDisk = Parse(raw).Keys.Except(values.Keys).ToDictionary(k => k, _ => "", StringComparer.Ordinal);
        foreach (var (tag, value) in values)
            onDisk[tag] = value;
        if (!Build(raw, onDisk).AsSpan().SequenceEqual(Build(bytes, values)))
            values[EditedXmlTag] = text;
        return values;
    }

    /// <summary>Values that aren't elements of their own, so never offered as fields.</summary>
    public static bool IsPseudoTag(string tag) => tag.StartsWith('@');

    private const string FrontCover = "FrontCover";

    //Type is a space-separated list in the schema ("FrontCover Story" is allowed); the first page carrying it wins
    public static int? FindFrontCover(XElement root)
    {
        foreach (var page in PageElements(root))
        {
            if (HasType(page, FrontCover) && ImageIndex(page) is { } index)
                return index;
        }
        return null;
    }

    private static IEnumerable<XElement> PageElements(XElement root) =>
        root.Elements().Where(e => e.Name.LocalName == "Pages").Take(1)
            .SelectMany(p => p.Elements().Where(e => e.Name.LocalName == "Page"));

    private static int? ImageIndex(XElement page) =>
        int.TryParse((string?)page.Attribute("Image"), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var i) ? i : null;

    private static string[] Types(XElement page) =>
        ((string?)page.Attribute("Type") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static bool HasType(XElement page, string type) => Types(page).Contains(type, StringComparer.Ordinal);

    //moves the FrontCover mark to page `value` ("" removes it). Only the mark moves: every other page
    //entry and attribute (sizes, bookmarks, other types) a tagger wrote is kept as it was. A page with
    //no entry yet gets a minimal one; a page entry left with nothing but its Image is dropped again
    private static void SetFrontCover(XElement root, string value)
    {
        int? target = int.TryParse(value, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : null;
        if (FindFrontCover(root) == target)
            return;

        var ns = root.Name.Namespace;
        var pages = root.Elements().FirstOrDefault(e => e.Name.LocalName == "Pages");

        foreach (var page in PageElements(root).ToList())
        {
            if (!HasType(page, FrontCover))
                continue;
            var rest = Types(page).Where(x => x != FrontCover).ToList();
            if (rest.Count > 0)
                page.SetAttributeValue("Type", string.Join(' ', rest));
            else
                page.Attribute("Type")?.Remove();
            if (page.Attributes().All(a => a.Name.LocalName == "Image"))
                page.Remove();
        }

        if (target is { } index)
        {
            if (pages is null)
            {
                pages = new XElement(ns + "Pages");
                InsertInSchemaOrder(root, pages);
            }
            var existing = pages.Elements().FirstOrDefault(e => e.Name.LocalName == "Page" && ImageIndex(e) == index);
            if (existing is not null)
            {
                existing.SetAttributeValue("Type", string.Join(' ', Types(existing).Prepend(FrontCover)));
            }
            else
            {
                var entry = new XElement(ns + "Page",
                    new XAttribute("Image", index.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    new XAttribute("Type", FrontCover));
                //kept in Image order, as taggers write them
                var after = pages.Elements().FirstOrDefault(e => e.Name.LocalName == "Page" && ImageIndex(e) > index);
                if (after is not null)
                    after.AddBeforeSelf(entry);
                else
                    pages.Add(entry);
            }
        }

        if (pages is not null && !pages.HasElements && pages.Parent is not null)
            pages.Remove();
    }

    /// <summary>
    /// The same document for a book holding only the given pages of the old one (their old 0-based
    /// indexes, in the new order): page entries follow their pages, and a removed page's entry goes.
    /// </summary>
    public static byte[] WithPages(byte[] xml, IReadOnlyList<int> oldIndexes)
    {
        var doc = LoadSafe(xml);
        var pages = PageElements(doc.Root!).ToList();
        if (pages.Count == 0)
            return xml;

        var parent = pages[0].Parent!;
        var newIndex = oldIndexes.Select((old, now) => (old, now)).ToDictionary(p => p.old, p => p.now);
        var kept = pages.Where(p => ImageIndex(p) is { } i && newIndex.ContainsKey(i))
            .OrderBy(p => newIndex[ImageIndex(p)!.Value]).ToList();
        foreach (var page in kept)
            page.SetAttributeValue("Image", newIndex[ImageIndex(page)!.Value].ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var page in pages)
            page.Remove();
        if (kept.Count > 0)
            parent.Add(kept);
        else if (!parent.HasElements)
            parent.Remove();
        return Serialise(doc);
    }

    /// <summary>
    /// The ComicInfo v2.0 schema's element sequence. The xsd declares these as an xs:sequence, so
    /// a strict reader can reject a file whose elements are out of order; new elements are placed
    /// by this list rather than appended after everything (including &lt;Pages&gt;).
    /// </summary>
    private static readonly string[] SchemaOrder =
    {
        "Title", "Series", "Number", "Count", "Volume", "AlternateSeries", "AlternateNumber", "AlternateCount",
        "Summary", "Notes", "Year", "Month", "Day", "Writer", "Penciller", "Inker", "Colorist", "Letterer",
        "CoverArtist", "Editor", "Publisher", "Imprint", "Genre", "Web", "PageCount", "LanguageISO", "Format",
        "BlackAndWhite", "Manga", "Characters", "Teams", "Locations", "ScanInformation", "StoryArc", "SeriesGroup",
        "AgeRating", "Pages", "CommunityRating", "MainCharacterOrTeam", "Review",
    };

    //existing elements are never moved - only the new one is placed, just before the first existing
    //element that belongs after it. Tags outside the schema (unofficial extras) go at the end.
    private static void InsertInSchemaOrder(XElement root, XElement element)
    {
        var position = Array.IndexOf(SchemaOrder, element.Name.LocalName);
        if (position >= 0)
        {
            var next = root.Elements().FirstOrDefault(e => Array.IndexOf(SchemaOrder, e.Name.LocalName) > position);
            if (next is not null)
            {
                next.AddBeforeSelf(element);
                return;
            }
        }
        root.Add(element);
    }

    /// <summary>True when there are ComicInfo.xml bytes but they can't be parsed as xml at all.</summary>
    public static bool IsUnreadable(byte[]? raw)
    {
        if (raw is null || raw.Length == 0)
            return false;
        try
        {
            return LoadSafe(raw).Root is null;
        }
        catch
        {
            return true;
        }
    }

    public static string ToDisplayString(byte[]? raw, IReadOnlyDictionary<string, string> values) =>
        Encoding.UTF8.GetString(Build(raw, values));

    private static XDocument NewDocument()
    {
        var root = new XElement("ComicInfo",
            new XAttribute(XNamespace.Xmlns + "xsd", Xsd.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "xsi", Xsi.NamespaceName));
        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    //dtd processing disabled, no resolver - archive contents are untrusted input
    private static XDocument LoadSafe(byte[] raw)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        };
        using var ms = new MemoryStream(raw);
        using var reader = XmlReader.Create(ms, settings);
        return XDocument.Load(reader);
    }

    private static byte[] Serialise(XDocument doc)
    {
        var settings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "  ",
            Encoding = new UTF8Encoding(false),
            //the same on every system, so a book doesn't change just by being saved on another one
            NewLineChars = "\r\n",
        };
        using var ms = new MemoryStream();
        using (var writer = XmlWriter.Create(ms, settings))
        {
            doc.Save(writer);
        }
        return ms.ToArray();
    }
}
