using Microsoft.Extensions.Logging;
using TacitMemory.Core.Localization;

namespace TacitMemory.Core.Logging;

internal sealed class ServiceLog(ILogger logger, MemoryLanguage language, Action<string>? show = null)
{
    public void Record(LogLevel level, Localized message, params object?[] args) => Write(level, message.Format(language, args));

    public void Record(LogLevel level, string text) => Write(level, text);

    public void Notify(LogLevel level, Localized message, params object?[] args) => Notify(level, message.Format(language, args));

    public void Notify(LogLevel level, string text)
    {
        show?.Invoke(text);
        Write(level, text);
    }

    private void Write(LogLevel level, string text) => logger.Log(level, "{Text}", text);
}
