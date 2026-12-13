namespace Reunio.Api.Common;

public static class GeoMath
{
    private const double EarthRadiusKm = 6371.0088;

    public static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        var dLat = ToRadians(lat2 - lat1);
        var dLon = ToRadians(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>
    /// Kilometres per degree used to size the bounding box. The sphere of <see cref="HaversineKm"/> has 111.195 km per
    /// degree; the box uses a slightly SMALLER number so it is slightly larger than the circle and can never cut off
    /// a point the exact distance check would accept (111.32, the length of a degree of longitude at the equator,
    /// made the box about 0.1 % too small, losing points in the outermost ~100 m of a 100 km radius).
    /// </summary>
    private const double BoxKmPerDegree = 111.0;

    /// <summary>A rectangle that fully contains the circle, for a cheap indexed pre-filter before the exact distance check.</summary>
    public static (double MinLat, double MaxLat, double MinLon, double MaxLon) BoundingBox(
        double latitude, double longitude, double radiusKm)
    {
        var dLat = radiusKm / BoxKmPerDegree;

        // Meridians converge towards the poles: the circle is widest (in degrees of longitude) at the edge of the box
        // closest to the pole, so that is the latitude whose cosine decides the width.
        var cos = Math.Cos(ToRadians(Math.Min(89.9, Math.Abs(latitude) + dLat)));
        var dLon = cos < 0.01 ? 180 : radiusKm / (BoxKmPerDegree * cos);

        return (
            Math.Max(-90, latitude - dLat),
            Math.Min(90, latitude + dLat),
            Math.Max(-180, longitude - dLon),
            Math.Min(180, longitude + dLon));
    }

    /// <summary>
    /// Approximate-location privacy: snaps a point to the centre of a ~550 m grid cell, so
    /// the response doesn't reveal the exact position. Deterministic, so the pin doesn't jump around.
    /// </summary>
    public static (double Latitude, double Longitude) SnapToGrid(double latitude, double longitude)
    {
        const double cell = 0.005;
        return (
            Math.Floor(latitude / cell) * cell + cell / 2,
            Math.Floor(longitude / cell) * cell + cell / 2);
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180;
}
