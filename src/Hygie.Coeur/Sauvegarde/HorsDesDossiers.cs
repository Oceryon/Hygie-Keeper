using System.Runtime.InteropServices;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Coeur.Sauvegarde;

public enum GenreOublie { Jeu, Courriel, Autre }

/// <summary>Un dossier qui compte et que la sauvegarde ne prend pas, parce qu'un programme l'a rangé là où personne ne regarde.</summary>
/// <param name="Remarque">Ce qu'il faut savoir avant de le copier ; vide sans.</param>
public sealed record DossierOublie(GenreOublie Genre, string Nom, string Chemin, long Taille, DateTime Modifie, string Remarque = "")
{
    public string GenreTexte => Genre switch { GenreOublie.Jeu => "Jeu", GenreOublie.Courriel => "Courriels", _ => "Autre" };

    public string Detail => $"{GenreTexte}, {FormatTaille.Texte(Taille)}, modifié le {Modifie:dd/MM/yyyy}." + (Remarque.Length == 0 ? "" : $" {Remarque}");

    public override string ToString() => $"{Nom}, {FormatTaille.Texte(Taille)}";
}

/// <summary>Où Windows range les données des programmes. Injecté pour que les essais travaillent dans un dossier jetable.</summary>
/// <param name="Steam">Nul si Steam n'est pas installé.</param>
internal sealed record LieuxProgrammes(string Itinerant, string Local, string LocalBas, string Profil, string PartiesEnregistrees, string Programmes86, string? Steam)
{
    public static LieuxProgrammes Systeme()
    {
        var profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(profil, "AppData", "LocalLow"), profil, Connu(new("4C5C32FF-BB9D-43B0-B5B4-2D72E54EAAA4")) ?? Path.Combine(profil, "Saved Games"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), DeSteam());
    }

    private static string? DeSteam()
    {
        using var cle = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        return cle?.GetValue("SteamPath") is string { Length: > 0 } chemin && Path.IsPathFullyQualified(chemin) ? Path.GetFullPath(chemin) : null;
    }

    private static string? Connu(Guid dossier)
    {
        int code = SHGetKnownFolderPath(dossier, 0, IntPtr.Zero, out var chemin);
        try { return code == 0 ? Marshal.PtrToStringUni(chemin) : null; }
        finally { Marshal.FreeCoTaskMem(chemin); }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid dossier, uint options, IntPtr jeton, out IntPtr chemin);
}

/// <summary>
/// Les parties de jeux, les courriels d'un logiciel de messagerie et quelques autres choses qu'on ne retrouve pas : elles
/// vivent hors de Documents, donc hors d'une sauvegarde ordinaire. Hygie les cherche aux endroits connus et à ceux où les
/// moteurs de jeux les rangent d'habitude ; l'utilisateur choisit lesquelles ajouter.
/// </summary>
public static class HorsDesDossiers
{
    private const string AvecSecrets = "Les mots de passe que ce logiciel retient s'y trouvent aussi : préfère un disque chiffré.";
    private const string DejaEnLigne = "Steam en garde une bonne partie en ligne, mais pas pour tous les jeux.";

