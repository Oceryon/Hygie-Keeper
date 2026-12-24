using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using Hygie.Coeur.Confidentialite;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Protection;

public sealed record DossierProtege(string Chemin, bool Masque, bool Verrouille, bool Chiffre = false);

/// <summary>Contenu de protection.json : l'empreinte du mot de passe, jamais le mot de passe.</summary>
public sealed record EtatProtection(string Sel, string Empreinte, int Iterations, List<DossierProtege> Dossiers);

/// <summary>
/// Mot de passe maître haché par PBKDF2-SHA256 (600 000 itérations, sel aléatoire), comparé en temps
/// constant.
/// </summary>
public static class MotDePasse
{
    public const int Iterations = 600_000;

    /// <summary>Au-delà, un fichier trafiqué ferait calculer Hygie pendant des heures.</summary>
    internal const int IterationsMaximales = 20_000_000;

    internal static bool EstLisible(string sel, string empreinte)
    {
        Span<byte> octets = stackalloc byte[64];
        return Convert.TryFromBase64String(sel, octets, out var n) && n >= 8 && Convert.TryFromBase64String(empreinte, octets, out n) && n == 32;
    }

    public static (string Sel, string Empreinte) Hacher(string motDePasse, int iterations = Iterations)
    {
        var sel = RandomNumberGenerator.GetBytes(16);
        return (Convert.ToBase64String(sel), Convert.ToBase64String(Deriver(motDePasse, sel, iterations)));
    }

    public static bool Verifier(string motDePasse, string sel, string empreinte, int iterations) =>
        CryptographicOperations.FixedTimeEquals(
            Deriver(motDePasse, Convert.FromBase64String(sel), iterations),
            Convert.FromBase64String(empreinte));

    private static byte[] Deriver(string motDePasse, byte[] sel, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(motDePasse, sel, iterations, HashAlgorithmName.SHA256, 32);
}

/// <summary>
/// Masquer : attributs Caché + Système, que l'Explorateur n'affiche pas par défaut.
/// Verrouiller : une règle NTFS « refuser » pour Tout le monde, héritée par tout le contenu. Le
/// propriétaire garde le droit de modifier les autorisations (règle implicite de Windows) : c'est ce qui
/// permet de déverrouiller, et c'est aussi la limite assumée. Un administrateur, ou toi depuis les
/// propriétés du dossier, peut lever le verrou ; ce n'est pas du chiffrement.
/// </summary>
public sealed class GestionnaireProtection(string fichierEtat, ChiffrementEfs? efs = null)
{
    private readonly ChiffrementEfs _efs = efs ?? new();

    private const FileSystemRights DroitsRefuses =
        FileSystemRights.ListDirectory | FileSystemRights.ReadData | FileSystemRights.Traverse | FileSystemRights.ExecuteFile
        | FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories | FileSystemRights.AppendData | FileSystemRights.WriteData
        | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.ReadExtendedAttributes | FileSystemRights.WriteExtendedAttributes | FileSystemRights.WriteAttributes;

    private static readonly SecurityIdentifier ToutLeMonde = new(WellKnownSidType.WorldSid, null);

    public static string FichierParDefaut { get; } = Path.Combine(Systeme.Produit.Donnees, "protection.json");

    private EtatProtection? _etat;
    private bool _ouvert;

    public bool EstConfigure => Charger() is not null;
    public bool EstOuvert => _ouvert;
    public IReadOnlyList<DossierProtege> Dossiers => Charger()?.Dossiers ?? [];

    /// <summary>Commande à donner en cas d'oubli du mot de passe : retire la règle posée par Hygie.</summary>
    public static string CommandeDeSecours(string chemin) => $"icacls \"{chemin}\" /remove:d *{ToutLeMonde.Value}";

    /// <summary>Copie tenue à jour avec protection.json : perdre la liste laisserait des dossiers verrouillés sans maître.</summary>
    private string Copie => fichierEtat + ".copie";

    /// <summary>Ce qu'il faut dire quand protection.json ne se lit plus ; nul d'ordinaire.</summary>
    public string? Avarie { get; private set; }

    private EtatProtection? Charger()
    {
        if (_etat is not null || !File.Exists(fichierEtat))
            return _etat;
        if (LireEtat(fichierEtat) is { } etat)
            return _etat = etat;
        if (LireEtat(Copie) is { } copie)
        {
            Avarie = "Le fichier des dossiers protégés était abîmé : Hygie a repris sa copie. Vérifie que la liste est complète.";
            return _etat = copie;
        }
        Avarie = "Le fichier des dossiers protégés est abîmé et sa copie aussi : Hygie ne sait plus lesquels l'étaient. "
            + $"Pour en rouvrir un, dans un terminal : {CommandeDeSecours("chemin du dossier")}. Choisir un nouveau mot de passe repart d'une liste vide.";
        return null;
    }

