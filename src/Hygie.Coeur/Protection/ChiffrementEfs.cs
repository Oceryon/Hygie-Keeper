using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Protection;

public sealed record BilanChiffrement(int Traites, IReadOnlyList<string> Laisses);

/// <summary>
/// Chiffrement EFS : Windows chiffre, Hygie ne fait que le demander. La clé appartient au compte Windows ;
/// la perdre, c'est perdre les fichiers. Rien n'est donc chiffré tant que le certificat en service n'a
/// pas été exporté, puis relu. Fichier par fichier, Windows garantit qu'une coupure n'abîme rien.
/// </summary>
public sealed class ChiffrementEfs(Action<string>? chiffrer = null, Action<string>? dechiffrer = null, Func<FileSystemInfo, bool>? estChiffre = null,
    Func<bool>? cleSauvegardee = null)
{
    private const string CleEnService = @"Software\Microsoft\Windows NT\CurrentVersion\EFS\CurrentKeys";
    private readonly Action<string> _chiffrer = chiffrer ?? File.Encrypt;
    private readonly Action<string> _dechiffrer = dechiffrer ?? File.Decrypt;
    private readonly Func<FileSystemInfo, bool> _estChiffre = estChiffre ?? (f => f.Attributes.HasFlag(FileAttributes.Encrypted));

    private readonly Func<bool> _cleSauvegardee = cleSauvegardee ?? (() =>
    {
        using var certificat = CertificatEnService();
        return EstExporte(certificat);
    });

    /// <summary>Faux sur FAT, exFAT et les partages sans EFS. L'édition Famille de Windows refuse au premier essai.</summary>
    public static bool Disponible(string chemin)
    {
        const uint GereLeChiffrement = 0x20000;
        return Path.GetPathRoot(Path.GetFullPath(chemin)) is { Length: > 0 } racine
            && GetVolumeInformation(racine, null, 0, IntPtr.Zero, IntPtr.Zero, out uint options, null, 0)
            && (options & GereLeChiffrement) != 0;
    }

    /// <summary>
    /// Certificat que Windows utilisera. S'il n'existe pas encore, chiffrer un fichier vide le fait créer,
    /// avant que la moindre donnée de l'utilisateur en dépende.
    /// </summary>
    public static X509Certificate2 CertificatEnService()
    {
        if (Chercher() is { } existant)
            return existant;
        using (var tenu = DossierTenu.Creer(Path.GetTempPath()))
        {
            var essai = Path.Combine(Path.GetTempPath(), $"hygie-efs-{Guid.NewGuid():N}.tmp");
            new FileStream(essai, FileMode.CreateNew).Dispose();
            try { File.Encrypt(essai); }
            finally { Nettoyage.ExplorateurFichiers.SupprimerFichier(essai); }
        }
        return Chercher() ?? throw new InvalidOperationException("Windows n'a pas créé de certificat de chiffrement.");

        static X509Certificate2? Chercher()
        {
            using var cle = Registry.CurrentUser.OpenSubKey(CleEnService);
            if (cle?.GetValue("CertificateHash") is not byte[] empreinte)
                return null;
            using var magasin = new X509Store(StoreName.My, StoreLocation.CurrentUser);
            magasin.Open(OpenFlags.ReadOnly);
            return magasin.Certificates.Find(X509FindType.FindByThumbprint, Convert.ToHexString(empreinte), validOnly: false).FirstOrDefault();
        }
    }

    public static bool EstExporte(X509Certificate2 certificat) =>
        Preferences.Lire().CertificatsExportes.Contains(certificat.Thumbprint, StringComparer.OrdinalIgnoreCase);

    /// <summary>Début du nom proposé pour la copie de la clé.</summary>
    public const string PrefixeCle = "cle-chiffrement-";

    /// <summary>Écrit certificat et clé privée, protégés par mot de passe, puis les relit : une sauvegarde illisible ne vaut rien.</summary>
    /// <param name="aChiffrer">Le dossier qui attend cette clé : la copie ne peut pas y aller, elle serait chiffrée avec lui.</param>
    public static void Exporter(X509Certificate2 certificat, string fichier, string motDePasse, string? aChiffrer = null)
    {
        if (aChiffrer is not null && Chemins.EstDans(Path.GetFullPath(fichier), Path.GetFullPath(aChiffrer)))
            throw new InvalidOperationException("Ce dossier va être chiffré : la copie de la clé y serait enfermée avec le reste. Choisis un autre endroit, de préférence une clé USB.");
        if (motDePasse.Length < 8)
            throw new ArgumentException("Le mot de passe doit faire au moins 8 caractères.");
        byte[] contenu;
        try { contenu = certificat.Export(X509ContentType.Pfx, motDePasse); }
        catch (CryptographicException e) { throw new InvalidOperationException($"La clé de ce certificat ne peut pas être exportée : {e.Message.Trim()}", e); }
        DossierDonnees.Ecrire(fichier, contenu);
        using var relu = X509CertificateLoader.LoadPkcs12(File.ReadAllBytes(fichier), motDePasse, X509KeyStorageFlags.EphemeralKeySet);
        if (!relu.HasPrivateKey || relu.Thumbprint != certificat.Thumbprint)
            throw new InvalidOperationException("La sauvegarde relue ne contient pas la clé : rien n'a été chiffré.");
        if (File.GetAttributes(fichier).HasFlag(FileAttributes.Encrypted))
        {
            File.Delete(fichier);
            throw new InvalidOperationException("Ce dossier est lui-même chiffré : la sauvegarde y serait prisonnière de la clé qu'elle contient. Choisis un autre endroit.");
        }
        Preferences.Modifier(p => p.CertificatsExportes.Add(certificat.Thumbprint));
    }

    /// <summary>Refuse tant que la clé en service n'a pas sa sauvegarde, même si l'interface a oublié de la demander.</summary>
    public BilanChiffrement Chiffrer(string dossier, CancellationToken jeton = default) =>
        _cleSauvegardee()
            ? Parcourir(dossier, true, jeton)
            : throw new InvalidOperationException("La clé de chiffrement n'a pas encore été sauvegardée : rien n'a été chiffré.");

    public BilanChiffrement Dechiffrer(string dossier, CancellationToken jeton = default) => Parcourir(dossier, false, jeton);

    private BilanChiffrement Parcourir(string racine, bool chiffrer, CancellationToken jeton)
    {
        int traites = 0;
        var laisses = new List<string>();
        var aVisiter = new Stack<DirectoryInfo>([new DirectoryInfo(racine)]);
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        while (aVisiter.TryPop(out var dossier))
        {
            jeton.ThrowIfCancellationRequested();
            // Le dossier d'abord : ce qui y sera créé ensuite naîtra chiffré.
            Traiter(dossier);
            try
            {
                foreach (var element in dossier.EnumerateFileSystemInfos("*", options))
                {
                    jeton.ThrowIfCancellationRequested();
                    if (element is DirectoryInfo sousDossier)
                        aVisiter.Push(sousDossier);
                    // La copie de la clé, déjà protégée par son mot de passe : chiffrée, elle ne servirait plus à rien.
                    else if (chiffrer && element.Name.StartsWith(PrefixeCle, StringComparison.OrdinalIgnoreCase) && element.Extension.Equals(".pfx", StringComparison.OrdinalIgnoreCase))
                        continue;
                    else if (Traiter(element))
                        traites++;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { laisses.Add(dossier.FullName); }
        }
        return new BilanChiffrement(traites, laisses);

        bool Traiter(FileSystemInfo element)
        {
            if (_estChiffre(element) == chiffrer)
                return false;
            // Échangé contre un lien depuis la liste : chiffrer un fichier de Windows avec la clé de l'utilisateur le perdrait.
            if (CheminReel.Exige && !CheminReel.EstDirect(element.FullName))
            {
                laisses.Add(element.FullName);
                return false;
            }
            try
            {
                (chiffrer ? _chiffrer : _dechiffrer)(element.FullName);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                laisses.Add(element.FullName);
                return false;
            }
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetVolumeInformationW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformation(string racine, char[]? nom, int tailleNom, IntPtr serie, IntPtr longueur,
        out uint options, char[]? systeme, int tailleSysteme);
}
