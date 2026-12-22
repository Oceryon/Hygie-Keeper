using System.ComponentModel;
using System.Management;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.CSharp.RuntimeBinder;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Ce que Windows refuse ou ne trouve pas quand on l'interroge par COM ou par WMI. .NET traduit les codes les plus courants
/// en exceptions ordinaires : 0x80070002 arrive en <see cref="FileNotFoundException"/>, jamais en <see cref="COMException"/>.
/// N'attraper que COMException laissait donc une seule tâche planifiée abîmée arrêter toute une page.
/// </summary>
public static class ErreurWindows
{
    public static bool Est(Exception e) => e is ExternalException or IOException or UnauthorizedAccessException or SecurityException or ManagementException
        or RuntimeBinderException or InvalidOperationException or ArgumentException or InvalidCastException or NotImplementedException or NotSupportedException or TimeoutException;
}
