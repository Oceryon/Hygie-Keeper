using System.Runtime.InteropServices;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Suggestions;

/// <param name="Id">Identifiant d'application écrit dans le raccourci (« MSEdge », « Microsoft.Office.WINWORD.EXE.15 »), ou vide.</param>
public sealed record RaccourciWindows(string Fichier, string Cible, string Id);

/// <summary>Raccourcis du Bureau, du menu Démarrer et de la barre des tâches, de ce compte et de tous. Lecture seule.</summary>
public static class RaccourcisWindows
{
    public static IReadOnlyList<RaccourciWindows> Lister(CancellationToken jeton) => Lister(new[]
    {
        Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory,
        Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms,
    }.Select(Environment.GetFolderPath).Append(DernierUsage.Epingles), jeton);

    internal static IReadOnlyList<RaccourciWindows> Lister(IEnumerable<string> dossiers, CancellationToken jeton)
    {
        dynamic lecteur = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic coquille = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        var liste = new List<RaccourciWindows>();
        foreach (var groupe in dossiers.Where(d => Path.IsPathFullyQualified(d) && Directory.Exists(d))
            .SelectMany(d => ExplorateurFichiers.Fichiers(new DirectoryInfo(d), "*.lnk", true, jeton)).GroupBy(f => f.DirectoryName!))
        {
            dynamic? dossier = coquille.NameSpace(groupe.Key);
            foreach (var f in groupe)
                try
                {
                    // CreateShortcut lit un raccourci existant ; rien n'est écrit sans Save.
                    var cible = (string?)lecteur.CreateShortcut(f.FullName).TargetPath;
                    var id = (object?)dossier?.ParseName(f.Name)?.ExtendedProperty("System.AppUserModel.ID") as string;
                    if (!string.IsNullOrWhiteSpace(cible))
                        liste.Add(new(f.FullName, cible, id ?? ""));
                }
                catch (Exception e) when (ErreurWindows.Est(e)) { }
        }
        return liste;
    }
}
