using Reunio.Api.Common;

namespace Reunio.Api.Tests;

public class GeoMathTests
{
    private const double EarthRadiusKm = 6371.0088;

    /// <summary>The point at this distance and bearing from the start (great-circle "destination point").</summary>
    private static (double Latitude, double Longitude) Destination(
        double latitude, double longitude, double distanceKm, double bearingDegrees)
    {
        var angular = distanceKm / EarthRadiusKm;
        var bearing = bearingDegrees * Math.PI / 180;
        var lat1 = latitude * Math.PI / 180;
        var lon1 = longitude * Math.PI / 180;

        var lat2 = Math.Asin(Math.Sin(lat1) * Math.Cos(angular) + Math.Cos(lat1) * Math.Sin(angular) * Math.Cos(bearing));
        var lon2 = lon1 + Math.Atan2(
            Math.Sin(bearing) * Math.Sin(angular) * Math.Cos(lat1),
            Math.Cos(angular) - Math.Sin(lat1) * Math.Sin(lat2));

        return (lat2 * 180 / Math.PI, lon2 * 180 / Math.PI);
    }

    [Theory]
    [InlineData(44.4268, 26.1025, 1)]   // Bucharest
    [InlineData(44.4268, 26.1025, 50)]
    [InlineData(47.1585, 27.6014, 150)] // Iași
    [InlineData(46.7712, 23.6236, 200)] // Cluj-Napoca
    [InlineData(0, 0, 200)]
    [InlineData(-33.9, 151.2, 100)]
    [InlineData(70, 25, 200)]
    public void The_box_contains_every_point_of_the_circle(double latitude, double longitude, double radiusKm)
    {
        var box = GeoMath.BoundingBox(latitude, longitude, radiusKm);

        for (var bearing = 0; bearing < 360; bearing += 3)
        {
            // Just inside the edge: this is exactly what the exact distance check would still accept.
            var (lat, lon) = Destination(latitude, longitude, radiusKm * 0.9999, bearing);

            Assert.True(GeoMath.HaversineKm(latitude, longitude, lat, lon) <= radiusKm);
            Assert.InRange(lat, box.MinLat, box.MaxLat);
            Assert.InRange(lon, box.MinLon, box.MaxLon);
        }
    }

    [Fact]
    public void The_box_is_clamped_to_valid_coordinates()
    {
        var box = GeoMath.BoundingBox(89.9, 179.9, 200);

        Assert.InRange(box.MinLat, -90, 90);
        Assert.InRange(box.MaxLat, -90, 90);
        Assert.InRange(box.MinLon, -180, 180);
        Assert.InRange(box.MaxLon, -180, 180);
    }

    [Fact]
    public void The_box_is_not_much_larger_than_the_circle()
    {
        // A pre-filter that is too generous would defeat its purpose: 50 km around Bucharest stays well below 2 x 60 km.
        var box = GeoMath.BoundingBox(44.4268, 26.1025, 50);

        Assert.InRange((box.MaxLat - box.MinLat) * 111.195, 100, 102);
        Assert.InRange((box.MaxLon - box.MinLon) * 111.195 * Math.Cos(44.4268 * Math.PI / 180), 100, 104);
    }

    [Fact]
    public void The_distance_between_known_cities_is_right()
    {
        // Bucharest - Cluj-Napoca, about 324 km as the crow flies.
        var distance = GeoMath.HaversineKm(44.4268, 26.1025, 46.7712, 23.6236);

        Assert.InRange(distance, 320, 330);
        Assert.Equal(0, GeoMath.HaversineKm(44.4268, 26.1025, 44.4268, 26.1025), precision: 9);
    }
}
