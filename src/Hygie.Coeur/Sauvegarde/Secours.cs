using System.Text;
using System.Xml;
using System.Xml.Linq;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <summary>Les outils que Windows ouvre de lui-même après trois démarrages ratés.</summary>
public enum EtatReparation { EnPlace, Eteinte, Inconnue }

/// <param name="Nom">« E: ESD-USB ».</param>
/// <param name="Faite">Date de ce qu'elle démarre.</param>
public sealed record CleQuiDemarre(string Racine, string Nom, DateTime Faite);

/// <summary>Ce que la fiche dit de ce PC. La clé de récupération n'y entre pas : on la trouverait posée à côté de ce qu'elle ouvre.</summary>
public sealed record EtatDuPc(string Machine, string Modele, (string Nom, string Lien)? Fabricant, EtatReparation Reparation, DateTime? CleVue,
    IReadOnlyList<DisqueChiffre> Disques, IReadOnlyDictionary<string, CleNotee> Cles, IReadOnlyList<ReglageSauvegarde> Sauvegardes);

public sealed record PartieDeFiche(string Titre, IReadOnlyList<string> Lignes);

/// <summary>
/// Le jour où Windows ne démarre plus, Hygie ne s'ouvre pas non plus. Ce qui sert ce jour-là se prépare donc avant : la
/// réparation de Windows en état, une clé USB qui démarre, et une page de papier qui dit quoi faire et où tout se trouve.
/// </summary>
public static class Secours
{
    public const string Page = "Sauvegarde › Secours";

    /// <summary>L'adresse courte que Microsoft montre sur l'écran bleu : elle se tape sur un téléphone.</summary>
    internal const string AdresseCles = "aka.ms/myrecoverykey";

    /// <summary>Une clé plus vieille répare encore, mais remet un Windows ancien, ou se fait refuser par un BIOS mis à jour.</summary>
    public static readonly TimeSpan Peremption = TimeSpan.FromDays(365);

    private const string Blanc = "______________________________";

    /// <summary>Touche du menu de démarrage, touche du BIOS.</summary>
    private static readonly Dictionary<string, (string Menu, string Bios)> Touches = new()
    {
        ["Dell"] = ("F12", "F2"), ["HP"] = ("Échap puis F9", "Échap puis F10"), ["Lenovo"] = ("F12", "F1 ou F2"), ["Acer"] = ("F12", "F2"), ["MSI"] = ("F11", "Suppr"),
        ["Asus"] = ("F8 ou Échap", "F2 ou Suppr"), ["Gigabyte"] = ("F12", "Suppr"), ["ASRock"] = ("F11", "F2 ou Suppr"),
    };

    // --- Où en est ce PC ---

    /// <summary>Le fichier où Windows note sa réparation : reagentc dit la même chose, mais à un administrateur seulement.</summary>
    public static EtatReparation LireReparation(string? fichier = null)
    {
        fichier ??= Path.Combine(Environment.SystemDirectory, "Recovery", "ReAgent.xml");
        try
        {
            if (new FileInfo(fichier) is not { Exists: true, Length: < 1 << 20 })
                return EtatReparation.Inconnue;
            using var flux = File.OpenRead(fichier);
            using var lecteur = XmlReader.Create(flux, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return Lire(XDocument.Load(lecteur));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException) { return EtatReparation.Inconnue; }
    }

    private static EtatReparation Lire(XDocument document) => document.Root?.Element("InstallState")?.Attribute("state")?.Value switch
    {
        "1" => EtatReparation.EnPlace,
        "0" => EtatReparation.Eteinte,
        _ => EtatReparation.Inconnue,
    };

    /// <summary>Les clés USB branchées sur lesquelles un PC démarre pour réparer Windows ou le remettre.</summary>
    public static IReadOnlyList<CleQuiDemarre> ClesBranchees() => DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable).Select(d => LireCle(d.Name, () => d.VolumeLabel)).OfType<CleQuiDemarre>().ToList();

