using System.Globalization;

namespace QuickbaseNet.Mcp;

internal static class Summary
{
    public static string Count(int count, string noun = "record") =>
        count.ToString("N0", CultureInfo.InvariantCulture) + " " + (count == 1 ? noun : noun + "s");

    public static string Returned(int returned, int total) =>
        $"Returned {returned.ToString("N0", CultureInfo.InvariantCulture)} of {Count(total)}.";
}
