namespace larpSync.Core.Geo;

/// <summary>
/// Transverse Mercator on the WGS84 ellipsoid (Krüger series, accurate to well under a millimetre this close
/// to the central meridian). Used for both UTM zone 36N (the Arma map's grid) and DCS's Syria map projection.
/// </summary>
public sealed class TransverseMercator
{
    private const double A = 6378137.0, F = 1 / 298.257223563;
    private static readonly double N = F / (2 - F);
    private static readonly double Ar = A / (1 + N) * (1 + N * N / 4 + Math.Pow(N, 4) / 64);
    private static readonly double[] Alpha = { N / 2 - 2 * N * N / 3 + 5 * N * N * N / 16, 13 * N * N / 48 - 3 * N * N * N / 5, 61 * N * N * N / 240 };
    private static readonly double[] Beta = { N / 2 - 2 * N * N / 3 + 37 * N * N * N / 96, N * N / 48 + N * N * N / 15, 17 * N * N * N / 480 };
    private static readonly double[] Delta = { 2 * N - 2 * N * N / 3 - 2 * N * N * N, 7 * N * N / 3 - 8 * N * N * N / 5, 56 * N * N * N / 15 };

    private readonly double _lon0, _k0, _e0, _n0;

    public TransverseMercator(double centralMeridianDeg, double scale, double falseEasting, double falseNorthing)
    {
        _lon0 = centralMeridianDeg; _k0 = scale; _e0 = falseEasting; _n0 = falseNorthing;
    }

    /// <summary>UTM zone 36 north, which the Bekaa Arma map is laid out on.</summary>
    public static readonly TransverseMercator Utm36N = new(33, 0.9996, 500000, 0);

    /// <summary>DCS World's Syria map projection (DCS x = northing, DCS z = easting).</summary>
    public static readonly TransverseMercator DcsSyria = new(39, 0.9996, 282801.00000003993, -3879865.9999999935);

    /// <summary>Latitude/longitude (degrees) to easting/northing (metres).</summary>
    public (double E, double N) Forward(double latDeg, double lonDeg)
    {
        double p = latDeg * Math.PI / 180, l = (lonDeg - _lon0) * Math.PI / 180;
        double s = 2 * Math.Sqrt(N) / (1 + N);
        double t = Math.Sinh(Math.Atanh(Math.Sin(p)) - s * Math.Atanh(s * Math.Sin(p)));
        double xi = Math.Atan2(t, Math.Cos(l)), eta = Math.Atanh(Math.Sin(l) / Math.Sqrt(1 + t * t));
        double e = eta, n = xi;
        for (int j = 0; j < 3; j++)
        {
            int k = 2 * (j + 1);
            e += Alpha[j] * Math.Cos(k * xi) * Math.Sinh(k * eta);
            n += Alpha[j] * Math.Sin(k * xi) * Math.Cosh(k * eta);
        }
        return (_e0 + _k0 * Ar * e, _n0 + _k0 * Ar * n);
    }

    /// <summary>Easting/northing (metres) to latitude/longitude (degrees).</summary>
    public (double Lat, double Lon) Inverse(double easting, double northing)
    {
        double xi = (northing - _n0) / (_k0 * Ar), eta = (easting - _e0) / (_k0 * Ar);
        double xp = xi, ep = eta;
        for (int j = 0; j < 3; j++)
        {
            int k = 2 * (j + 1);
            xp -= Beta[j] * Math.Sin(k * xi) * Math.Cosh(k * eta);
            ep -= Beta[j] * Math.Cos(k * xi) * Math.Sinh(k * eta);
        }
        double chi = Math.Asin(Math.Sin(xp) / Math.Cosh(ep)), p = chi;
        for (int j = 0; j < 3; j++) p += Delta[j] * Math.Sin(2 * (j + 1) * chi);
        return (p * 180 / Math.PI, _lon0 + Math.Atan2(Math.Sinh(ep), Math.Cos(xp)) * 180 / Math.PI);
    }
}
