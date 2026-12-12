using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Starlight.Desktop;

/// <summary>UI-only translations. User data, API identifiers and game logs are never rewritten.</summary>
public sealed class UiText : INotifyPropertyChanged
{
    private sealed record Entry(string Ru, string En);
    private sealed record Preference(string Language);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly Dictionary<string, Entry> entries;
    private readonly Dictionary<string, string> sourceKeys = new(StringComparer.Ordinal);
    private readonly CultureInfo systemCulture = CultureInfo.CurrentUICulture;
    private string? preferenceFile;
    private string choice = "system";
    public static UiText Current { get; } = new();
    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? LanguageChanged;
    public string Choice => choice;
    public string ResolvedLanguage => choice == "system" ? (systemCulture.TwoLetterISOLanguageName == "ru" ? "ru" : "en") : choice;
    public UiText()
    {
        using var resource = typeof(UiText).Assembly.GetManifestResourceStream("Starlight.Localization.Strings.json")
            ?? throw new InvalidOperationException("Missing UI translation resource");
        entries = JsonSerializer.Deserialize<Dictionary<string, Entry>>(resource, JsonOptions)!;
        foreach (var pair in entries) {
            sourceKeys.TryAdd(pair.Value.Ru, pair.Key);
            sourceKeys.TryAdd(pair.Value.En, pair.Key);
        }
    }
    public string this[string key] => entries.TryGetValue(key, out var entry)
        ? ResolvedLanguage == "ru" ? entry.Ru : entry.En : key;
    public string Translate(string source) => sourceKeys.TryGetValue(source, out var key) ? this[key] : source;
    public string Original(string source) => sourceKeys.TryGetValue(source, out var key) ? entries[key].Ru : source;
    public static string T(string source) => Current.Translate(source);
    public static string F(FormattableString source) => string.Format(CultureInfo.GetCultureInfo(Current.ResolvedLanguage),
        T(source.Format), source.GetArguments());
    public static string Russian(string source) => Current.Original(source);
    public void Load(string configDirectory)
    {
        preferenceFile = Path.Combine(configDirectory, "ui-language.json");
        string saved = "system";
        try { if (File.Exists(preferenceFile)) saved = JsonSerializer.Deserialize<Preference>(File.ReadAllText(preferenceFile), JsonOptions)?.Language ?? "system"; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { System.Diagnostics.Trace.TraceWarning("UI language: " + error.Message); }
        Apply(Normalize(saved));
    }
    public void SetLanguage(string language)
    {
        language = Normalize(language);
        if (choice == language) return;
        if (preferenceFile != null) {
            Directory.CreateDirectory(Path.GetDirectoryName(preferenceFile)!);
            var temporary = preferenceFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(temporary, JsonSerializer.Serialize(new Preference(language)));
                File.Move(temporary, preferenceFile, true);
            } finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        Apply(language);
    }
    private static string Normalize(string value) => value is "ru" or "en" ? value : "system";
    private void Apply(string language)
    {
        choice = language;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(ResolvedLanguage);
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }
}
