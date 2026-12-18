namespace larpSync.Core.Geo;

// x is east, y is north, z is up
public readonly record struct ArmaVec(double X, double Y, double Z)
{
    public double[] ToArray() => new[] { Math.Round(X, 3), Math.Round(Y, 3), Math.Round(Z, 3) };
}

// converts between the dcs map and the arma map (north is a bit different on each)
public static class Bekaa
{
    public const double OriginEasting = 765024.1;
    public const double OriginNorthing = 3759747.3 - 20480;
    public const double Size = 20480;

    public static (double X, double Y) ToArma(double latDeg, double lonDeg)
    {
        (double e, double n) = TransverseMercator.Utm36N.Forward(latDeg, lonDeg);
        return (e - OriginEasting, n - OriginNorthing);
    }

    public static (double Lat, double Lon) ToLatLon(double x, double y) =>
        TransverseMercator.Utm36N.Inverse(x + OriginEasting, y + OriginNorthing);

    // in dcs x is north and z is east
    public static (double X, double Z) ToDcs(double latDeg, double lonDeg)
    {
        (double e, double n) = TransverseMercator.DcsSyria.Forward(latDeg, lonDeg);
        return (n, e);
    }

    public static (double Lat, double Lon) DcsToLatLon(double dcsX, double dcsZ) =>
        TransverseMercator.DcsSyria.Inverse(dcsZ, dcsX);

    public static (double X, double Z) ArmaToDcs(double x, double y)
    {
        (double lat, double lon) = ToLatLon(x, y);
        return ToDcs(lat, lon);
    }

    // margin is in metres
    public static (double MinX, double MaxX, double MinZ, double MaxZ) DcsBox(double margin)
    {
        double minX = double.MaxValue, maxX = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
        foreach ((double x, double y) in new[] { (0.0, 0.0), (Size, 0.0), (0.0, Size), (Size, Size) })
        {
            (double dx, double dz) = ArmaToDcs(x, y);
            minX = Math.Min(minX, dx);
            maxX = Math.Max(maxX, dx);
            minZ = Math.Min(minZ, dz);
            maxZ = Math.Max(maxZ, dz);
        }
        return (minX - margin, maxX + margin, minZ - margin, maxZ + margin);
    }

    public static bool OnMap(double x, double y, double margin = 0) =>
        x >= -margin && y >= -margin && x <= Size + margin && y <= Size + margin;

    // add this to a dcs heading to get an arma one
    public static double DcsToArmaRotation(double latDeg, double lonDeg)
    {
        TransverseMercator dcs = TransverseMercator.DcsSyria;
        (double e, double n) = dcs.Forward(latDeg, lonDeg);
        (double lat2, double lon2) = dcs.Inverse(e, n + 100);
        (double x1, double y1) = ToArma(latDeg, lonDeg);
        (double x2, double y2) = ToArma(lat2, lon2);
        return Math.Atan2(x2 - x1, y2 - y1) * 180 / Math.PI;
    }

    // for directions and speeds, not positions
    public static ArmaVec DcsVectorToArma(double dcsX, double dcsY, double dcsZ, double latDeg, double lonDeg)
    {
        double d = DcsToArmaRotation(latDeg, lonDeg) * Math.PI / 180;
        double north = dcsX, east = dcsZ;
        return new ArmaVec(east * Math.Cos(d) + north * Math.Sin(d), north * Math.Cos(d) - east * Math.Sin(d), dcsY);
    }

    public static double ArmaDirToDcsHeading(double armaDirDeg, double x, double y)
    {
        (double lat, double lon) = ToLatLon(x, y);
        double h = armaDirDeg - DcsToArmaRotation(lat, lon);
        return ((h % 360) + 360) % 360;
    }
}
