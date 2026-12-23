using System.Globalization;

namespace CyberNalar.Domain;

/// <summary>English count phrases for the interface and reports: "1 finding", "12 findings".</summary>
public static class Counted
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    public static string Of(long count, string singular, string? plural = null) =>
        count.ToString("N0", English) + " " + (count == 1 ? singular : plural ?? singular + "s");

    public static string Of(long? count, string singular, string? plural = null) => Of(count ?? 0, singular, plural);

    public static string Of(double count, string singular, string? plural = null) => Of((long)count, singular, plural);
}
