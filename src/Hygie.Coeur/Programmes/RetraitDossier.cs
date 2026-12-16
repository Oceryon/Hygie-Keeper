using System.Diagnostics;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Programmes;

/// <param name="Connu">Programme de la liste à qui appartient ce dossier : son désinstallateur fera mieux que nous.</param>
/// <param name="Refus">Pourquoi Hygie n'y touche pas, ou vide.</param>
/// <param name="Surs">Le dossier et ses raccourcis : ce qui lui appartient sans aucun doute.</param>
/// <param name="Proches">Trouvés au seul nom du dossier, donc à vérifier un par un.</param>
public sealed record ExamenDossier(string Nom, ProgrammeInstalle? Connu, string Refus, IReadOnlyList<Reste> Surs, IReadOnlyList<Reste> Proches);

/// <summary>
/// Retrait d'un programme absent de la liste de Windows : copié à la main, ou dont le désinstallateur a disparu.
/// On part de son dossier. Mêmes garde-fous que pour les restes, et rien ne part sans avoir été montré.
/// </summary>
public sealed class RetraitDossier(InventaireProgrammes inventaire, RechercheRestes recherche,
    Func<IReadOnlyList<RaccourciWindows>> raccourcis, Func<IReadOnlyList<string>> enCours, Func<string, bool> protege)
{
    public static RetraitDossier Systeme(InventaireProgrammes inventaire) => new(inventaire, new RechercheRestes(inventaire, RechercheRestes.BasesSysteme()),
        () => RaccourcisWindows.Lister(CancellationToken.None),
        () => TableProcessus.Lire().Select(p => Processus.Chemin(p.Id)).OfType<string>().ToList(),
        dossier => SondeDossiers.Proteges().Concat(Exclusions.Lister()).Any(p => Chemins.EstDans(dossier, p) || Chemins.EstDans(p, dossier)));

    /// <param name="dossier">Le dossier du programme, ou un fichier qui s'y trouve.</param>
    public ExamenDossier Examiner(string dossier, CancellationToken jeton = default)
    {
        dossier = Path.TrimEndingDirectorySeparator(Path.GetFullPath(File.Exists(dossier) ? Path.GetDirectoryName(dossier)! : dossier));
        var nom = Path.GetFileName(dossier);
        ExamenDossier Non(string refus, ProgrammeInstalle? connu = null) => new(nom, connu, refus, [], []);

        if (!Directory.Exists(dossier))
            return Non("Ce dossier n'existe pas.");
        // WindowsApps : les applications du Store, que Windows compte et répare lui-même.
        if (!recherche.EstDossierSur(dossier) || Chemins.EstDans(AppContext.BaseDirectory, dossier) || dossier.Split(Path.DirectorySeparatorChar).Contains("WindowsApps", StringComparer.OrdinalIgnoreCase))
            return Non("Hygie ne touche pas à ce dossier : il appartient à Windows ou à Hygie, ou il contient tes dossiers personnels.");
        if (protege(dossier))
            return Non("Ce dossier, ou l'un de ceux qu'il contient, est protégé ou dans tes exclusions. Retire-le d'abord de là.");

        var programmes = inventaire.ListerTout();
        // Le dossier d'un programme de la liste, ou un de ses sous-dossiers : le désinstallateur d'abord.
        if (programmes.FirstOrDefault(p => p.DesinstallateurPresent && Dossiers(p).Any(d => Chemins.EstDans(dossier, d))) is { } connu)
            return Non($"C'est le dossier de « {connu.Nom} », qui a son propre désinstallateur. Passe par lui : il retire aussi ce qu'un dossier ne montre pas.", connu);
        if (programmes.FirstOrDefault(p => p.DesinstallateurPresent && Dossiers(p).Any(d => Chemins.EstDans(d, dossier))) is { } dedans)
            return Non($"« {dedans.Nom} » est installé dans ce dossier. Choisis un dossier plus précis.");

        var executables = ExplorateurFichiers.Fichiers(new DirectoryInfo(dossier), "*.exe", true, jeton).Take(500).ToList();
        if (executables.Count == 0)
            return Non("Aucun programme dans ce dossier. Pour de simples fichiers, l'Explorateur suffit.");
        if (enCours().Where(c => Chemins.EstDans(c, dossier)).Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 0 } ouverts)
            return Non($"Un programme de ce dossier est ouvert ({string.Join(", ", ouverts.Take(4))}). Ferme-le, puis recommence.");

        // Une entrée de la liste dont le désinstallateur a disparu : ses clés partent avec le dossier.
        var orpheline = programmes.FirstOrDefault(p => Dossiers(p).Any(d => Chemins.EstDans(d, dossier)));
        var programme = (orpheline ?? new ProgrammeInstalle(nom, Editeur(executables), null, null, null, null, "", PorteeInstallation.Utilisateur, "")) with { DossierInstallation = dossier };
        if (RechercheRestes.EstMicrosoft(programme))
            return Non("Ce programme est signé de Microsoft : Windows ou un autre programme peut s'en servir.");

        var trouves = recherche.Chercher(programme);
        // Le dossier n'est pas rendu s'il contient celui d'une autre entrée, même orpheline.
        if (trouves.FirstOrDefault(r => r.Type == TypeReste.Dossier && Chemins.Egaux(r.Chemin, dossier)) is not { } principal)
            return Non("Ce dossier contient d'autres programmes. Choisis un dossier plus précis.");
        var liens = raccourcis().Where(r => Path.IsPathFullyQualified(r.Cible) && Chemins.EstDans(r.Cible, dossier)).Select(r => new Reste(TypeReste.Raccourci, r.Fichier, 0, "Raccourci vers ce programme"));
        return new(programme.Nom, null, "", [principal with { Raison = "Dossier du programme" }, .. liens],
            trouves.Where(r => r != principal).Select(r => r with { Raison = $"{r.Raison}, à vérifier" }).ToList());
    }

    /// <summary>Là où Windows le dit installé, et là où se trouve son désinstallateur.</summary>
    private IEnumerable<string> Dossiers(ProgrammeInstalle p)
    {
        // Certains déclarent « Program Files » ou « Téléchargements » : tout leur appartiendrait.
        bool Propre(string d) => Path.IsPathFullyQualified(d) && Directory.Exists(d) && recherche.EstDossierSur(d);
        if (p.DossierInstallation is { Length: > 0 } declare && Propre(declare))
            yield return declare;
        var exe = InventaireProgrammes.Decouper(p.CommandeDesinstallation).Executable;
        if (Path.IsPathFullyQualified(exe) && Path.GetDirectoryName(exe) is { } dossier && Propre(dossier))
            yield return dossier;
    }

    private static string? Editeur(List<FileInfo> executables)
    {
        foreach (var f in executables.OrderByDescending(f => f.Length).Take(5))
            try
            {
                if (FileVersionInfo.GetVersionInfo(f.FullName).CompanyName?.Trim() is { Length: > 0 } editeur)
                    return editeur;
            }
            catch (IOException) { }
        return null;
    }
}
