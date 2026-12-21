using System.Reflection;

namespace OutlookAgenda;

internal static class AgendaApplicationInfo
{
    internal static string Version { get; } = typeof(AgendaApplicationInfo).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+', 2)[0];
}
