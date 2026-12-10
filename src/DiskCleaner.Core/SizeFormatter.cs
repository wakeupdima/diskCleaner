using System.Globalization;

namespace DiskCleaner.Core;

public static class SizeFormatter
{
    private static readonly string[] Units = { "Б", "КБ", "МБ", "ГБ", "ТБ", "ПБ" };
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public static string Format(long bytes)
    {
        if (bytes < 1024)
            return bytes.ToString(Ru) + " " + Units[0];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        string format = value >= 100 ? "0" : value >= 10 ? "0.#" : "0.##";
        return value.ToString(format, Ru) + " " + Units[unit];
    }

    public static string Percent(long part, long total)
    {
        if (total <= 0)
            return "0 %";
        double p = 100.0 * part / total;
        string format = p >= 10 || p == 0 ? "0" : p >= 1 ? "0.#" : "0.##";
        if (p > 0 && p < 0.01)
            return "<0,01 %";
        return p.ToString(format, Ru) + " %";
    }
}
