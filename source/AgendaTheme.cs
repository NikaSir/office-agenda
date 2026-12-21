using System.Security;
using Microsoft.Win32;

namespace OutlookAgenda;

internal static class AgendaTheme
{
    private const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    internal static bool IsDark(AgendaColorMode mode) => mode switch
    {
        AgendaColorMode.Light => false,
        AgendaColorMode.Dark => true,
        _ => SystemUsesDarkApps()
    };

    private static bool SystemUsesDarkApps()
    {
        try
        {
            return Registry.GetValue(PersonalizeKey, "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }
}
