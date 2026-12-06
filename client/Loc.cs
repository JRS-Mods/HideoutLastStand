using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace HideoutSiege
{
    /// <summary>
    /// Everything the mod says, in the game's language. The words are in locales\&lt;language&gt;.json beside the plugin, one
    /// file for each of the game's languages ("en", "ru", "ge", "fr" and so on, as the game names them); a line or a whole
    /// language that's missing is said in English, which is also built in.
    ///
    /// <see cref="T"/> gives the words now, for what only this player sees. <see cref="K"/> gives a note of which line it is
    /// and what goes in it, for what the host tells everyone: each game then says it in its own language (<see cref="Show"/>).
    /// </summary>
    internal static class Loc
    {
        // A note's start, the breaks between its parts, and its end: never in anything typed, and safe inside one another.
        private const char Open = '\u0001', Sep = '\u0002', Close = '\u0003';

        private static Dictionary<string, string> english = new Dictionary<string, string>(), current;
        private static readonly Dictionary<string, string> shown = new Dictionary<string, string>();
        private static readonly HashSet<string> missing = new HashSet<string>();
        private static readonly HashSet<string> misfit = new HashSet<string>();
        private static float nextLook;

        internal static string Language { get; private set; } = "en";

        /// <summary>Called when the language changes: what's already been worked out in the old one is thrown away.</summary>
        internal static event Action Changed;

        private static string Folder => Path.Combine(Plugin.Folder, "locales");

        /// <summary>At startup, before the settings are bound: English from inside the plugin, then the language the game was last in.</summary>
        internal static void Load()
        {
            try
            {
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("HideoutSiege.en.json"))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    builtIn = Parse(reader.ReadToEnd());
            }
            catch (Exception e) { Plugin.Log.LogError("[siege] Couldn't read the built-in English: " + e.Message); }
            ReadEnglish();
            current = english;
            Use(LastLanguage());
        }

        // The English built into the plugin, before en.json beside it rewords any of it.
        private static Dictionary<string, string> builtIn = new Dictionary<string, string>();

        // English beside the plugin wins over the built-in one, so a line can be reworded without a new build.
        private static void ReadEnglish()
        {
            english = new Dictionary<string, string>(builtIn);
            foreach (var pair in ReadFile("en")) english[pair.Key] = pair.Value;
            englishAt = Stamp("en");
        }

        // When the files were last read, as their last save: one saved since is read again (see Tick), so a translator sees
        // a change within a second or so, without restarting the game.
        private static DateTime englishAt, languageAt;

        private static DateTime Stamp(string language)
        {
            try
            {
                string path = Path.Combine(Folder, language + ".json");
                return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            }
            catch (Exception) { return DateTime.MinValue; }
        }

        private static Dictionary<string, string> Parse(string json) =>
            JsonConvert.DeserializeObject<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();

        private static Dictionary<string, string> ReadFile(string language)
        {
            try
            {
                string path = Path.Combine(Folder, language + ".json");
                if (File.Exists(path)) return Parse(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[siege] Couldn't read locales\\{language}.json, so it's in English: {e.Message}"); }
            return new Dictionary<string, string>();
        }

        // The game's own settings file, as it was left: the game hasn't read it yet when the plugin loads.
        private static string LastLanguage()
        {
            try
            {
                foreach (string relative in new[] { @"SPT_Runtime\user\sptSettings\Game.ini", @"user\sptSettings\Game.ini" })
                {
                    string path = Path.Combine(BepInEx.Paths.GameRootPath, relative);
                    if (!File.Exists(path)) continue;
                    var found = Regex.Match(File.ReadAllText(path), "\"Language\"\\s*:\\s*\"([^\"]+)\"");
                    if (found.Success) return found.Groups[1].Value;
                }
            }
            catch (Exception) { }
            return "en";
        }

        internal static void Use(string language, bool again = false)
        {
            if (string.IsNullOrEmpty(language)) language = "en";
            language = language.ToLowerInvariant();
            if (language == Language && current != null && !again) return;
            Language = language;
            var words = language == "en" ? new Dictionary<string, string>() : ReadFile(language);
            languageAt = language == "en" ? DateTime.MinValue : Stamp(language);
            current = words.Count > 0 ? words : english;
            shown.Clear();
            misfit.Clear();
            missing.Clear();
            Plugin.Log.LogInfo(language == "en" ? "[siege] Language: English." : words.Count > 0
                ? $"[siege] Language: {language} ({words.Count} of {english.Count} lines; the rest in English)."
                : $"[siege] Language: {language}, but there's no locales\\{language}.json: in English.");
            try { Changed?.Invoke(); }
            catch (Exception e) { Plugin.Log.LogWarning("[siege] After the language changed: " + e.Message); }
        }

        /// <summary>Once a second or so: follows the game's language, if it's been changed in the settings.</summary>
        internal static void Tick(float now)
        {
            if (now < nextLook) return;
            nextLook = now + 1f;
            // A file that's been saved since it was read (someone translating, or rewording the English): read again.
            bool reword = Stamp("en") != englishAt;
            if (reword || (Language != "en" && Stamp(Language) != languageAt))
            {
                if (reword) ReadEnglish();
                Plugin.Log.LogInfo($"[siege] locales\\{(reword ? "en" : Language)}.json has changed: read again.");
                Use(Language, true);
            }
            // Only once the game has made its own: asking for it would make one before the game's ready to.
            string culture = EFT.LocalizationManager._instance?.Culture;
            if (string.IsNullOrEmpty(culture) || culture == gameSaid) return;
            gameSaid = culture;
            Use(culture);
        }

        // What the game last said its language was. It says "en" until it's read its settings, which mustn't undo what the
        // settings file said: so it's a change in what the game says that counts.
        private static string gameSaid = "en";

        private static string Words(string key)
        {
            if (current != null && current.TryGetValue(key, out string text) && !string.IsNullOrEmpty(text)) return text;
            if (english.TryGetValue(key, out text)) return text;
            if (missing.Add(key)) Plugin.Log.LogWarning($"[siege] No words for \"{key}\".");
            return key;
        }

        private static string Fill(string key, object[] args)
        {
            // One that didn't fit last time is said in English from then on, not tried (and failed) every frame it's drawn.
            string text = misfit.Contains(key) && english.TryGetValue(key, out string instead) ? instead : Words(key);
            if (args == null || args.Length == 0) return text;
            try { return string.Format(CultureInfo.CurrentCulture, text, args); }
            catch (FormatException)
            {
                // A translation asking for something the line hasn't got: the English one does.
                if (misfit.Add(key)) Plugin.Log.LogWarning($"[siege] \"{key}\" in locales\\{Language}.json doesn't fit what goes in it: in English.");
                try { return english.TryGetValue(key, out string plain) ? string.Format(CultureInfo.CurrentCulture, plain, args) : text; }
                catch (FormatException) { return text; }
            }
        }

        /// <summary>The line, in this game's language, with what goes in it.</summary>
        internal static string T(string key, params object[] args)
        {
            if (args != null) for (int i = 0; i < args.Length; i++) if (args[i] is string s) args[i] = Show(s);
            return Fill(key, args);
        }

        /// <summary>Whether there's such a line at all.</summary>
        internal static bool Has(string key) => english.ContainsKey(key) || (current != null && current.ContainsKey(key));

        /// <summary>A note of the line and what goes in it, to be said in each player's own language where it's shown.</summary>
        internal static string K(string key, params object[] args)
        {
            var note = new StringBuilder().Append(Open).Append(key);
            if (args != null)
                foreach (object arg in args)
                    note.Append(Sep).Append(arg is IFormattable number ? number.ToString(null, CultureInfo.InvariantCulture) : arg?.ToString() ?? "");
            return note.Append(Close).ToString();
        }

        /// <summary>Something that may hold notes (see <see cref="K"/>), as words. Plain words come back as they are.</summary>
        internal static string Show(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf(Open) < 0) return text;
            if (shown.TryGetValue(text, out string said)) return said;
            var words = new StringBuilder();
            int at = 0;
            while (at < text.Length)
            {
                if (text[at] == Open) words.Append(Read(text, ref at));
                else words.Append(text[at++]);
            }
            if (shown.Count > 400) shown.Clear();
            return shown[text] = words.ToString();
        }

        // One note, from its start: its line, and each thing that goes in it (which may be a note itself).
        private static string Read(string text, ref int at)
        {
            at++;
            var parts = new List<string>();
            var part = new StringBuilder();
            while (at < text.Length)
            {
                char c = text[at];
                if (c == Open) { part.Append(Read(text, ref at)); continue; }
                at++;
                if (c == Close) break;
                if (c == Sep) { parts.Add(part.ToString()); part.Length = 0; }
                else part.Append(c);
            }
            parts.Add(part.ToString());
            return Fill(parts[0], parts.Skip(1).Cast<object>().ToArray());
        }

        /// <summary>
        /// Who's attacking, by the name the siege knows them by ("RESHALA", "BLACK DIVISION"), as a note to say it with. The
        /// name itself never changes: it's what the settings, the server's records and the other players' games go by.
        /// </summary>
        internal static string Who(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string key = "who." + name.ToLowerInvariant().Replace(' ', '_');
            return Has(key) ? K(key) : name;
        }

        /// <summary>Upper case, the way the language does it (the banners are shouted).</summary>
        internal static string Upper(string text) => string.IsNullOrEmpty(text) ? text : Show(text).ToUpper(CultureInfo.CurrentCulture);
    }
}
