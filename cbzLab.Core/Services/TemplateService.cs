namespace cbzLab.Services;

/// <summary>Named sets of field values to put on books, kept in templates.json.</summary>
public class TemplateService
{
    private readonly LogService _log;
    private readonly string _path;
    private readonly Dictionary<string, Dictionary<string, string>> _templates;

    public TemplateService(SettingsService settings, LogService log)
    {
        _log = log;
        _path = Path.Combine(settings.ConfigDir, "templates.json");
        _templates = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in JsonFileStore.Load(_path, log, StoreJson.Default.DictionaryStringDictionaryStringString,
                     () => new Dictionary<string, Dictionary<string, string>>()))
            _templates[name] = values;
    }

    public IReadOnlyList<string> Names => _templates.Keys.Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    public IReadOnlyDictionary<string, string> Get(string name) =>
        _templates.TryGetValue(name, out var values) ? values : new Dictionary<string, string>();

    //false if it couldn't be written
    public bool Save(string name, IReadOnlyDictionary<string, string> values)
    {
        //removed first so a change of capitals in the name is kept
        _templates.Remove(name);
        _templates[name] = new Dictionary<string, string>(values);
        return Write();
    }

    public bool Delete(string name) => _templates.Remove(name) && Write();

    private bool Write() => JsonFileStore.Save(_path, _templates, StoreJson.Default.DictionaryStringDictionaryStringString, _log);
}
