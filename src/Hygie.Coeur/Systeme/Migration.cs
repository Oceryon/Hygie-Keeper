using System.Runtime.InteropServices;
using Hygie.Coeur.Surveillance;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Reprise d'une installation de NettoyeurPC, l'ancien nom de l'application (renommée Hygie en
/// décembre 2026). Le dossier de données porte les dossiers protégés (protection.json) : sans lui,
/// leurs verrous ne se lèveraient plus depuis l'application. Idempotente, et sans effet sur un poste
/// qui n'a jamais connu l'ancien nom.
/// </summary>
public static class Migration
{
    public const string AncienNom = "NettoyeurPC";
    public const string Argument = "--migrer";
    public const string AncienneTache = AncienNom + " - nettoyage planifié";

    /// <summary>Reprend données et nettoyage planifié ; rend ce qui a été fait, une ligne par action.</summary>
    public static IReadOnlyList<string> Executer(string executable)
    {
        var faits = new List<string>();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var donnees = MigrerDonnees(local);
        if (donnees is not null)
            faits.Add(donnees);
        try
        {
            var tache = MigrerTache(executable);
            if (tache is not null)
                faits.Add(tache);
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException)
        {
            faits.Add($"tâche planifiée non reprise : {e.Message}");
        }
        return faits;
    }

    /// <summary>
    /// Déplace %LocalAppData%\NettoyeurPC vers %LocalAppData%\Hygie. Si les deux existent, ne fait que
    /// compléter Hygie avec les fichiers qui lui manquent, sans jamais en écraser un, puis laisse
    /// l'ancien dossier en place.
    /// </summary>
    public static string? MigrerDonnees(string racine)
    {
        var ancien = Path.Combine(racine, AncienNom);
        var nouveau = Path.Combine(racine, "Hygie");
        if (!Directory.Exists(ancien))
            return null;
        if (!Directory.Exists(nouveau))
        {
            Directory.Move(ancien, nouveau);
            return $"données reprises : {ancien} -> {nouveau}";
        }
        var copies = 0;
        foreach (var fichier in Directory.EnumerateFiles(ancien, "*", SearchOption.AllDirectories))
        {
            var cible = Path.Combine(nouveau, Path.GetRelativePath(ancien, fichier));
            if (File.Exists(cible))
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(cible)!);
            File.Copy(fichier, cible);
            copies++;
        }
        return copies == 0 ? null : $"{Mots.Nombre(copies, "fichier repris")} de {ancien}, laissé en place";
    }

    /// <summary>Réenregistre l'ancienne tâche au nouveau nom, même jour et même heure, vers l'exécutable donné.</summary>
    public static string? MigrerTache(string executable)
    {
        var ancienne = NettoyagePlanifie.Lire(AncienneTache);
        // Une tâche refaite à la main est l'affaire de son auteur : pas de jour ni d'heure à reprendre.
        if (ancienne is null or { Modifiee: true })
            return null;
        if (NettoyagePlanifie.Lire() is null)
            NettoyagePlanifie.Enregistrer(executable, ancienne.Jour, ancienne.Heure);
        NettoyagePlanifie.Supprimer(AncienneTache);
        return $"nettoyage planifié repris : {ancienne.Jour}, {ancienne.Heure} h";
    }
}
