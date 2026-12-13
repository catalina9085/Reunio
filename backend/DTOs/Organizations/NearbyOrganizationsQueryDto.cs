using System.ComponentModel.DataAnnotations;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.DTOs.Organizations;

public class NearbyOrganizationsQueryDto
{
    [Required]
    [Range(-90, 90)]
    public double Latitude { get; set; }

    [Required]
    [Range(-180, 180)]
    public double Longitude { get; set; }

    [Range(1, 200)]
    public double RadiusKm { get; set; } = 50;

    public OrganizationType? Type { get; set; }

    [Range(1, 50)]
    public int Limit { get; set; } = 10;
}
