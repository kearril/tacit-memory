using System.Globalization;

namespace TacitMemory.Core.Localization;

public sealed record Localized(string Zh, string En)
{
    public string In(MemoryLanguage language) => language switch
    {
        MemoryLanguage.Zh => Zh,
        MemoryLanguage.En => En,
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, null),
    };

    public string Format(MemoryLanguage language, params object?[] args) =>
        string.Format(CultureInfo.InvariantCulture, In(language), args);
}
