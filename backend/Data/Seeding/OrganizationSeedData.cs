using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.Data.Seeding;

/// <summary>
/// DEVELOPMENT-ONLY sample organizations. Every organization, phone number (+40 700 000 xxx) and website
/// (example.org) is fictional; only the cities and street names are real, so distances and "nearby" searches
/// behave realistically. The first twelve are the ones of the mobile app's mock data.
///
/// The ids are fixed, which is what makes seeding idempotent (see <see cref="DevelopmentDataSeeder"/>).
/// Reference points for the tests and for manual checks, with the distance from central Bucharest (44.4268, 26.1025):
///   Bucharest   urgent vet 1.5 km, strays alliance 4.1 km, Herăstrău NGO 5.7 km, Voluntari NGO 9.9 km,
///               Ploiești NGO 57.6 km (outside the default 50 km radius), one INACTIVE clinic 0.7 km (never returned).
///   Elsewhere   Timișoara, Cluj-Napoca, Iași, Brașov, Sibiu, Constanța and Oradea, 1-3 organizations each.
/// A point in the middle of the Danube Delta (45.0, 29.0) has nothing within 100 km: the "empty result" case.
/// </summary>
public static class OrganizationSeedData
{
    /// <summary>The id of the n-th seed organization: stable across machines and runs.</summary>
    public static Guid IdOf(int number) => new($"5eed0001-0000-4000-8000-{number:D12}");

    /// <summary>The id of the one seed organization that is inactive.</summary>
    public static readonly Guid InactiveClinicId = IdOf(19);

    /// <summary>A new set of entities on every call, so a caller can never change the "template" for the next one.</summary>
    public static IReadOnlyList<Organization> Create() =>
    [
        // ---------- NGOs ----------
        Ngo(1, "Paws & Hearts Shelter", "Str. Libertății 24, Timișoara", "Timișoara", 45.733, 21.24,
            "+40 700 000 101", "https://example.org/paws-hearts", "Mon–Sat 10:00–17:00"),
        Ngo(2, "Second Chance Animal Rescue", "Str. Fabricii 8, Cluj-Napoca", "Cluj-Napoca", 46.76, 23.58,
            "+40 700 000 102", null, "Daily 09:00–16:00"),
        Ngo(3, "București Strays Alliance", "Șos. Olteniței 112, București", "București", 44.39, 26.11,
            "+40 700 000 103", "https://example.org/strays-alliance", "Mon–Fri 09:00–18:00"),
        Ngo(4, "Iași Animal Aid", "Str. Păcurari 45, Iași", "Iași", 47.15, 27.6,
            "+40 700 000 104", null, null),
        Ngo(5, "Brașov Pet Rescue", "Str. Lungă 130, Brașov", "Brașov", 45.66, 25.61,
            "+40 700 000 105", null, "Tue–Sun 10:00–16:00"),

        // ---------- Veterinary clinics ----------
        Vet(6, "Timiș Vet Care", "Bd. Take Ionescu 31, Timișoara", "Timișoara", 45.755, 21.23,
            "+40 700 000 201", "https://example.org/timis-vet", "Mon–Fri 08:00–20:00, Sat 09:00–14:00"),
        Vet(7, "CityPaws Veterinary Clinic", "Str. Memorandumului 15, Cluj-Napoca", "Cluj-Napoca", 46.77, 23.6,
            "+40 700 000 202", null, "Mon–Sat 09:00–19:00"),
        Vet(8, "Vet Urgent 24/7", "Calea Victoriei 201, București", "București", 44.44, 26.1,
            "+40 700 000 203", "https://example.org/vet-urgent", "Open 24/7"),
        Vet(9, "Carpathian Animal Hospital", "Str. Castelului 5, Brașov", "Brașov", 45.65, 25.6,
            "+40 700 000 204", null, "Mon–Fri 08:00–18:00"),
        Vet(10, "Iași Pet Clinic", "Bd. Carol I 22, Iași", "Iași", 47.17, 27.58,
            "+40 700 000 205", null, "Mon–Sat 09:00–18:00"),
        Vet(11, "Constanța Seaside Vet", "Bd. Mamaia 70, Constanța", "Constanța", 44.18, 28.64,
            "+40 700 000 206", null, "Daily 09:00–21:00"),
        Vet(12, "Oradea Vet Center", "Str. Republicii 9, Oradea", "Oradea", 47.06, 21.93,
            "+40 700 000 207", null, "Mon–Fri 09:00–17:00"),

        // ---------- Added for the nearby searches (more than one hit, different distances, a far one) ----------
        Ngo(13, "Herăstrău Paws Association", "Șos. Nordului 18, București", "București", 44.47, 26.065,
            "+40 700 000 106", "https://example.org/herastrau-paws", "Mon–Fri 10:00–18:00"),
        Ngo(14, "Ilfov Animal Refuge", "Str. Erou Iancu Nicolae 40, Voluntari", "Voluntari", 44.49, 26.19,
            "+40 700 000 107", null, "Sat–Sun 10:00–15:00"),
        Ngo(15, "Ploiești Companion Rescue", "Str. Gheorghe Doja 55, Ploiești", "Ploiești", 44.9419, 26.023,
            "+40 700 000 108", null, "Mon–Fri 09:00–17:00"),
        Ngo(16, "Sibiu Friends of Animals", "Str. Cisnădiei 21, Sibiu", "Sibiu", 45.7983, 24.1256,
            "+40 700 000 109", "https://example.org/sibiu-friends", "Tue–Sat 10:00–17:00"),
        Vet(17, "Cluj Night Vet", "Str. Dorobanților 60, Cluj-Napoca", "Cluj-Napoca", 46.779, 23.615,
            "+40 700 000 208", null, "Open 24/7"),
        Vet(18, "Sibiu Small Animal Clinic", "Str. Hermann Oberth 12, Sibiu", "Sibiu", 45.79, 24.14,
            "+40 700 000 209", null, "Mon–Fri 09:00–19:00"),

        // ---------- Inactive: must never show up in any result ----------
        Vet(19, "Old Town Vet (closed)", "Str. Lipscani 30, București", "București", 44.43, 26.11,
            "+40 700 000 210", null, null, isActive: false),
    ];

    private static Organization Ngo(
        int number, string name, string address, string city, double latitude, double longitude,
        string? phone, string? website, string? openingHours, bool isActive = true) =>
        Build(number, OrganizationType.NGO, name, address, city, latitude, longitude, phone, website, openingHours, isActive);

    private static Organization Vet(
        int number, string name, string address, string city, double latitude, double longitude,
        string? phone, string? website, string? openingHours, bool isActive = true) =>
        Build(number, OrganizationType.VeterinaryClinic, name, address, city, latitude, longitude, phone, website, openingHours, isActive);

    private static Organization Build(
        int number, OrganizationType type, string name, string address, string city, double latitude, double longitude,
        string? phone, string? website, string? openingHours, bool isActive) => new()
    {
        Id = IdOf(number),
        Name = name,
        Type = type,
        Address = address,
        City = city,
        Latitude = latitude,
        Longitude = longitude,
        Phone = phone,
        Email = $"contact{number}@example.org",
        Website = website,
        OpeningHours = openingHours,
        IsActive = isActive,
    };
}
