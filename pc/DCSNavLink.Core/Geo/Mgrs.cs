namespace DCSNavLink.Core.Geo;

/// <summary>MGRS reference, e.g. 37T GG 12345 67890.</summary>
public readonly record struct MgrsRef(int Zone, char Band, string Square, int Easting, int Northing)
{
    /// <summary>Easting/northing truncated to <paramref name="digits"/> each (1..5).</summary>
    public string Format(int digits = 5, bool spaces = true)
    {
        int div = (int)Math.Pow(10, 5 - digits);
        string e = (Easting / div).ToString().PadLeft(digits, '0');
        string n = (Northing / div).ToString().PadLeft(digits, '0');
        string sep = spaces ? " " : "";
        return $"{Zone:00}{Band}{sep}{Square}{sep}{e}{sep}{n}";
    }
}

/// <summary>WGS-84 lat/lon to UTM/MGRS (standard Krüger series, sub-millimetre accurate). Includes Norway/Svalbard exceptions.</summary>
public static class Mgrs
{
    const double A = 6378137.0, F = 1 / 298.257223563, K0 = 0.9996;
    const string Bands = "CDEFGHJKLMNPQRSTUVWX";
    const string ColLetters = "ABCDEFGHJKLMNPQRSTUVWXYZ"; // no I, O
    const string RowLetters = "ABCDEFGHJKLMNPQRSTUV";       // 20 letters

    public static MgrsRef FromLatLon(double lat, double lon)
    {
        if (lat < -80 || lat > 84) throw new ArgumentOutOfRangeException(nameof(lat), "MGRS UTM zones cover 80S..84N");
        int zone = (int)Math.Floor((lon + 180) / 6) + 1;
        if (zone > 60) zone = 60;
        // Norway / Svalbard
        if (lat >= 56 && lat < 64 && lon >= 3 && lon < 12) zone = 32;
        if (lat >= 72 && lat < 84)
        {
            if (lon >= 0 && lon < 9) zone = 31;
            else if (lon >= 9 && lon < 21) zone = 33;
            else if (lon >= 21 && lon < 33) zone = 35;
            else if (lon >= 33 && lon < 42) zone = 37;
        }
        var (e, n) = ToUtm(lat, lon, zone);
        char band = Bands[Math.Min((int)Math.Floor((lat + 80) / 8), 19)];

        int e100k = (int)Math.Floor(e / 100000);
        int set = (zone - 1) % 6;              // 6 sets
        int colOffset = (set % 3) * 8;         // sets 1/4: A.., 2/5: J.., 3/6: S..
        char col = ColLetters[(colOffset + e100k - 1) % 24];
        int rowOffset = (set % 2 == 1) ? 5 : 0; // even zones offset by F
        int n100k = (int)Math.Floor(n / 100000) % 20;
        char row = RowLetters[(n100k + rowOffset) % 20];

        int easting = (int)Math.Floor(e % 100000);
        int northing = (int)Math.Floor(n % 100000);
        return new MgrsRef(zone, band, $"{col}{row}", easting, northing);
    }

    /// <summary>Returns UTM easting/northing (northing with 10,000,000 false northing in the south).</summary>
    public static (double Easting, double Northing) ToUtm(double lat, double lon, int zone)
    {
        double n = F / (2 - F);
        double a = A / (1 + n) * (1 + n * n / 4 + n * n * n * n / 64);
        double[] alpha =
        {
            0,
            n / 2 - 2 * n * n / 3 + 5 * n * n * n / 16,
            13 * n * n / 48 - 3 * n * n * n / 5,
            61 * n * n * n / 240,
        };
        double phi = lat * Math.PI / 180;
        double lambda0 = ((zone - 1) * 6 - 180 + 3) * Math.PI / 180;
        double lambda = lon * Math.PI / 180 - lambda0;
        double e = Math.Sqrt(F * (2 - F));
        double t = Math.Sinh(Atanh(Math.Sin(phi)) - e * Atanh(e * Math.Sin(phi)));
        double xiP = Math.Atan2(t, Math.Cos(lambda));
        double etaP = Atanh(Math.Sin(lambda) / Math.Sqrt(1 + t * t));
        double xi = xiP, eta = etaP;
        for (int j = 1; j <= 3; j++)
        {
            xi += alpha[j] * Math.Sin(2 * j * xiP) * Math.Cosh(2 * j * etaP);
            eta += alpha[j] * Math.Cos(2 * j * xiP) * Math.Sinh(2 * j * etaP);
        }
        double easting = 500000 + K0 * a * eta;
        double northing = K0 * a * xi;
        if (lat < 0) northing += 10000000;
        return (easting, northing);
    }

    static double Atanh(double x) => 0.5 * Math.Log((1 + x) / (1 - x));
}
