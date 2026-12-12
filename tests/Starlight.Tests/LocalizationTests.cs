using System.Text.Json;
using System.Text.RegularExpressions;
using Starlight.Desktop;

internal static class LocalizationTests
{
    public static void Run(string root, Action<bool, string> check)
    {
        var directory = Path.Combine(root, "language");
        var text = new UiText();
        text.Load(directory);
        int changed = 0;
        text.PropertyChanged += (_, e) => { if (e.PropertyName == "Item[]") changed++; };
        text.SetLanguage("en");
        check(text["Text146"] == "Settings" && text.Translate("Мои сборки") == "My instances", "English UI catalog");
        check(new UiText().Translate("unknown-user-instance-name") == "unknown-user-instance-name", "user names remain unchanged");
        check(text.Original("Recently updated") == "Обновлённые", "localized filters retain backend identifiers");
        var reopened = new UiText();
        reopened.Load(directory);
        check(reopened.Choice == "en" && reopened.Translate("Сохранить") == "Save", "language survives restart");
        text.SetLanguage("ru");
        check(text["Text146"] == "Настройки" && text.Translate("Settings") == "Настройки" && changed == 2, "live locale change notification");
        File.WriteAllText(Path.Combine(directory, "ui-language.json"), "{broken");
        reopened.Load(directory);
        check(reopened.Choice == "system", "malformed language preference falls back to system");
        using var stream = typeof(UiText).Assembly.GetManifestResourceStream("Starlight.Localization.Strings.json")!;
        using var catalog = JsonDocument.Parse(stream);
        foreach (var entry in catalog.RootElement.EnumerateObject()) {
            var ru = entry.Value.GetProperty("ru").GetString()!;
            var en = entry.Value.GetProperty("en").GetString()!;
            if (string.IsNullOrWhiteSpace(en)) throw new Exception("Empty translation: " + entry.Name);
            string Tokens(string value) => string.Join("|", Regex.Matches(value, @"\{\d+(?:,[^}:]+)?(?::[^}]+)?\}").Select(m => m.Value).Order());
            if (Tokens(ru) != Tokens(en)) throw new Exception("Translation placeholders differ: " + entry.Name);
        }
        check(true, "all translations preserve format placeholders");
    }
}
