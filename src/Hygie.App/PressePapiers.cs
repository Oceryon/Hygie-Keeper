using System.Runtime.InteropServices;
using System.Windows;

namespace Hygie.App;

internal static class PressePapiers
{
    /// <summary>Faux si un autre programme tient le presse-papiers, ce que Windows permet à n'importe lequel.</summary>
    public static bool Copier(string texte)
    {
        try
        {
            Clipboard.SetText(Hygie.Coeur.Systeme.Langue.T(texte));
            return true;
        }
        catch (COMException) { return false; }
    }
}
