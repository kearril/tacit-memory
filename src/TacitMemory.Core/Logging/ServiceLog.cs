using Microsoft.Extensions.Logging;

namespace TacitMemory.Core.Logging;

internal sealed class ServiceLog(ILogger logger, Action<string>? show = null)
{
    public void Record(LogLevel level, string text) => Write(level, text);

    public void Notify(LogLevel level, string text)
    {
        show?.Invoke(text);
        Write(level, text);
    }

    private void Write(LogLevel level, string text) => logger.Log(level, "{Text}", text);
}
