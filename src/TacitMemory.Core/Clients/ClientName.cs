using System.Text.RegularExpressions;

namespace TacitMemory.Core.Clients;

internal static partial class ClientName
{
    public static string Normalize(string? name)
    {
        var lower = (name ?? "").ToLowerInvariant();
        if (Valid().IsMatch(lower))
            return lower;
        throw new TacitException(
            TacitError.ClientNameInvalid,
            $"The client name '{name}' is not valid: use only letters, digits and hyphens, up to 32 characters.");
    }

    [GeneratedRegex(@"\A[a-z0-9-]{1,32}\z")]
    private static partial Regex Valid();
}
