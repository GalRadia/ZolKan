namespace ZolKan.Core;

public static class Barcode
{
    /// <summary>
    /// Returns the 13-digit form of a barcode that means the same product in every chain, or null.
    /// Feeds drop leading zeros, so 10900302814 and 010900302814 are the same item.
    /// </summary>
    public static string? Normalize(string? raw)
    {
        raw = raw?.Trim();
        if (raw is null || raw.Length is < 8 or > 13 || !raw.All(char.IsAsciiDigit)) return null;

        var code = raw.PadLeft(13, '0');
        // GS1 reserves these prefixes for a shop's own labels, so two chains can reuse the same number.
        if (code[0] == '2' || code.StartsWith("02") || code.StartsWith("04")) return null;
        if (raw.Length == 8 && raw[0] is '0' or '2') return null;

        var sum = 0;
        for (var i = 0; i < 12; i++) sum += (code[i] - '0') * (i % 2 == 0 ? 1 : 3);
        return (10 - sum % 10) % 10 == code[12] - '0' ? code : null;
    }
}
