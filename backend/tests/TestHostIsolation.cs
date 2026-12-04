using Apollo.Backend.Emr;
using Microsoft.Extensions.DependencyInjection;

namespace Apollo.Backend.Tests;

internal static class TestHostIsolation
{
    public static void DisableBackgroundMessaging(IServiceCollection services)
    {
        // API/provider tests must never start a broker inherited from local deployment secrets.
        foreach (var registration in services.Where(s => s.ImplementationType == typeof(EmrMessagingService)).ToArray())
            services.Remove(registration);
    }
}
