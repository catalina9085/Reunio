using System.Reflection;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Reunio.Api.Services.Interfaces;

namespace Reunio.Api.Configuration;

/// <summary>
/// Controllers are not part of the container's own validation (MVC creates them on demand), so a controller whose
/// constructor needs an unregistered service would only fail on its first request. This checks them at startup.
/// </summary>
public static class StartupValidation
{
    /// <summary>
    /// Services that controllers already depend on but that have no implementation yet (planned for later
    /// milestones). Their controllers start, log a warning, and fail per request. Delete an entry as soon as its
    /// service is registered: a unit test fails for an entry that is registered already, and any OTHER missing
    /// service stops the application from starting.
    /// </summary>
    public static IReadOnlySet<Type> PendingServices { get; } = new HashSet<Type>
    {
        typeof(IPostService),
        typeof(IPostAnalysisService),
        typeof(ICommentService),
        typeof(INotificationService),
        typeof(IOrganizationService),
        typeof(IMapService),
        typeof(IUserService),
    };

    public sealed record ControllerDependencyGap(Type Controller, Type Dependency);

    /// <summary>Every (controller, constructor dependency) pair the container can't satisfy.</summary>
    public static IReadOnlyList<ControllerDependencyGap> FindControllerDependencyGaps(IServiceProvider services)
    {
        var feature = new ControllerFeature();
        services.GetRequiredService<ApplicationPartManager>().PopulateFeature(feature);

        var isService = services.GetRequiredService<IServiceProviderIsService>();
        var gaps = new List<ControllerDependencyGap>();

        foreach (var controller in feature.Controllers)
        {
            var constructor = controller.AsType()
                .GetConstructors(BindingFlags.Public | BindingFlags.Instance)
                .OrderByDescending(candidate => candidate.GetParameters().Length)
                .FirstOrDefault();

            if (constructor is null)
            {
                continue;
            }

            gaps.AddRange(constructor.GetParameters()
                .Where(parameter => !parameter.HasDefaultValue && !isService.IsService(parameter.ParameterType))
                .Select(parameter => new ControllerDependencyGap(controller.AsType(), parameter.ParameterType)));
        }

        return gaps;
    }

    /// <summary>
    /// Throws when a controller needs a service that is neither registered nor listed in <see cref="PendingServices"/>;
    /// logs a warning for the pending ones.
    /// </summary>
    public static void ValidateControllerDependencies(this IServiceProvider services, ILogger logger)
    {
        var gaps = FindControllerDependencyGaps(services);

        var unexpected = gaps.Where(gap => !PendingServices.Contains(gap.Dependency)).ToList();
        if (unexpected.Count > 0)
        {
            throw new InvalidOperationException(
                "Controllers depend on services that are not registered: " +
                string.Join(", ", unexpected.Select(gap => $"{gap.Controller.Name} -> {gap.Dependency.Name}")) + ".");
        }

        foreach (var controller in gaps.GroupBy(gap => gap.Controller))
        {
            logger.LogWarning(
                "{Controller} will fail every request until these services are implemented: {Services}.",
                controller.Key.Name,
                string.Join(", ", controller.Select(gap => gap.Dependency.Name)));
        }
    }
}
