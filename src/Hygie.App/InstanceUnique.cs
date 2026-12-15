using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>
/// Une seule Hygie à la fois : la seconde demande à la première d'ouvrir sa fenêtre, puis se retire.
/// Les objets sont ouverts au compte de l'utilisateur, pour que l'échange marche aussi quand l'une des
/// deux tourne en administrateur.
/// </summary>
internal sealed class InstanceUnique : IDisposable
{
    /// <summary>Suivi d'un numéro de processus : attendre sa fin avant de prendre la place (relance en administrateur).</summary>
    public const string ArgumentApres = "--apres";

    private static readonly string Nom = @"Local\Hygie" + (Produit.DonneesDEssai ? ".Essai" : "");

    private readonly Mutex _verrou;
    private readonly EventWaitHandle _ouvrir;
    private RegisteredWaitHandle? _ecoute;

    private InstanceUnique(Mutex verrou, EventWaitHandle ouvrir) => (_verrou, _ouvrir) = (verrou, ouvrir);

    /// <summary>Rend nul si une autre instance existe déjà : elle a été prévenue.</summary>
    public static InstanceUnique? Prendre(string[] arguments)
    {
        int i = Array.IndexOf(arguments, ArgumentApres);
        if (i >= 0 && i + 1 < arguments.Length && int.TryParse(arguments[i + 1], out int precedent))
            Attendre(precedent);

        var moi = WindowsIdentity.GetCurrent().User!;
        var droitsVerrou = new MutexSecurity();
        droitsVerrou.AddAccessRule(new MutexAccessRule(moi, MutexRights.FullControl, AccessControlType.Allow));
        var droitsOuvrir = new EventWaitHandleSecurity();
        droitsOuvrir.AddAccessRule(new EventWaitHandleAccessRule(moi, EventWaitHandleRights.FullControl, AccessControlType.Allow));

        var ouvrir = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, Nom + ".Ouvrir", out _, droitsOuvrir);
        var verrou = MutexAcl.Create(false, Nom + ".Instance", out bool nouveau, droitsVerrou);
        if (nouveau)
            return new InstanceUnique(verrou, ouvrir);
        ouvrir.Set();
        ouvrir.Dispose();
        verrou.Dispose();
        return null;
    }

    public void Ecouter(Action ouverture) =>
        _ecoute = ThreadPool.RegisterWaitForSingleObject(_ouvrir, (_, _) => ouverture(), null, Timeout.Infinite, executeOnlyOnce: false);

    private static void Attendre(int numero)
    {
        try
        {
            using var p = Process.GetProcessById(numero);
            p.WaitForExit(10_000);
        }
        catch (ArgumentException) { }
    }

    public void Dispose()
    {
        _ecoute?.Unregister(null);
        _ouvrir.Dispose();
        _verrou.Dispose();
    }
}
