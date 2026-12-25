using System.Security.AccessControl;
using System.Security.Principal;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Coeur.Espace;

/// <param name="Origine">Sa place sur un Windows neuf.</param>
public sealed record DossierPersonnel(string Nom, Guid Identifiant, string Chemin, string Origine)
{
    public bool EstDeplace => !Chemins.Egaux(Chemin, Origine);
}

public sealed record BilanDeplacement(string Ancien, string Nouveau, int Fichiers, long Taille);

/// <summary>
/// Documents ou Images, posés sur un autre disque du PC. Hygie copie, relit chaque fichier, vérifie que l'original n'a pas
/// changé entre-temps, et seulement alors dit à Windows où il est : les logiciels suivent. Rien n'est effacé, l'ancien
/// exemplaire ne part à la Corbeille que si tu le dis.
/// </summary>
public static class DossiersDeplaces
{

    private static readonly (string Nom, Guid Identifiant)[] Connus =
    [
        ("Documents", DossiersConnus.Documents), ("Images", DossiersConnus.Images), ("Vidéos", DossiersConnus.Videos),
        ("Musique", DossiersConnus.Musique), ("Téléchargements", DossiersConnus.Telechargements),
    ];

    internal static Func<Guid, string?> Lieu { get; set; } = DossiersConnus.Lire;
    internal static Func<Guid, string?> LieuDOrigine { get; set; } = DossiersConnus.Origine;
    internal static Action<Guid, string> Definir { get; set; } = DossiersConnus.Definir;
    internal static Func<IReadOnlyList<string>> EnNuage { get; set; } = DossiersOneDrive;

    public static IReadOnlyList<DossierPersonnel> Lister() => Connus.Select(c => Lieu(c.Identifiant) is { } ici && LieuDOrigine(c.Identifiant) is { } origine ? new DossierPersonnel(c.Nom, c.Identifiant, ici, origine) : null)
        .OfType<DossierPersonnel>().Where(d => Directory.Exists(d.Chemin)).ToList();

    /// <summary>
    /// Les disques qui restent toujours dans le PC. Sur un disque externe, débranché un matin, Windows ne trouverait plus
    /// Documents ; sur une clé en FAT, les droits et les fichiers chiffrés se perdraient.
    /// </summary>
    public static IReadOnlyList<Lecteur> Disques(IEnumerable<Lecteur> lecteurs) => lecteurs.Where(l => !l.Externe && !l.EstReseau && Format(l.Racine) is "NTFS" or "ReFS").ToList();

    internal static Func<string, string> Format { get; set; } = racine =>
    {
        try { return new DriveInfo(racine).DriveFormat; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return ""; }
    };

    /// <summary>Pourquoi ce dossier reste où il est ; nul s'il peut partir.</summary>
    public static string? Refus(DossierPersonnel d)
    {
        if (d.Chemin.StartsWith(@"\\", StringComparison.Ordinal))
            return "Il est sur le réseau : l'entreprise qui gère ce PC en a décidé ainsi.";
        if (EnNuage().Any(n => Chemins.EstDans(d.Chemin, n)))
            return "OneDrive s'en occupe déjà. Arrête d'abord sa sauvegarde dans les réglages de OneDrive, sinon il le remettrait à sa place.";
        // Un autre dossier de Windows rangé dedans partirait sans que Windows le sache.
        return Connus.Append(("le Bureau", DossiersConnus.Bureau)).FirstOrDefault(c => c.Item2 != d.Identifiant && Lieu(c.Item2) is { } autre && Chemins.EstDans(autre, d.Chemin)) is { Item1: { } nom }
            ? $"« {nom} » est rangé dedans, ou au même endroit : déplace-le d'abord." : null;
    }

    /// <summary>La sauvegarde qui va déjà sur ce disque : le dossier et sa copie tomberaient en panne ensemble.</summary>
    public static bool AvecSaSauvegarde(DossierPersonnel d, Lecteur disque, IEnumerable<ReglageSauvegarde> sauvegardes, IReadOnlyList<Lecteur> lecteurs) => sauvegardes.Where(s => s.EstChoisie && s.Dossiers.Any(x => Chemins.EstDans(d.Chemin, x) || Chemins.EstDans(x, d.Chemin)))
        .Any(s => string.Equals(s.Volume, disque.Volume, StringComparison.OrdinalIgnoreCase)
            || disque.Disque is { } numero && lecteurs.Any(l => l.Disque == numero && string.Equals(l.Volume, s.Volume, StringComparison.OrdinalIgnoreCase)));

