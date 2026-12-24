using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Écritures dans le dossier de données. Il est dans le profil : n'importe quel programme de l'utilisateur y touche.
/// Hygie administrateur vérifie donc, fichier ouvert, qu'on ne la fait pas écrire ailleurs à sa place.
/// </summary>
public static class DossierDonnees
{
    private static readonly List<FileStream> Ancres = [];
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Tient un fichier ouvert dans chaque dossier de données : tant qu'il l'est, Windows refuse de renommer ces dossiers
    /// ou d'en faire des jonctions. À appeler à l'ouverture.
    /// </summary>
    /// <exception cref="IOException">Un de ces dossiers mène déjà ailleurs.</exception>
    public static void Ancrer(string racine)
    {
        foreach (var dossier in new[] { "", "journaux", "sauvegardes", "suivi", "supervision", @"supervision\reperes", "securite" }.Select(d => Path.Combine(racine, d)))
        {
            Directory.CreateDirectory(dossier);
            var ancre = Path.Combine(dossier, ".ancre");
            var flux = new FileStream(ancre, FileMode.OpenOrCreate, FileAccess.Read, FileShare.ReadWrite);
            if (!CheminReel.EstDirect(flux.SafeFileHandle, ancre))
            {
                flux.Dispose();
                throw new IOException($"{dossier} mène ailleurs (jonction ou lien). Par prudence, {Produit.Nom} n'y écrit pas en administrateur : remets un vrai dossier à cet endroit.");
            }
            Ancres.Add(flux);
        }
    }

    internal static void LeverAncres()
    {
        foreach (var ancre in Ancres)
            ancre.Dispose();
        Ancres.Clear();
    }

    public static void Ecrire(string fichier, string texte, Encoding? encodage = null) => Ecrire(fichier, Octets(texte, encodage ?? Utf8));

    public static void EcrireLignes(string fichier, IEnumerable<string> lignes) => Ecrire(fichier, string.Concat(lignes.Select(l => l + Environment.NewLine)));

    public static void Ajouter(string fichier, string texte)
    {
        using var flux = Ouvrir(fichier);
        flux.Seek(0, SeekOrigin.End);
        flux.Write(Utf8.GetBytes(texte));
    }

    internal static void Ecrire(string fichier, byte[] octets)
    {
        using var flux = Ouvrir(fichier);
        flux.SetLength(0);
        flux.Write(octets);
    }

    /// <summary>Ouvre en écriture, crée au besoin, et ne touche à rien avant d'avoir vérifié où l'on est.</summary>
    internal static FileStream Ouvrir(string fichier, FileShare partage = FileShare.Read)
    {
        var flux = new FileStream(fichier, FileMode.OpenOrCreate, FileAccess.Write, partage);
        if (!CheminReel.Exige || CheminReel.EstDirect(flux.SafeFileHandle, fichier) && IdentiteFichier.Lire(flux.SafeFileHandle) is { Noms: 1 })
            return flux;
        flux.Dispose();
        throw new IOException($"{fichier} mène ailleurs : Hygie n'y écrit pas.");
    }

    private static byte[] Octets(string texte, Encoding encodage) => [.. encodage.GetPreamble(), .. encodage.GetBytes(texte)];

    /// <summary>
    /// Écrit une sauvegarde et, en administrateur, pose son sceau : elle pourra être restaurée avec ces droits sans qu'un
    /// autre programme ait pu y glisser ce qu'il n'a pas le droit d'écrire.
    /// </summary>
    internal static void EcrireSauvegarde(string fichier, string texte)
    {
        var octets = Octets(texte, Encoding.Unicode);
        Ecrire(fichier, octets);
        Sceaux.Poser(fichier, octets);
    }
}

/// <summary>
/// Empreintes des sauvegardes écrites par Hygie administrateur, gardées là où seul un administrateur écrit. Une
/// sauvegarde modifiée depuis, ou fabriquée par un autre, ne porte pas de sceau.
/// </summary>
public static class Sceaux
{
    private const string Cle = @"SOFTWARE\Hygie\Sceaux";

    /// <summary>Remplacée dans les essais, qui n'ont pas droit à HKEY_LOCAL_MACHINE.</summary>
    internal static RegistryKey? Racine { get; set; }

    private static RegistryKey Machine => Racine ?? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    internal static void Poser(string fichier, byte[] contenu)
    {
        if (Racine is null && (!Privileges.EstAdministrateur() || Produit.DonneesDEssai))
            return;
        try
        {
            using var cle = Machine.CreateSubKey(Cle);
            cle.SetValue(Path.GetFileName(fichier), Empreinte(contenu));
        }
        // Sans sceau, la restauration demandera seulement confirmation.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Suivi.NoterErreur("sécurité", e); }
    }

    internal static bool Valide(string fichier, byte[] contenu)
    {
        using var cle = Machine.OpenSubKey(Cle);
        return cle?.GetValue(Path.GetFileName(fichier)) is string attendu && attendu == Empreinte(contenu);
    }

    /// <summary>Retire les sceaux des sauvegardes qui n'existent plus.</summary>
    public static void Ranger(string dossier)
    {
        using var cle = Machine.OpenSubKey(Cle, writable: true);
        foreach (var nom in cle?.GetValueNames() ?? [])
            if (!File.Exists(Path.Combine(dossier, nom)))
                cle!.DeleteValue(nom, throwOnMissingValue: false);
    }

    internal static void Oublier() => Machine.DeleteSubKeyTree(@"SOFTWARE\Hygie", throwOnMissingSubKey: false);

    internal static string Empreinte(byte[] contenu) => Convert.ToHexString(SHA256.HashData(contenu));
}
