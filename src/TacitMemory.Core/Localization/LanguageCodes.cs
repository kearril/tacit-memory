namespace TacitMemory.Core.Localization;

internal static class LanguageCodes
{
    public static string Code(this MemoryLanguage language) => language switch
    {
        MemoryLanguage.Zh => "zh",
        MemoryLanguage.En => "en",
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, null),
    };

    public static MemoryLanguage? Parse(string? code) => code switch
    {
        "zh" => MemoryLanguage.Zh,
        "en" => MemoryLanguage.En,
        _ => null,
    };

    public const MemoryLanguage WithoutConfig = MemoryLanguage.En;
}