    /// <exception cref="IOException">Rien n'a changé pour Windows, et la copie commencée est retirée.</exception>
    public static BilanDeplacement Deplacer(DossierPersonnel d, Lecteur disque, IProgress<double>? avance, CancellationToken jeton)
    {
        Exiger(d);
        if (string.Equals(Volumes.Identifiant(d.Chemin), disque.Volume, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Ce dossier est déjà sur ce disque.");
        return Installer(d, disque.Racine, Path.GetFileName(d.Origine), disque.Libre, avance, jeton);
    }

    /// <summary>Le ramène là où Windows le met d'origine.</summary>
    public static BilanDeplacement Ramener(DossierPersonnel d, IProgress<double>? avance, CancellationToken jeton)
    {
        Exiger(d);
        if (!d.EstDeplace)
            throw new IOException("Ce dossier est déjà à sa place d'origine.");
        if (Directory.Exists(d.Origine))
        {
            // L'ancien exemplaire, encore là et toujours pareil : il suffit de le redire à Windows.
            if (!Pareils(d.Chemin, d.Origine, jeton))
                throw new IOException($"{d.Origine} existe encore, et n'est pas pareil. Regarde ce qu'il contient, renomme-le, puis recommence.");
            Definir(d.Identifiant, d.Origine);
            Suivre(d.Chemin, d.Origine);
            return new(d.Chemin, d.Origine, 0, 0);
        }
        return Installer(d, Path.GetDirectoryName(d.Origine)!, Path.GetFileName(d.Origine), new DriveInfo(Path.GetPathRoot(d.Origine)!).AvailableFreeSpace, avance, jeton);
    }

    private static void Exiger(DossierPersonnel d)
    {
        if (Refus(d) is { } refus)
            throw new IOException(refus);
        if (!Chemins.Egaux(Lieu(d.Identifiant) ?? "", d.Chemin) || !Directory.Exists(d.Chemin))
            throw new IOException("Ce dossier a changé de place depuis : actualise la page.");
    }

    private static BilanDeplacement Installer(DossierPersonnel d, string parent, string nom, long libre, IProgress<double>? avance, CancellationToken jeton)
    {
        var (fichiers, taille, endroit) = MisDeCote.Transporter(d.Chemin, parent, nom, libre, avance, jeton, Fermes());
        try { Definir(d.Identifiant, endroit); }
        catch (IOException)
        {
            if (!Chemins.Egaux(Lieu(d.Identifiant) ?? "", endroit))
                ExplorateurFichiers.SupprimerDossier(endroit);
            throw;
        }
        Suivre(d.Chemin, endroit);
        Suivi.Noter("dossiers déplacés", $"{d.Nom} : {fichiers} fichiers, {taille} octets");
        return new(d.Chemin, endroit, fichiers, taille);
    }

    /// <summary>
    /// À la racine d'un disque, tous les comptes du PC liraient ce qu'on y pose ; dans C:\Users, non. Posés à la création même :
    /// il n'y a pas d'instant où le dossier serait ouvert, ni où ces droits iraient à un autre dossier mis à sa place.
    /// </summary>
    private static DirectorySecurity Fermes()
    {
        var droits = new DirectorySecurity();
        droits.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        using var moi = WindowsIdentity.GetCurrent();
        foreach (var compte in new[] { moi.User!, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
            droits.AddAccessRule(new(compte, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        return droits;
    }

    /// <summary>Hygie suit aussi : ses dossiers protégés, et la sauvegarde, qui sinon ne copierait plus rien de ce dossier.</summary>
    private static void Suivre(string ancien, string nouveau)
    {
        Chemins.Relire();
        Preferences.Modifier(p =>
        {
            foreach (var s in p.Sauvegardes.Where(s => s.Dossiers.Any(x => Chemins.EstDans(ancien, x) || Chemins.EstDans(x, ancien))))
                s.Dossiers = s.Dossiers.Select(x => Chemins.Egaux(x, ancien) ? nouveau : Chemins.EstDans(x, ancien) ? Path.Combine(nouveau, Path.GetRelativePath(ancien, x)) : x)
                    // Tout le profil était sauvegardé : le dossier en est sorti, il se nomme désormais.
                    .Concat(s.Dossiers.Any(x => Chemins.EstDans(ancien, x) && !Chemins.Egaux(x, ancien) && !Chemins.EstDans(nouveau, x)) ? [nouveau] : [])
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            // Revenu dans un dossier déjà sauvegardé en entier, il y serait compté deux fois.
            foreach (var s in p.Sauvegardes)
                s.Dossiers.RemoveAll(x => Chemins.Egaux(x, nouveau) && s.Dossiers.Any(y => !Chemins.Egaux(x, y) && Chemins.EstDans(x, y)));
        });
    }

    /// <summary>Vrai si l'ancien exemplaire ne contient rien que le nouveau n'ait pas : il peut partir à la Corbeille.</summary>
    public static bool Pareils(string nouveau, string ancien, CancellationToken jeton)
    {
        try
        {
            var (ici, la) = (Mesurer(nouveau, jeton), Mesurer(ancien, jeton));
            return ici.Count == la.Count && ici.All(f => la.TryGetValue(f.Key, out var autre) && autre.Taille == f.Value.Taille && (autre.Date - f.Value.Date).Duration() <= CopieSauvegarde.Ecart);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static Dictionary<string, (long Taille, DateTime Date)> Mesurer(string dossier, CancellationToken jeton) => MisDeCote.Inventorier(dossier, jeton, deWindows: true).Fichiers
        .ToDictionary(f => Path.GetRelativePath(dossier, f.FullName), f => (f.Length, f.LastWriteTimeUtc), StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyList<string> DossiersOneDrive()
    {
        var tous = new List<string?> { Environment.GetEnvironmentVariable("OneDrive"), Environment.GetEnvironmentVariable("OneDriveConsumer"), Environment.GetEnvironmentVariable("OneDriveCommercial") };
        using var comptes = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts");
        foreach (var nom in comptes?.GetSubKeyNames() ?? [])
        {
            using var compte = comptes!.OpenSubKey(nom);
            tous.Add(compte?.GetValue("UserFolder") as string);
        }
        return tous.Where(d => d is { Length: > 0 } && Path.IsPathFullyQualified(d)).Select(d => d!).ToList();
    }
}
