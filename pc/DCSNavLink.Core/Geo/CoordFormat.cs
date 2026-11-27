using System.Globalization;

namespace DCSNavLink.Core.Geo;

/// <summary>Coordinate parts with rounding carried correctly (59.9996' never becomes 60.000').</summary>
public readonly record struct Ddm(char Hem, int Deg, int MinWhole, string MinFrac);
public readonly record struct Dms(char Hem, int Deg, int Min, int Sec, string SecFrac);

public static class CoordFormat
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static char LatHem(double lat) => lat >= 0 ? 'N' : 'S';
    public static char LonHem(double lon) => lon >= 0 ? 'E' : 'W';

    /// <summary>Degrees + decimal minutes with <paramref name="minDecimals"/> decimals.</summary>
    public static Ddm ToDdm(double value, bool isLat, int minDecimals)
    {
        char hem = isLat ? LatHem(value) : LonHem(value);
        double scale = Math.Pow(10, minDecimals);
        // round the total in units of the last displayed digit, then split -> correct carry
        long units = (long)Math.Round(Math.Abs(value) * 60.0 * scale, MidpointRounding.AwayFromZero);
        long perDeg = (long)(60 * scale);
        int deg = (int)(units / perDeg);
        long minUnits = units % perDeg;
        int minWhole = (int)(minUnits / (long)scale);
        long frac = minUnits % (long)scale;
        string fracStr = minDecimals > 0 ? frac.ToString(Inv).PadLeft(minDecimals, '0') : "";
        return new Ddm(hem, deg, minWhole, fracStr);
    }

    /// <summary>Degrees, minutes, seconds with <paramref name="secDecimals"/> decimals.</summary>
    public static Dms ToDms(double value, bool isLat, int secDecimals = 0)
    {
        char hem = isLat ? LatHem(value) : LonHem(value);
        double scale = Math.Pow(10, secDecimals);
        long units = (long)Math.Round(Math.Abs(value) * 3600.0 * scale, MidpointRounding.AwayFromZero);
        long perDeg = (long)(3600 * scale), perMin = (long)(60 * scale);
        int deg = (int)(units / perDeg);
        long rem = units % perDeg;
        int min = (int)(rem / perMin);
        rem %= perMin;
        int sec = (int)(rem / (long)scale);
        long frac = rem % (long)scale;
        string fracStr = secDecimals > 0 ? frac.ToString(Inv).PadLeft(secDecimals, '0') : "";
        return new Dms(hem, deg, min, sec, fracStr);
    }

    /// <summary>Digits only, e.g. lat 41°12.345' (3 dec, 2 deg digits) -> "4112345".</summary>
    public static string DdmDigits(double value, bool isLat, int minDecimals, int? degDigits = null)
    {
        var d = ToDdm(value, isLat, minDecimals);
        int dd = degDigits ?? (isLat ? 2 : 3);
        return d.Deg.ToString(Inv).PadLeft(dd, '0') + d.MinWhole.ToString(Inv).PadLeft(2, '0') + d.MinFrac;
    }

    /// <summary>Digits only DMS, e.g. "411220" or with sec decimals "41122050".</summary>
    public static string DmsDigits(double value, bool isLat, int secDecimals = 0, int? degDigits = null)
    {
        var d = ToDms(value, isLat, secDecimals);
        int dd = degDigits ?? (isLat ? 2 : 3);
        return d.Deg.ToString(Inv).PadLeft(dd, '0') + d.Min.ToString(Inv).PadLeft(2, '0') + d.Sec.ToString(Inv).PadLeft(2, '0') + d.SecFrac;
    }

    public static double MToFt(double m) => m * 3.28083989501312;
    public static int FeetInt(double m) => (int)Math.Round(MToFt(m), MidpointRounding.AwayFromZero);
}
