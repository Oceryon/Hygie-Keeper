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
    private static readonly string Nom = @"Local\Hygie" + (Produit.DonneesDEssai ? ".Essai" : "");

    private readonly Mutex _verrou;
    private readonly EventWaitHandle _ouvrir, _quitter;
    private readonly List<RegisteredWaitHandle> _ecoutes = [];

    private InstanceUnique(Mutex verrou, EventWaitHandle ouvrir) => (_verrou, _ouvrir, _quitter) = (verrou, ouvrir, Signal(".Quitter"));

    private static EventWaitHandle Signal(string nom)
    {
        var droits = new EventWaitHandleSecurity();
        droits.AddAccessRule(new EventWaitHandleAccessRule(WindowsIdentity.GetCurrent().User!, EventWaitHandleRights.FullControl, AccessControlType.Allow));
        return EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, Nom + nom, out _, droits);
    }

    /// <summary>Rend nul si une autre instance existe déjà : elle a été prévenue.</summary>
    public static InstanceUnique? Prendre(string[] arguments)
    {
        int i = Array.IndexOf(arguments, OuvertureAdministrateur.ArgumentApres);
        if (i >= 0 && i + 1 < arguments.Length && int.TryParse(arguments[i + 1], out int precedent))
            Attendre(precedent);

        var droitsVerrou = new MutexSecurity();
        droitsVerrou.AddAccessRule(new MutexAccessRule(WindowsIdentity.GetCurrent().User!, MutexRights.FullControl, AccessControlType.Allow));

        var ouvrir = Signal(".Ouvrir");
        var verrou = MutexAcl.Create(false, Nom + ".Instance", out bool nouveau, droitsVerrou);
        if (nouveau)
            return new InstanceUnique(verrou, ouvrir);
        ouvrir.Set();
        ouvrir.Dispose();
        verrou.Dispose();
        return null;
    }

    public void Ecouter(Action ouverture, Action fermeture)
    {
        foreach (var (signal, geste) in new[] { (_ouvrir, ouverture), (_quitter, fermeture) })
            _ecoutes.Add(ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => geste(), null, Timeout.Infinite, executeOnlyOnce: false));
    }

    /// <summary>Levé quand un installateur veut la place : un passage qui attend que le PC soit libre doit alors la rendre.</summary>
    public static EventWaitHandle DemandeDePlace() => Signal(".Place");

    /// <summary>Demande à l'autre Hygie de se fermer. Faux si elle tourne encore après ce délai : elle travaille, ou ne connaît pas cette demande.</summary>
    public static bool FaireQuitter(TimeSpan patience)
    {
        long depart = Stopwatch.GetTimestamp();
        // Le signal n'existe que si une Hygie l'écoute : on ne le crée pas, il resterait levé pour la suivante.
        if (EventWaitHandle.TryOpenExisting(Nom + ".Quitter", out var quitter))
            using (quitter)
                quitter.Set();
        while (Mutex.TryOpenExisting(Nom + ".Instance", out var verrou))
        {
            verrou.Dispose();
            if (Stopwatch.GetElapsedTime(depart) > patience)
                return false;
            Thread.Sleep(200);
        }
        if (EventWaitHandle.TryOpenExisting(Nom + ".Place", out var place))
            using (place)
                place.Set();
        return true;
    }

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
        foreach (var ecoute in _ecoutes)
            ecoute.Unregister(null);
        _ouvrir.Dispose();
        _quitter.Dispose();
        _verrou.Dispose();
    }
}
