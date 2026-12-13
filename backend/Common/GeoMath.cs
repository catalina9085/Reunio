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

    /// <summary>A rectangle that fully contains the circle, for a cheap indexed pre-filter before the exact distance check.</summary>
    public static (double MinLat, double MaxLat, double MinLon, double MaxLon) BoundingBox(
        double latitude, double longitude, double radiusKm)
    {
        var dLat = radiusKm / 111.32;
        var cos = Math.Cos(ToRadians(latitude));
        var dLon = cos < 0.01 ? 180 : radiusKm / (111.32 * cos);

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