    private static IEnumerable<(GenreOublie Genre, string Nom, string? Chemin, string Remarque)> Endroits(LieuxProgrammes l) =>
    [
        (GenreOublie.Courriel, "Thunderbird", Path.Combine(l.Itinerant, "Thunderbird", "Profiles"), AvecSecrets),
        (GenreOublie.Courriel, "eM Client", Path.Combine(l.Itinerant, "eM Client"), AvecSecrets),
        (GenreOublie.Courriel, "Mailbird", Path.Combine(l.Local, "Mailbird", "Store"), AvecSecrets),
        (GenreOublie.Courriel, "Postbox", Path.Combine(l.Itinerant, "PostboxApp", "Profiles"), AvecSecrets),
        (GenreOublie.Courriel, "Windows Live Mail", Path.Combine(l.Local, "Microsoft", "Windows Live Mail"), ""),
        (GenreOublie.Courriel, "Signatures d'Outlook", Path.Combine(l.Itinerant, "Microsoft", "Signatures"), ""),
        (GenreOublie.Jeu, "Parties enregistrées", l.PartiesEnregistrees, "Le dossier que Windows réserve aux jeux : plusieurs s'y rangent."),
        (GenreOublie.Jeu, "Parties Steam", l.Steam is { } steam ? Path.Combine(steam, "userdata") : null, DejaEnLigne),
        (GenreOublie.Jeu, "Ubisoft Connect", Path.Combine(l.Programmes86, "Ubisoft", "Ubisoft Game Launcher", "savegames"), ""),
        (GenreOublie.Jeu, "Minecraft (Java)", Path.Combine(l.Itinerant, ".minecraft", "saves"), ""),
        (GenreOublie.Jeu, "Minecraft (Windows)", Path.Combine(l.Itinerant, "Minecraft Bedrock", "Users"), ""),
        (GenreOublie.Jeu, "Minecraft (Windows, avant 2025)", Path.Combine(l.Local, "Packages", "Microsoft.MinecraftUWP_8wekyb3d8bbwe", "LocalState", "games", "com.mojang", "minecraftWorlds"), ""),
        (GenreOublie.Jeu, "Stardew Valley", Path.Combine(l.Itinerant, "StardewValley", "Saves"), ""),
        (GenreOublie.Jeu, "Factorio", Path.Combine(l.Itinerant, "Factorio", "saves"), ""),
        (GenreOublie.Jeu, "Elden Ring", Path.Combine(l.Itinerant, "EldenRing"), ""),
        (GenreOublie.Jeu, "Elden Ring Nightreign", Path.Combine(l.Itinerant, "Nightreign"), ""),
        (GenreOublie.Jeu, "Dark Souls III", Path.Combine(l.Itinerant, "DarkSoulsIII"), ""),
        (GenreOublie.Jeu, "Sekiro", Path.Combine(l.Itinerant, "Sekiro"), ""),
        (GenreOublie.Jeu, "Balatro", Path.Combine(l.Itinerant, "Balatro"), ""),
        (GenreOublie.Jeu, "Cuphead", Path.Combine(l.Itinerant, "Cuphead"), ""),
        (GenreOublie.Jeu, "Undertale", Path.Combine(l.Local, "UNDERTALE"), ""),
        (GenreOublie.Jeu, "Baldur's Gate 3", Path.Combine(l.Local, "Larian Studios", "Baldur's Gate 3", "PlayerProfiles"), ""),
        (GenreOublie.Jeu, "Cities: Skylines", Path.Combine(l.Local, "Colossal Order", "Cities_Skylines", "Saves"), ""),
        (GenreOublie.Autre, "Pense-bêtes de Windows", Path.Combine(l.Local, "Packages", "Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe", "LocalState"), ""),
        (GenreOublie.Autre, "Sauvegardes d'iPhone ou d'iPad", Path.Combine(l.Itinerant, "Apple Computer", "MobileSync", "Backup"), "Souvent plusieurs dizaines de Go."),
        (GenreOublie.Autre, "Sauvegardes d'iPhone ou d'iPad (Microsoft Store)", Path.Combine(l.Profil, "Apple", "MobileSync", "Backup"), "Souvent plusieurs dizaines de Go."),
        (GenreOublie.Autre, "Anki", Path.Combine(l.Itinerant, "Anki2"), ""),
        (GenreOublie.Autre, "Zotero", Path.Combine(l.Profil, "Zotero"), ""),
        (GenreOublie.Autre, "Joplin", Path.Combine(l.Profil, ".config", "joplin-desktop"), ""),
    ];

    /// <param name="copies">Les dossiers que la sauvegarde prend déjà.</param>
    public static IReadOnlyList<DossierOublie> Chercher(IReadOnlyCollection<string> copies, CancellationToken jeton) => Chercher(LieuxProgrammes.Systeme(), copies, jeton);

