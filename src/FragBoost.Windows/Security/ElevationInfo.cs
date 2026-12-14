using System.Security.Principal;

namespace FragBoost.Windows.Security;

public static class ElevationInfo
{
    /// <summary>True quando o processo atual roda como administrador.</summary>
    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
