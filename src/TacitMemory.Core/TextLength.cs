using System.Globalization;

namespace TacitMemory.Core;

internal static class TextLength
{
    public static int Of(string text) => new StringInfo(text).LengthInTextElements;
}
