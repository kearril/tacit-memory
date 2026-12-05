namespace TacitMemory.Core.Localization;

internal static class UpdateMessages
{
    public static readonly Localized Unreachable = new(
        "无法连接 GitHub 检查更新：{0}",
        "Could not reach GitHub to check for updates: {0}");

    public static readonly Localized TimedOut = new("10 秒内没有响应。", "no answer within 10 seconds.");

    public static readonly Localized Refused = new(
        "GitHub 拒绝了更新检查请求（HTTP {0}），可能是访问受限，请稍后再试。",
        "GitHub refused the update check (HTTP {0}); access may be limited. Try again later.");

    public static readonly Localized Unrecognized = new(
        "无法从 GitHub 的响应中识别最新版本。",
        "The latest version could not be recognized in GitHub's answer.");
}