    internal static CleQuiDemarre? LireCle(string racine, Func<string> nom)
    {
        try
        {
            var windows = new FileInfo(Path.Combine(racine, "sources", "boot.wim"));
            return windows.Exists && new[] { "bootx64.efi", "bootaa64.efi" }.Any(f => File.Exists(Path.Combine(racine, "EFI", "Boot", f)))
                ? new(racine, $"{racine[..Math.Min(2, racine.Length)]} {nom()}".TrimEnd(), windows.LastWriteTime) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Rallume la réparation par l'outil de Windows. Nul si c'est fait, sinon ce qu'il a répondu.</summary>
    public static async Task<string?> RallumerAsync(CancellationToken jeton)
    {
        var (code, sortie) = await OutilsWindows.ExecuterAsync("reagentc.exe", "/enable", TimeSpan.FromMinutes(2), jeton);
        return code == 0 ? null : sortie.Trim() is { Length: > 0 } s ? s : $"reagentc a refusé (code {code}).";
    }

    /// <summary>Rien si tout va bien ou si Windows n'en dit rien : une clé qu'on n'a pas n'est pas une panne.</summary>
    public static IReadOnlyList<PointVerifie> Points(EtatReparation reparation) => reparation != EtatReparation.Eteinte ? []
        : [new("Réparation de Windows", "Elle est éteinte : après trois démarrages ratés, Windows n'ouvrirait pas ses outils. Elle se rallume d'un clic.", Niveau.Alerte, Page)];

    // --- La fiche ---

    public static IReadOnlyList<PartieDeFiche> Fiche(EtatDuPc pc, DateTime maintenant)
    {
        var (menu, bios) = pc.Fabricant is { } f && Touches.TryGetValue(f.Nom, out var t) ? t : ("F12, F11, F9, F8 ou Échap selon la marque", "Suppr ou F2 selon la marque");
        return
        [
            new("1. D'abord, le plus simple",
            [
                "Débranche tout sauf l'écran, le clavier et la souris, puis rallume : une clé ou un disque oublié suffit parfois.",
                "Ni lumière ni ventilateur ? Ce n'est pas Windows : regarde la prise, le câble, le bouton derrière le PC.",
            ]),
            new("2. La réparation de Windows",
            [
                .. pc.Reparation == EtatReparation.Eteinte ? new[] { "Elle était éteinte sur ce PC le jour de cette fiche : passe à la clé USB." } : [],
                "Allume le PC. Dès que le logo paraît, tiens le bouton dix secondes : il s'éteint. Fais-le trois fois, Windows ouvre alors ses outils.",
                "Dépannage, Options avancées, puis dans cet ordre : réparation du démarrage, désinstaller des mises à jour, restauration du système.",
                "« Réinitialiser ce PC » vient en dernier, une fois tes fichiers à l'abri.",
            ]),
            new("3. La clé USB de secours",
            [
                pc.CleVue is { } vue ? $"Hygie en a vu une le {vue:dd/MM/yyyy}. Rangée ici : {Blanc}" : $"Pas encore faite le jour de cette fiche. Rangée ici : {Blanc}",
                $"Branche-la, allume le PC en tapotant {menu} : un menu demande sur quoi démarrer. Choisis la clé, puis « Réparer l'ordinateur ».",
                $"Le BIOS s'ouvre avec {bios}. Sans clé, un autre PC en fait une : cherche « outil de création de support Windows » chez Microsoft.",
            ]),
            new("4. La clé de récupération du disque", LignesDesCles(pc)),
            new("5. Tes fichiers", LignesDesFichiers(pc)),
            new("6. Qui appeler", [$"Quelqu'un qui s'y connaît : {Blanc}", .. pc.Fabricant is { } marque ? new[] { $"{marque.Nom} : {marque.Lien.Replace("https://", "", StringComparison.Ordinal)}" } : []]),
        ];
    }

    private static IReadOnlyList<string> LignesDesCles(EtatDuPc pc)
    {
        var lignes = new List<string>();
        foreach (var d in pc.Disques.Where(d => d.EstWindows || pc.Sauvegardes.Any(s => s.Volume.Equals(d.Volume, StringComparison.OrdinalIgnoreCase))))
        {
            if (d.Etat == EtatChiffrement.PasChiffre)
            {
                if (d.EstWindows)
                    lignes.Add($"{d.Lettre} n'est pas chiffré : Windows ne demandera rien.");
                continue;
            }
            var notee = pc.Cles.GetValueOrDefault(d.Volume);
            var identifiant = notee?.Identifiant ?? d.Cles.FirstOrDefault();
            lignes.Add(identifiant is null ? $"Windows peut demander les 48 chiffres du disque {d.Lettre}" : $"Windows peut demander les 48 chiffres du disque {d.Lettre} (identifiant {CleDeSecours.Court(identifiant)})");
            lignes.Add(notee is null ? $"Personne n'a dit à Hygie où est cette clé. Rangée ici : {Blanc}" : $"Mise à l'abri le {notee.Date:dd/MM/yyyy}. Rangée ici : {Blanc}");
        }
        if (lignes.Any(l => l.Contains("48 chiffres", StringComparison.Ordinal)))
            lignes.Add($"Elle est peut-être aussi dans ton compte Microsoft : {AdresseCles}, depuis un téléphone. N'écris pas les chiffres sur cette page.");
        return lignes.Count > 0 ? lignes : ["Windows n'a pas dit si le disque est chiffré."];
    }

    private static IReadOnlyList<string> LignesDesFichiers(EtatDuPc pc)
    {
        if (pc.Sauvegardes.Count == 0)
            return ["Aucune sauvegarde réglée dans Hygie le jour de cette fiche.", "Avant de réinitialiser quoi que ce soit, fais lire le disque de ce PC par un autre : tes fichiers y sont sans doute encore."];
        return
        [
            .. pc.Sauvegardes.Select(s => $"Copiés sur {(s.Description.Length > 0 ? s.Description : "un disque de sauvegarde")}"
                + (s.Derniere is { } d ? $", la dernière fois le {d:dd/MM/yyyy}." : ", rien encore le jour de cette fiche.")),
            "Ce sont des dossiers ordinaires : ils s'ouvrent sur n'importe quel PC, sans Hygie. Garde ce disque débranché tant que le PC n'est pas réparé.",
        ];
    }

    public static string Titre => "Si Windows ne démarre plus";
    public static string SousTitre(EtatDuPc pc, DateTime maintenant) => string.Join(", ", new[] { $"PC {pc.Machine}", pc.Modele, $"fiche du {maintenant:dd/MM/yyyy}" }.Where(x => x.Length > 0));

    /// <summary>La même, pour un téléphone ou une clé USB.</summary>
    public static string Texte(EtatDuPc pc, DateTime maintenant)
    {
        var texte = new StringBuilder().AppendLine(Langue.T(Titre)).AppendLine(Langue.T(SousTitre(pc, maintenant)));
        foreach (var partie in Fiche(pc, maintenant))
        {
            texte.AppendLine().AppendLine(Langue.T(partie.Titre));
            foreach (var ligne in partie.Lignes)
                texte.Append("  - ").AppendLine(Langue.T(ligne));
        }
        return texte.ToString();
    }

    public static EtatDuPc Lire()
    {
        var p = Preferences.Lire();
        var carte = Securite.Bios.Lire(Microsoft.Win32.Registry.LocalMachine);
        return new(Environment.MachineName, Securite.Bios.Modele(carte), Securite.Bios.Assistance(carte), LireReparation(), p.CleDeDemarrage, CleDeSecours.Lire(), p.ClesDeSecours, p.Sauvegardes.ToList());
    }
}
