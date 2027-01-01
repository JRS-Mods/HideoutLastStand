using BepInEx.Logging;

namespace HideoutSiege
{
    /// <summary>
    /// The mod's log. BepInEx 6 formats an interpolated message itself, and refuses a format on anything that isn't
    /// IFormattable (Unity's vectors aren't, here): taken as a plain string, a vector with one is written as it'd print.
    /// </summary>
    internal sealed class SiegeLog
    {
        internal readonly ManualLogSource Source;

        internal SiegeLog(ManualLogSource source) { Source = source; }

        internal void LogInfo(object data) => Source.LogInfo(data);
        internal void LogWarning(object data) => Source.LogWarning(data);
        internal void LogError(object data) => Source.LogError(data);
        internal void LogMessage(object data) => Source.LogMessage(data);
        internal void LogDebug(object data) => Source.LogDebug(data);
    }
}
