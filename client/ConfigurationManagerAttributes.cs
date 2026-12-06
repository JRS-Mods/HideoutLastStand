namespace HideoutSiege
{
    /// <summary>
    /// What the F12 settings panel reads off a setting, by these names: how it's shown, without changing what it's called
    /// in the settings file. Only the ones the mod uses; the panel ignores what isn't here.
    /// </summary>
#pragma warning disable 0649
    internal sealed class ConfigurationManagerAttributes
    {
        /// <summary>The name shown for the setting.</summary>
        public string DispName;

        /// <summary>The heading it's shown under.</summary>
        public string Category;

        /// <summary>Where it comes among the others: higher first.</summary>
        public int? Order;

        /// <summary>Shown only with "Advanced settings" ticked at the top of the panel.</summary>
        public bool? IsAdvanced;
    }
#pragma warning restore 0649
}
