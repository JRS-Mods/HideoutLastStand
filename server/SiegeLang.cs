using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Services.Locales;

namespace HideoutSiege.Server;

/// <summary>
/// What the server half says to a player, in that player's language: the names of what's built for the siege, why
/// something's locked, the messages that come by mail, and the names of the mod's own items. The words are in
/// locales\&lt;language&gt;.json in the mod's folder, one file for each of the game's languages ("en", "ru", "ge", "fr" and so
/// on); a line or a language that's missing is said in English, which is also built in. Each player's game says which
/// language it's in when it asks how things stand.
/// </summary>
public static class SiegeLang
{
    private static readonly object gate = new();
    private static Dictionary<string, Dictionary<string, string>>? languages;
    private static readonly ConcurrentDictionary<string, string> bySession = new();
    internal static LocaleService? GameWords;

    private static string Folder => Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!, "locales");

    private static Dictionary<string, Dictionary<string, string>> All
    {
        get
        {
            if (languages is not null) return languages;
            lock (gate)
            {
                if (languages is not null) return languages;
                var all = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("HideoutSiege.Server.en.json");
                    if (stream is not null) all["en"] = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
                }
                catch (Exception) { }
                all.TryAdd("en", []);
                try
                {
                    if (Directory.Exists(Folder))
                        foreach (string path in Directory.GetFiles(Folder, "*.json"))
                        {
                            string language = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                            try
                            {
                                var words = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? [];
                                // English beside the mod wins over the built-in one, line by line.
                                if (language == "en") foreach (var pair in words) all["en"][pair.Key] = pair.Value;
                                else all[language] = words;
                            }
                            catch (Exception e) { Console.WriteLine($"Hideout Last Stand: couldn't read locales\\{language}.json, so it's in English: {e.Message}"); }
                        }
                }
                catch (Exception) { }
                return languages = all;
            }
        }
    }

    /// <summary>A player's game saying which language it's in.</summary>
    public static void Said(string session, string? language)
    {
        if (!string.IsNullOrWhiteSpace(language)) bySession[session] = language.Trim().ToLowerInvariant();
    }

    public static string Of(string session) => bySession.TryGetValue(session, out var language) ? language : "en";

    /// <summary>The line in this language, or English, or nothing if there's no such line at all.</summary>
    public static string? Find(string language, string key)
    {
        if (All.TryGetValue(language, out var words) && words.TryGetValue(key, out var text) && !string.IsNullOrEmpty(text)) return text;
        return All["en"].TryGetValue(key, out text) ? text : null;
    }

    /// <summary>The line in this language, with what goes in it.</summary>
    public static string In(string language, string key, params object?[] args)
    {
        string text = Find(language, key) ?? key;
        if (args.Length == 0) return text;
        try { return string.Format(CultureInfo.InvariantCulture, text, args); }
        catch (FormatException)
        {
            // A translation asking for something the line hasn't got: the English one does.
            try { return string.Format(CultureInfo.InvariantCulture, All["en"].GetValueOrDefault(key) ?? text, args); }
            catch (FormatException) { return text; }
        }
    }

    /// <summary>The line in this player's language.</summary>
    public static string T(string session, string key, params object?[] args) => In(Of(session), key, args);

    /// <summary>An item's name in this player's language, as the game has it.</summary>
    public static string Item(string session, MongoId template, string otherwise)
    {
        try
        {
            if (GameWords is not null && GameWords.GetLocaleDb(Of(session)).TryGetValue($"{template} Name", out var name) && !string.IsNullOrEmpty(name)) return name;
        }
        catch (Exception) { }
        return otherwise;
    }
}

/// <summary>Hands the game's own words (item names in every language) to <see cref="SiegeLang"/>.</summary>
[Injectable(TypePriority = OnLoadOrder.Preload + 5)]
public sealed class SiegeLangLoader(LocaleService words) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        SiegeLang.GameWords = words;
        return Task.CompletedTask;
    }
}
