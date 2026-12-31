using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;

namespace Bilrost.Dashboard;

/// <summary>Registers the services required by the Bilrost Fluent UI dashboard.</summary>
public static class DashboardServiceCollectionExtensions
{
    /// <summary>
    /// Adds Fluent UI components and Blazor authorization services used by the dashboard.
    /// The host must configure its authentication scheme and middleware.
    /// </summary>
    public static IServiceCollection AddBilrostDashboard(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddFluentUIComponents();
        services.AddAuthorization();
        services.AddCascadingAuthenticationState();
        return services;
    }
}