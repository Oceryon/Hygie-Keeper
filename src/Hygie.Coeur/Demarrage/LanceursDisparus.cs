using System.ComponentModel;
using Microsoft.Win32;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Demarrage;

public enum GenreLanceur
{
    Service,
    Pilote,
    Tache,
}

/// <summary>Un service, un pilote ou une tâche que Windows garde alors que son programme n'est plus là.</summary>
/// <param name="Cle">Nom du service, ou chemin complet de la tâche.</param>
public sealed record LanceurDisparu(GenreLanceur Genre, string Cle, string Nom, string Fichier)
{
    /// <summary>La tâche telle que la lit le Planificateur ; nulle pour un service.</summary>
    internal ElementDemarrage? Tache { get; init; }

    public string Titre => $"{Genre switch { GenreLanceur.Service => "Service", GenreLanceur.Pilote => "Pilote", _ => "Tâche" }} : {Nom}";
}

/// <summary>
/// Ce que les désinstallateurs oublient. Sans effet le plus souvent, mais si le dossier du programme peut être recréé par
/// n'importe qui, Windows lancera ce qu'on y aura mis, avec tous les droits.
/// </summary>
public static class LanceursDisparus
{
    private const string Services = @"SYSTEM\CurrentControlSet\Services";

    /// <param name="avecDemarrage">Vrai pour y mettre aussi les tâches du démarrage, que l'onglet Démarrage de la page Programmes montre déjà.</param>
    public static IReadOnlyList<LanceurDisparu> Lister(bool avecDemarrage) =>
        [.. DesServices(Registry.LocalMachine), .. TachesPlanifiees.Disparues(avecDemarrage).Select(t => new LanceurDisparu(GenreLanceur.Tache, t.Cle, t.Nom, t.Executable!) { Tache = t })];

    internal static IEnumerable<LanceurDisparu> DesServices(RegistryKey machine)
    {
        using var services = machine.OpenSubKey(Services);
        foreach (var nom in services?.GetSubKeyNames() ?? [])
            if (Lire(machine, nom) is { } disparu)
                yield return disparu;
    }

    private static LanceurDisparu? Lire(RegistryKey machine, string nom)
    {
        try
        {
            using var cle = machine.OpenSubKey($@"{Services}\{nom}");
            if (cle?.GetValue("ImagePath") is not string image || cle.GetValue("Type") is not int type)
                return null;
            bool pilote = (type & 0x30) == 0;
            var commande = LigneCommande.DeService(image, pilote);
            var fichier = pilote ? commande : LigneCommande.Executable(commande);
            return fichier is null || !Path.IsPathFullyQualified(fichier) || !NettoyageRegistre.CibleAbsente(fichier) ? null
                : new(pilote ? GenreLanceur.Pilote : GenreLanceur.Service, nom, ServicesTiers.Texte(cle.GetValue("DisplayName") as string) ?? nom, fichier);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    /// <summary>Retire ce reste après l'avoir exporté. Rend le chemin de la sauvegarde.</summary>
    /// <exception cref="InvalidOperationException">Le programme est revenu entre-temps.</exception>
    /// <exception cref="Win32Exception">Windows refuse de retirer le service.</exception>
    public static string Supprimer(LanceurDisparu lanceur)
    {
        if (lanceur.Tache is { } tache)
            return TachesPlanifiees.SupprimerOrpheline(tache);
        if (Lire(Registry.LocalMachine, lanceur.Cle) is not { } actuel || actuel.Fichier != lanceur.Fichier)
            throw new InvalidOperationException($"{lanceur.Titre} a changé depuis la recherche. Recommence-la.");
        var sauvegarde = Sauvegardes.ExporterCle(Registry.LocalMachine, $@"{Services}\{lanceur.Cle}", "service-" + lanceur.Cle);
        ServicesTiers.Supprimer(lanceur.Cle);
        return sauvegarde;
    }
}