    private static EtatProtection? LireEtat(string fichier)
    {
        if (!File.Exists(fichier))
            return null;
        try { return JsonSerializer.Deserialize<EtatProtection>(File.ReadAllText(fichier)) is { Sel: not null, Empreinte: not null, Dossiers: not null, Iterations: > 0 and <= MotDePasse.IterationsMaximales } e
            && MotDePasse.EstLisible(e.Sel, e.Empreinte) && e.Dossiers.TrueForAll(d => d is { Chemin.Length: > 0 } && Path.IsPathFullyQualified(d.Chemin)) ? e : null; }
        catch (JsonException) { return null; }
    }

    private void Enregistrer()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(fichierEtat)!);
        if (Avarie is not null && File.Exists(fichierEtat))
            File.Move(fichierEtat, fichierEtat + ".abime", overwrite: true);
        var contenu = JsonSerializer.Serialize(_etat, new JsonSerializerOptions { WriteIndented = true });
        foreach (var fichier in new[] { fichierEtat, Copie })
        {
            Hygie.Coeur.Systeme.DossierDonnees.Ecrire(fichier + ".tmp", contenu);
            File.Move(fichier + ".tmp", fichier, overwrite: true);
        }
        Avarie = null;
    }

    public void DefinirMotDePasse(string motDePasse)
    {
        if (motDePasse.Length < 8)
            throw new ArgumentException("Le mot de passe doit faire au moins 8 caractères.");
        if (EstConfigure && !_ouvert)
            throw new InvalidOperationException("Ouvre d'abord la protection avec l'ancien mot de passe.");
        var (sel, empreinte) = MotDePasse.Hacher(motDePasse);
        _etat = new EtatProtection(sel, empreinte, MotDePasse.Iterations, Charger()?.Dossiers ?? []);
        Enregistrer();
        _ouvert = true;
    }

    public bool Ouvrir(string motDePasse)
    {
        var etat = Charger() ?? throw new InvalidOperationException("Aucun mot de passe défini.");
        _ouvert = MotDePasse.Verifier(motDePasse, etat.Sel, etat.Empreinte, etat.Iterations);
        return _ouvert;
    }

    public void Fermer() => _ouvert = false;

    private EtatProtection EtatOuvert()
    {
        if (!_ouvert)
            throw new InvalidOperationException("Protection fermée : mot de passe requis.");
        return Charger()!;
    }

    /// <summary>Fichiers que le dernier chiffrement ou déchiffrement a laissés tels quels (ouverts, refusés).</summary>
    public IReadOnlyList<string> Laisses { get; private set; } = [];

    public void Proteger(string chemin, bool masquer, bool verrouiller, bool chiffrer = false)
    {
        var etat = EtatOuvert();
        chemin = Path.TrimEndingDirectorySeparator(Path.GetFullPath(chemin));
        if (!Directory.Exists(chemin))
            throw new DirectoryNotFoundException(chemin);
        if (!Broyeur.EstAutorise(chemin) || EstSensible(chemin))
            throw new InvalidOperationException($"{chemin} : dossier système, dossier personnel racine ou dossier d'Hygie, protection refusée.");
        ExigerDirect(chemin);
        if (etat.Dossiers.Any(d => string.Equals(d.Chemin, chemin, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"{chemin} est déjà protégé.");

        // Noté avant d'agir : un dossier verrouillé que la liste ignore ne se rouvrirait plus d'ici.
        var dossier = new DossierProtege(chemin, masquer, verrouiller, chiffrer);
        etat.Dossiers.Add(dossier);
        try { Enregistrer(); }
        catch
        {
            etat.Dossiers.Remove(dossier);
            throw;
        }

        bool chiffre = false;
        try
        {
            // Avant le masquage : Windows refuse de chiffrer un dossier portant l'attribut Système.
            Laisses = chiffrer ? _efs.Chiffrer(chemin).Laisses : [];
            chiffre = chiffrer;
            if (masquer)
                Masquer(chemin, true);
            if (verrouiller)
                Verrouiller(chemin, true);
        }
        catch
        {
            // Si tout n'a pas pu être défait, le dossier reste dans la liste : « Retirer » y reviendra.
            if (Defaire(dossier, chiffre))
                Oublier(dossier);
            throw;
        }
    }

    private bool Defaire(DossierProtege dossier, bool chiffre)
    {
        try
        {
            if (dossier.Verrouille)
                Verrouiller(dossier.Chemin, false);
            if (dossier.Masque)
                Masquer(dossier.Chemin, false);
            return !chiffre || _efs.Dechiffrer(dossier.Chemin).Laisses.Count == 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException) { return false; }
    }

    private void Oublier(DossierProtege dossier)
    {
        Charger()!.Dossiers.RemoveAll(d => string.Equals(d.Chemin, dossier.Chemin, StringComparison.OrdinalIgnoreCase));
        Enregistrer();
    }

    /// <summary>Lève masquage et verrou le temps de travailler dedans ; le dossier reste dans la liste.</summary>
    public void Ouvrir(DossierProtege dossier) => Appliquer(dossier, false);

    /// <summary>Remet masquage et verrou tels qu'ils ont été choisis.</summary>
    public void Refermer(DossierProtege dossier) => Appliquer(dossier, true);

    public void Retirer(DossierProtege dossier)
    {
        EtatOuvert();
        if (!Directory.Exists(dossier.Chemin))
        {
            // Sur un lecteur débranché, le dossier garde son verrou : l'oublier maintenant empêcherait de le lever.
            if (Path.GetPathRoot(dossier.Chemin) is { } racine && !Directory.Exists(racine))
                throw new DirectoryNotFoundException($"Le lecteur {racine} n'est pas branché : rebranche-le pour lever la protection.");
            Laisses = [];
            Oublier(dossier);
            return;
        }
        Appliquer(dossier, false);
        Laisses = dossier.Chiffre ? _efs.Dechiffrer(dossier.Chemin).Laisses : [];
        if (Laisses.Count > 0)
            throw new IOException($"{Mots.Nombre(Laisses.Count, "élément encore chiffré, sans doute ouvert", "éléments encore chiffrés, sans doute ouverts")} : {Laisses[0]}. Le dossier est ouvert et reste dans la liste ; ferme les fichiers, puis recommence.");
        Oublier(dossier);
    }

    private void Appliquer(DossierProtege dossier, bool proteger)
    {
        EtatOuvert();
        if (!Directory.Exists(dossier.Chemin))
            throw new DirectoryNotFoundException(dossier.Chemin);
        // La liste est dans le profil : un programme a pu y ajouter un dossier de Windows.
        if (!Broyeur.EstAutorise(dossier.Chemin))
            throw new InvalidOperationException($"{dossier.Chemin} : Hygie ne change pas les droits de ce dossier.");
        ExigerDirect(dossier.Chemin);
        Laisses = [];
        Exception? refus = null;
        if (dossier.Chiffre && proteger)
        {
            // Un fichier déplacé (et non copié) dans le dossier pendant qu'il était ouvert n'est pas chiffré.
            try { Laisses = _efs.Chiffrer(dossier.Chemin).Laisses; }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException or CryptographicException)
            {
                // Le masquage et le verrou ne dépendent pas du chiffrement : ils sont remis quand même, puis le refus est dit.
                refus = e;
            }
        }
        // Ordre : le verrou d'abord levé (sinon on ne peut pas changer les attributs), en dernier posé.
        if (dossier.Verrouille && !proteger)
            Verrouiller(dossier.Chemin, false);
        if (dossier.Masque)
            Masquer(dossier.Chemin, proteger);
        if (dossier.Verrouille && proteger)
            Verrouiller(dossier.Chemin, true);
        if (refus is not null)
            throw new InvalidOperationException((dossier.Masque || dossier.Verrouille ? "Le dossier est refermé, mais ce qui y a été ajouté n'est pas chiffré : " : "")
                + refus.Message, refus);
    }

    /// <summary>Verrouiller un dossier échangé contre un lien vers C:\Windows rendrait le PC inutilisable.</summary>
    private static void ExigerDirect(string chemin)
    {
        if (CheminReel.Exige && !CheminReel.EstDirect(chemin))
            throw new InvalidOperationException($"{chemin} mène ailleurs (jonction ou lien) : Hygie n'en change pas les droits en administrateur.");
    }

    public static bool EstVerrouille(string chemin) =>
        new DirectoryInfo(chemin).GetAccessControl().GetAccessRules(true, false, typeof(SecurityIdentifier))
            .OfType<FileSystemAccessRule>()
            .Any(r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Equals(ToutLeMonde));

    internal static void Masquer(string chemin, bool masquer)
    {
        var info = new DirectoryInfo(chemin);
        const FileAttributes Invisible = FileAttributes.Hidden | FileAttributes.System;
        info.Attributes = masquer ? info.Attributes | Invisible : info.Attributes & ~Invisible;
    }

    internal static void Verrouiller(string chemin, bool verrouiller)
    {
        var info = new DirectoryInfo(chemin);
        var securite = info.GetAccessControl();
        if (!verrouiller)
        {
            // Le dossier redevient lisible, puis Windows retire les règles héritées de tout le contenu.
            securite.RemoveAccessRuleAll(new FileSystemAccessRule(ToutLeMonde, DroitsRefuses, AccessControlType.Deny));
            info.SetAccessControl(securite);
            return;
        }
        // En deux temps : d'abord le contenu seul (Windows doit encore pouvoir parcourir le dossier pour
        // propager la règle), puis le dossier lui-même, sans héritage, donc sans parcours.
        securite.AddAccessRule(new FileSystemAccessRule(ToutLeMonde, DroitsRefuses,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly, AccessControlType.Deny));
        info.SetAccessControl(securite);
        securite = info.GetAccessControl();
        securite.AddAccessRule(new FileSystemAccessRule(ToutLeMonde, DroitsRefuses, AccessControlType.Deny));
        info.SetAccessControl(securite);
    }

    private static bool EstSensible(string chemin)
    {
        var donnees = Path.GetDirectoryName(FichierParDefaut)!;
        return donnees.StartsWith(chemin + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || string.Equals(donnees, chemin, StringComparison.OrdinalIgnoreCase)
            || chemin.StartsWith(donnees + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
