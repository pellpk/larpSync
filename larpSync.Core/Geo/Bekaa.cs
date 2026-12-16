namespace larpSync.Core.Geo;

/// <summary>A position or direction in Arma's world frame: X east, Y north, Z up (metres, ASL for positions).</summary>
public readonly record struct ArmaVec(double X, double Y, double Z)
{
    public double[] ToArray() => new[] { Math.Round(X, 3), Math.Round(Y, 3), Math.Round(Z, 3) };
}

/// <summary>
/// Converts between DCS World (Syria map) and the [R*] Bekaa Valley Arma map. The Arma map is a 20.48 km square
/// on UTM zone 36N with its south-west corner at E 765024.1, N 3739267.3, so Arma X/Y = UTM easting/northing
/// minus that corner. Directions need a small rotation because DCS's map north, Arma's grid north and true north
/// are all a degree or two apart here.
/// </summary>
public static class Bekaa
{
    public const double OriginEasting = 765024.1;
    public const double OriginNorthing = 3759747.3 - 20480;   // 3739267.3
    public const double Size = 20480;

    /// <summary>Latitude/longitude to Arma X/Y.</summary>
    public static (double X, double Y) ToArma(double latDeg, double lonDeg)
    {
        var (e, n) = TransverseMercator.Utm36N.Forward(latDeg, lonDeg);
        return (e - OriginEasting, n - OriginNorthing);
    }

    /// <summary>Arma X/Y to latitude/longitude.</summary>
    public static (double Lat, double Lon) ToLatLon(double x, double y) =>
        TransverseMercator.Utm36N.Inverse(x + OriginEasting, y + OriginNorthing);

    /// <summary>Latitude/longitude to DCS map coordinates (DCS x = north, DCS z = east).</summary>
    public static (double X, double Z) ToDcs(double latDeg, double lonDeg)
    {
        var (e, n) = TransverseMercator.DcsSyria.Forward(latDeg, lonDeg);
        return (n, e);
    }

    /// <summary>DCS map coordinates (DCS x = north, DCS z = east) to latitude/longitude.</summary>
    public static (double Lat, double Lon) DcsToLatLon(double dcsX, double dcsZ) =>
        TransverseMercator.DcsSyria.Inverse(dcsZ, dcsX);

    /// <summary>Arma X/Y to DCS map coordinates (DCS x = north, DCS z = east).</summary>
    public static (double X, double Z) ArmaToDcs(double x, double y)
    {
        var (lat, lon) = ToLatLon(x, y);
        return ToDcs(lat, lon);
    }

    /// <summary>The Arma map's corners in DCS map coordinates, grown by a margin (metres): minX, maxX, minZ, maxZ.</summary>
    public static (double MinX, double MaxX, double MinZ, double MaxZ) DcsBox(double margin)
    {
        double minX = double.MaxValue, maxX = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
        foreach (var (x, y) in new[] { (0.0, 0.0), (Size, 0.0), (0.0, Size), (Size, Size) })
        {
            var (dx, dz) = ArmaToDcs(x, y);
            minX = Math.Min(minX, dx); maxX = Math.Max(maxX, dx);
            minZ = Math.Min(minZ, dz); maxZ = Math.Max(maxZ, dz);
        }
        return (minX - margin, maxX + margin, minZ - margin, maxZ + margin);
    }

    /// <summary>True if an Arma X/Y lies on the map (with an optional margin in metres).</summary>
    public static bool OnMap(double x, double y, double margin = 0) =>
        x >= -margin && y >= -margin && x <= Size + margin && y <= Size + margin;

    /// <summary>
    /// Angle (degrees, clockwise) from Arma's grid north to DCS's map north at a point: add it to a DCS map
    /// heading to get an Arma direction.
    /// </summary>
    public static double DcsToArmaRotation(double latDeg, double lonDeg)
    {
        var dcs = TransverseMercator.DcsSyria;
        var (e, n) = dcs.Forward(latDeg, lonDeg);
        var (lat2, lon2) = dcs.Inverse(e, n + 100);                // 100 m towards DCS map north
        var (x1, y1) = ToArma(latDeg, lonDeg);
        var (x2, y2) = ToArma(lat2, lon2);
        return Math.Atan2(x2 - x1, y2 - y1) * 180 / Math.PI;
    }

    /// <summary>
    /// A DCS vector (DCS frame: x north, y up, z east; e.g. a unit's forward, up or velocity vector) in Arma's frame.
    /// </summary>
    public static ArmaVec DcsVectorToArma(double dcsX, double dcsY, double dcsZ, double latDeg, double lonDeg)
    {
        double d = DcsToArmaRotation(latDeg, lonDeg) * Math.PI / 180;
        double north = dcsX, east = dcsZ;
        return new ArmaVec(east * Math.Cos(d) + north * Math.Sin(d), north * Math.Cos(d) - east * Math.Sin(d), dcsY);
    }

    /// <summary>An Arma direction (degrees from grid north) as a DCS map heading (degrees), e.g. for a DCS static.</summary>
    public static double ArmaDirToDcsHeading(double armaDirDeg, double x, double y)
    {
        var (lat, lon) = ToLatLon(x, y);
        double h = armaDirDeg - DcsToArmaRotation(lat, lon);
        return ((h % 360) + 360) % 360;
    }
}