    internal static IReadOnlyList<DossierOublie> Chercher(LieuxProgrammes lieux, IReadOnlyCollection<string> copies, CancellationToken jeton)
    {
        var trouves = new List<DossierOublie>();
        foreach (var (genre, nom, chemin, remarque) in Endroits(lieux).Append(Outlook(lieux.Local)).Concat(DUnreal(lieux.Local, jeton)).Concat(DUnity(lieux.LocalBas, jeton)))
        {
            jeton.ThrowIfCancellationRequested();
            // Un dossier déjà proposé, ou déjà copié avec un autre, ne se propose pas une seconde fois.
            if (chemin is null || !Directory.Exists(chemin) || copies.Any(c => Chemins.EstDans(chemin, c)) || trouves.Any(t => Chemins.EstDans(chemin, t.Chemin)))
                continue;
            if (Peser(chemin, jeton) is var (taille, modifie))
                trouves.Add(new(genre, nom, chemin, taille, modifie, remarque));
        }
        return trouves.OrderBy(t => t.Genre switch { GenreOublie.Courriel => 0, GenreOublie.Jeu => 1, _ => 2 }).ThenBy(t => t.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Les fichiers « .ost » se refont tout seuls depuis le serveur ; un « .pst » n'existe que là.</summary>
    private static (GenreOublie, string, string?, string) Outlook(string local)
    {
        var dossier = Path.Combine(local, "Microsoft", "Outlook");
        return (GenreOublie.Courriel, "Archives d'Outlook (.pst)", Fichiers(dossier).Any(f => f.Extension.Equals(".pst", StringComparison.OrdinalIgnoreCase)) ? dossier : null, "Ferme Outlook pendant la copie : il garde ces fichiers pour lui.");
    }

    /// <summary>Le moteur Unreal range ses parties dans « Jeu\Saved\SaveGames ».</summary>
    private static IEnumerable<(GenreOublie, string, string?, string)> DUnreal(string local, CancellationToken jeton)
    {
        foreach (var jeu in Dossiers(local))
        {
            jeton.ThrowIfCancellationRequested();
            var parties = Path.Combine(jeu.FullName, "Saved", "SaveGames");
            if (Directory.Exists(parties))
                yield return (GenreOublie.Jeu, jeu.Name, parties, "");
        }
    }

    private static readonly string[] PasDesJeux = ["Adobe", "Apple", "Google", "Intel", "Microsoft", "Mozilla", "Oracle", "Sun", "Unity", "Temp"];

    /// <summary>Le moteur Unity laisse chaque jeu écrire dans « Studio\Jeu », sans rien imposer : le nom des fichiers fait la différence.</summary>
    private static IEnumerable<(GenreOublie, string, string?, string)> DUnity(string localBas, CancellationToken jeton)
    {
        foreach (var jeu in Dossiers(localBas).Where(s => !PasDesJeux.Contains(s.Name, StringComparer.OrdinalIgnoreCase)).SelectMany(s => Dossiers(s.FullName)))
        {
            jeton.ThrowIfCancellationRequested();
            if (Dossiers(jeu.FullName).Prepend(jeu).Any(d => d.Name.StartsWith("Save", StringComparison.OrdinalIgnoreCase) && Fichiers(d.FullName).Any() || Fichiers(d.FullName).Any(EstUnePartie)))
                yield return (GenreOublie.Jeu, jeu.Name, jeu.FullName, "");
        }
    }

    internal static bool EstUnePartie(FileInfo f) => f.Extension.ToLowerInvariant() is ".sav" or ".save" or ".es3" or ".savegame"
        || f.Extension.ToLowerInvariant() is ".dat" or ".json" or ".bin" or ".xml" && Path.GetFileNameWithoutExtension(f.Name).Contains("save", StringComparison.OrdinalIgnoreCase);

    private static readonly EnumerationOptions Prudent = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    private static IEnumerable<DirectoryInfo> Dossiers(string dossier) => Lire(dossier, d => d.EnumerateDirectories("*", Prudent));

    private static IEnumerable<FileInfo> Fichiers(string dossier) => Lire(dossier, d => d.EnumerateFiles("*", Prudent));

    private static List<T> Lire<T>(string dossier, Func<DirectoryInfo, IEnumerable<T>> lire)
    {
        try { return Directory.Exists(dossier) ? lire(new(dossier)).ToList() : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Nul s'il ne contient aucun fichier : un jeu désinstallé laisse souvent son dossier vide.</summary>
    private static (long Taille, DateTime Modifie)? Peser(string dossier, CancellationToken jeton)
    {
        long taille = 0;
        var modifie = DateTime.MinValue;
        foreach (var f in ExplorateurFichiers.Fichiers(new DirectoryInfo(dossier), "*", true, jeton))
            try
            {
                if (f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    continue;
                taille += f.Length;
                if (f.LastWriteTime > modifie)
                    modifie = f.LastWriteTime;
            }
            catch (IOException) { }
        return taille == 0 ? null : (taille, modifie);
    }
}
