using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32.SafeHandles;

namespace Hygie.Coeur.Securite;

public enum EtatSignature
{
    /// <summary>Fichier absent ou réservé : on n'en dit rien.</summary>
    Inconnue,
    Valide,
    Absente,
    /// <summary>Signé, mais par quelqu'un que Windows ne reconnaît pas, ou ne reconnaît plus.</summary>
    Refusee,
    /// <summary>Le fichier a changé depuis sa signature.</summary>
    Rompue,
}

/// <param name="Signataire">Nom porté par le certificat ; vide sans signature.</param>
public sealed record Signature(EtatSignature Etat, string Signataire = "")
{
    public bool EstMicrosoft => Etat == EtatSignature.Valide && Signataire.StartsWith("Microsoft ", StringComparison.Ordinal);

    /// <summary>De quoi finir une phrase du journal ; vide si on n'en sait rien.</summary>
    public string Phrase => Etat switch
    {
        EtatSignature.Valide => $"Signé par {Signataire}.",
        EtatSignature.Absente => "Sans signature : rien ne dit qui l'a fait.",
        EtatSignature.Refusee => Signataire.Length == 0 ? "Windows ne reconnaît pas sa signature." : $"Signé par {Signataire}, que Windows ne reconnaît pas.",
        EtatSignature.Rompue => "Modifié après sa signature.",
        _ => "",
    };
}

/// <summary>
/// Qui a signé un programme, d'après Windows : la signature portée par le fichier, ou celle d'un catalogue pour les
/// fichiers de Windows et les pilotes. Ne demande rien au réseau.
/// </summary>
public static class Signatures
{
    public static Signature Lire(string fichier)
    {
        try
        {
            using var flux = File.OpenHandle(fichier, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Lire(fichier, flux);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new(EtatSignature.Inconnue);
        }
    }

    private static readonly ConcurrentDictionary<string, (long Taille, DateTime Ecrit, long Lue, Signature Signature)> Lues = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// La même, retenue une demi-heure tant que le fichier ne bouge pas : sous un antivirus d'entreprise, ouvrir des
    /// centaines de programmes prend vingt secondes, à chaque visite de la page (relevé le 24/12/2026).
    /// </summary>
    internal static Signature LireRecente(string fichier)
    {
        try
        {
            var f = new FileInfo(fichier);
            if (!f.Exists)
                return new(EtatSignature.Inconnue);
            if (Lues.TryGetValue(fichier, out var lue) && lue.Taille == f.Length && lue.Ecrit == f.LastWriteTimeUtc && Environment.TickCount64 - lue.Lue < 30 * 60_000)
                return lue.Signature;
            var signature = Lire(fichier);
            // Fichier réservé un instant : à relire la prochaine fois.
            if (signature.Etat != EtatSignature.Inconnue)
                Lues[fichier] = (f.Length, f.LastWriteTimeUtc, Environment.TickCount64, signature);
            return signature;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return new(EtatSignature.Inconnue); }
    }

    private static Signature Lire(string fichier, SafeFileHandle flux)
    {
        // Le fichier d'abord : en commençant par le catalogue, Windows dit « non signé » d'un programme d'Office qui l'est.
        const uint DansLeFichier = 0x1, AuCatalogue = 0x2, Verifier = 0x1000;
        var infos = new Infos { Taille = Marshal.SizeOf<Infos>() };
        int code = WTGetSignatureInfo(fichier, flux, DansLeFichier | AuCatalogue | Verifier, ref infos, out var certificat, out var etat);
        try
        {
            if (code < 0)
                return new(EtatSignature.Inconnue);
            return new(infos.Etat switch
            {
                0 or 1 => EtatSignature.Absente,
                3 => EtatSignature.Rompue,
                6 => EtatSignature.Valide,
                2 or 4 or 7 => EtatSignature.Refusee,
                // Signature juste, sans que Windows se prononce sur le signataire.
                5 => EtatSignature.Valide,
                _ => EtatSignature.Inconnue,
            }, infos.Etat < 2 ? "" : Nom(certificat));
        }
        finally
        {
            if (certificat != IntPtr.Zero)
                CertFreeCertificateContext(certificat);
            if (etat != IntPtr.Zero)
                Fermer(etat);
        }
    }

    private static string Nom(IntPtr certificat)
    {
        if (certificat == IntPtr.Zero)
            return "";
        try
        {
            using var c = new X509Certificate2(certificat);
            return c.GetNameInfo(X509NameType.SimpleName, false).Trim();
        }
        catch (CryptographicException) { return ""; }
    }

    private static void Fermer(IntPtr etat)
    {
        const int Fermeture = 2, SansFenetre = 2;
        var verification = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        var donnees = new Verification { Taille = Marshal.SizeOf<Verification>(), Fenetre = SansFenetre, Geste = Fermeture, Etat = etat };
        _ = WinVerifyTrust(new IntPtr(-1), ref verification, ref donnees);
    }

    /// <summary>SIGNATURE_INFO.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Infos
    {
        public int Taille, Etat, Genre, Disponibles, AutresDisponibles, Version;
        public IntPtr Nom;
        public int TailleNom;
        public IntPtr Editeur;
        public int TailleEditeur;
        public IntPtr Adresse;
        public int TailleAdresse;
        public IntPtr Empreinte;
        public int TailleEmpreinte, DeWindows;
    }

    /// <summary>WINTRUST_DATA.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Verification
    {
        public int Taille;
        public IntPtr Rappel, Client;
        public int Fenetre, Revocation, Choix;
        public IntPtr Objet;
        public int Geste;
        public IntPtr Etat, Adresse;
        public int Options, Contexte;
        public IntPtr Reglages;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WTGetSignatureInfo(string fichier, SafeFileHandle poignee, uint options, ref Infos infos, out IntPtr certificat, out IntPtr etat);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr fenetre, ref Guid action, ref Verification donnees);

    [DllImport("crypt32.dll")]
    private static extern bool CertFreeCertificateContext(IntPtr certificat);
}
