using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;
using Microsoft.Win32.SafeHandles;

namespace Hygie.Coeur.Entretien;

/// <param name="Etape">Ce qui se fait, en une phrase.</param>
/// <param name="Part">De 0 à 1.</param>
public sealed record AvanceEpreuve(string Etape, double Part, long Octets, TimeSpan Reste);

/// <summary>En octets par seconde.</summary>
public sealed record Debits(double Ecriture, double Lecture);

/// <param name="Ecrit">Ce qui a pu être écrit.</param>
/// <param name="Juste">Ce qui a été relu sans une faute, depuis le début.</param>
/// <param name="Replie">Un bloc a rendu le contenu d'un autre : la clé réécrit sur elle-même, c'est la marque d'une fausse capacité.</param>
/// <param name="Panne">Ce que Windows a répondu quand le disque a cessé de suivre ; vide sinon.</param>
public sealed record Capacite(long Ecrit, long Juste, bool Replie, Debits Debits, string Panne = "");

/// <param name="Illisibles">Fichiers dont le contenu ne se lit plus.</param>
/// <param name="Occupes">Ouverts ailleurs ou interdits : ils n'ont pas été relus, et cela ne dit rien d'eux.</param>
public sealed record Relecture(int Lus, long Octets, IReadOnlyList<string> Illisibles, int Occupes, bool Arretee);

/// <summary>De quoi écrire et relire par blocs, sans passer par la mémoire de Windows.</summary>
internal interface ISupport : IDisposable
{
    void Ecrire(long position, ReadOnlySpan<byte> bloc);
    void Lire(long position, Span<byte> bloc);
}

/// <summary>
/// Une clé neuve qui ment sur sa taille, un disque qui fatigue : on ne le sait qu'en écrivant puis en relisant. Hygie
/// n'emploie que la place libre, dans ses propres fichiers, que Windows efface dès qu'ils se ferment, même si Hygie s'arrête.
/// </summary>
public static class EpreuveDisque
{
    internal const int Bloc = 1 << 20;
    private const long Echantillon = 1L << 30, Fichier = 1L << 30;

    /// <summary>De quoi laisser Windows tenir ses tables à jour : un disque plein à l'octet près refuse même d'effacer.</summary>
    private const long Marge = 64L << 20;

    /// <summary>Nul si ce disque peut être rempli, sinon pourquoi.</summary>
    public static string? RefusCapacite(Lecteur lecteur) =>
        lecteur.Racine.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase)
            ? "Remplir le disque de Windows le ferait trébucher. Cet essai est fait pour une clé, une carte ou un disque de données."
            : lecteur.Libre < Marge * 2 ? "Il ne reste pas assez de place libre pour l'essayer." : null;

    /// <summary>Un gigaoctet écrit puis relu : de quoi dépasser la petite mémoire rapide que beaucoup de clés ont devant elles.</summary>
    public static Debits Mesurer(Lecteur lecteur, IProgress<AvanceEpreuve>? avance, CancellationToken jeton)
    {
        long taille = Math.Min(Echantillon, (lecteur.Libre - Marge) / Bloc * Bloc);
        if (taille < 16 * Bloc)
            throw new IOException("Il ne reste pas assez de place libre pour l'essayer.");
        using var support = new FichiersEpreuve(lecteur.Racine);
        var r = Eprouver(support, taille, avance, jeton);
        return r.Panne.Length > 0 || r.Juste < r.Ecrit
            ? throw new IOException($"Ce disque n'a pas rendu ce qui venait d'y être écrit. N'y mets rien d'important. {r.Panne}".TrimEnd()) : r.Debits;
    }

    public static Capacite Remplir(Lecteur lecteur, IProgress<AvanceEpreuve>? avance, CancellationToken jeton)
    {
        if (RefusCapacite(lecteur) is { } refus)
            throw new InvalidOperationException(refus);
        using var support = new FichiersEpreuve(lecteur.Racine);
        return Eprouver(support, (lecteur.Libre - Marge) / Bloc * Bloc, avance, jeton);
    }

    /// <summary>
    /// Écrit tout, puis relit tout. Dans cet ordre : une clé menteuse rend bien le bloc qu'elle vient de recevoir, et ne se
    /// trahit que lorsque la suite a recouvert le début.
    /// </summary>
    internal static Capacite Eprouver(ISupport support, long taille, IProgress<AvanceEpreuve>? avance, CancellationToken jeton)
    {
        var graine = BinaryPrimitives.ReadUInt64LittleEndian(Guid.NewGuid().ToByteArray());
        Span<byte> bloc = Aligne(), attendu = new byte[Bloc];
        long blocs = taille / Bloc, ecrits = 0, justes = 0;
        var panne = "";
        var chrono = Stopwatch.StartNew();
        for (; ecrits < blocs; ecrits++)
        {
            jeton.ThrowIfCancellationRequested();
            Composer(bloc, graine, ecrits);
            try { support.Ecrire(ecrits * Bloc, bloc); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                panne = e.Message.Trim();
                break;
            }
            Avancer(avance, "Écriture", ecrits, blocs * 2, chrono);
        }
        double ecriture = Debit(ecrits, chrono);

        bool replie = false;
        chrono.Restart();
        for (; justes < ecrits; justes++)
        {
            jeton.ThrowIfCancellationRequested();
            try { support.Lire(justes * Bloc, bloc); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                panne = e.Message.Trim();
                break;
            }
            Composer(attendu, graine, justes);
            if (!bloc.SequenceEqual(attendu))
            {
                // Chaque bloc commence par son rang : celui d'un autre dit que l'adresse s'est repliée.
                replie = BinaryPrimitives.ReadUInt64LittleEndian(bloc) == graine && BinaryPrimitives.ReadInt64LittleEndian(bloc[8..]) is var rang && rang != justes && rang >= 0 && rang < ecrits;
                break;
            }
            Avancer(avance, "Relecture", blocs + justes, blocs * 2, chrono, justes);
        }
        return new(ecrits * Bloc, justes * Bloc, replie, new(ecriture, Debit(justes, chrono)), panne);
    }

    private static double Debit(long blocs, Stopwatch chrono) => blocs * (double)Bloc / Math.Max(chrono.Elapsed.TotalSeconds, 0.001);

    /// <summary>La lecture est supposée aussi lente que l'écriture : mieux vaut annoncer trop que trop peu.</summary>
    private static void Avancer(IProgress<AvanceEpreuve>? avance, string etape, long fait, long total, Stopwatch chrono, long? depuis = null)
    {
        if (avance is null || fait % 8 != 0)
            return;
        double parBloc = chrono.Elapsed.TotalSeconds / ((depuis ?? fait) + 1);
        avance.Report(new(etape, (fait + 1) / (double)total, (depuis ?? fait) * Bloc, TimeSpan.FromSeconds(parBloc * (total - fait - 1))));
    }

    /// <summary>
    /// Un contenu propre à chaque bloc et à chaque essai, qui se recalcule au lieu de se garder, et que nul disque ne
    /// peut comprimer pour paraître plus grand ou plus rapide.
    /// </summary>
    internal static void Composer(Span<byte> bloc, ulong graine, long rang)
    {
        var mots = MemoryMarshal.Cast<byte, ulong>(bloc);
        ulong x = graine ^ (ulong)rang * 0x9E3779B97F4A7C15;
        for (int i = 2; i < mots.Length; i++)
        {
            x += 0x9E3779B97F4A7C15;
            ulong z = (x ^ x >> 30) * 0xBF58476D1CE4E5B9;
            mots[i] = z ^ z >> 27;
        }
        (mots[0], mots[1]) = (graine, (ulong)rang);
    }

    /// <summary>Écrire sans la mémoire de Windows demande un tampon posé à une adresse ronde.</summary>
    private static Span<byte> Aligne()
    {
        const int Rond = 4096;
        var brut = GC.AllocateUninitializedArray<byte>(Bloc + Rond, pinned: true);
        int decalage = (int)(Rond - Marshal.UnsafeAddrOfPinnedArrayElement(brut, 0) % Rond) % Rond;
        return brut.AsSpan(decalage, Bloc);
    }

    /// <summary>Les fichiers d'un essai, d'un gigaoctet chacun : FAT32 n'en accepte pas au-delà de quatre.</summary>
    private sealed class FichiersEpreuve : ISupport
    {
        private const FileOptions SansMemoire = (FileOptions)0x20000000;  // FILE_FLAG_NO_BUFFERING

        private readonly string _dossier;
        private readonly DossierTenu _tenu;
        private readonly List<SafeFileHandle> _fichiers = [];

        public FichiersEpreuve(string racine)
        {
            // La racine du disque de Windows est réservée aux administrateurs ; le dossier temporaire est sur le même.
            var parent = racine.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase) ? Path.GetTempPath() : racine;
            _dossier = Path.Combine(parent, $"Hygie-essai-{Guid.NewGuid():N}");
            _tenu = DossierTenu.Creer(_dossier);
        }

        public void Ecrire(long position, ReadOnlySpan<byte> bloc)
        {
            int rang = (int)(position / Fichier);
            if (rang == _fichiers.Count)
                _fichiers.Add(File.OpenHandle(Path.Combine(_dossier, $"essai-{rang:0000}.bin"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                    SansMemoire | FileOptions.WriteThrough | FileOptions.DeleteOnClose));
            RandomAccess.Write(_fichiers[rang], bloc, position % Fichier);
        }

        public void Lire(long position, Span<byte> bloc)
        {
            if (RandomAccess.Read(_fichiers[(int)(position / Fichier)], bloc, position % Fichier) != bloc.Length)
                throw new IOException("Le fichier est plus court que ce qui y a été écrit.");
        }

        public void Dispose()
        {
            foreach (var f in _fichiers)
                f.Dispose();
            _tenu.Dispose();
            ExplorateurFichiers.SupprimerDossier(_dossier);
        }
    }

    /// <summary>Lit chaque fichier jusqu'au bout. Rien n'est modifié : un fichier abîmé est seulement nommé.</summary>
    public static Relecture Relire(Lecteur lecteur, IProgress<AvanceEpreuve>? avance, CancellationToken jeton) => Relire(lecteur.Racine, lecteur.Total - lecteur.Libre, avance, jeton);

    internal static Relecture Relire(string racine, long occupe, IProgress<AvanceEpreuve>? avance, CancellationToken jeton)
    {
        var illisibles = new List<string>();
        int lus = 0, occupes = 0;
        long octets = 0;
        var tampon = new byte[Bloc];
        var chrono = Stopwatch.StartNew();
        var dit = TimeSpan.Zero;
        try
        {
            foreach (var f in ExplorateurFichiers.Fichiers(new DirectoryInfo(racine), "*", true, jeton))
            {
                // Lire un fichier gardé en ligne le ferait télécharger.
                if (CopieSauvegarde.EstEnLigne(f))
                    continue;
                try
                {
                    using var flux = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
                    int n;
                    while ((n = flux.Read(tampon)) > 0)
                    {
                        jeton.ThrowIfCancellationRequested();
                        octets += n;
                        if (avance is null || chrono.Elapsed - dit < TimeSpan.FromMilliseconds(200))
                            continue;
                        dit = chrono.Elapsed;
                        double part = occupe > 0 ? Math.Min(octets / (double)occupe, 0.99) : 0;
                        avance.Report(new(f.Name, part, octets, part > 0.001 ? chrono.Elapsed * ((1 - part) / part) : TimeSpan.Zero));
                    }
                    lus++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (EstAbime(e.HResult))
                        illisibles.Add(f.FullName);
                    else
                        occupes++;
                }
            }
        }
        catch (OperationCanceledException) { return new(lus, octets, illisibles, occupes, true); }
        return new(lus, octets, illisibles, occupes, false);
    }

    /// <summary>Erreur de contrôle, secteur introuvable, lecture impossible, fichier ou disque endommagé : le contenu est perdu, pas seulement occupé.</summary>
    internal static bool EstAbime(int code) => (code & 0xFFFF) is 23 or 25 or 27 or 30 or 483 or 1117 or 1392 or 1393;

    // --- Ce qu'on en dit ---

    /// <summary>Un débit parle mieux en temps d'attente.</summary>
    public static string Phrase(Debits d) => $"Écriture : {Vitesse(d.Ecriture)}. Lecture : {Vitesse(d.Lecture)}. Y copier 10 Go de photos prend environ {Mots.Duree(TimeSpan.FromSeconds(10L * (1 << 30) / Math.Max(d.Ecriture, 1)))}."
        + (d.Ecriture < 15e6 ? " C'est lent : une clé USB 2, une vieille prise ou un boîtier peuvent l'expliquer. Essaie une prise bleue." : "");

    private static string Vitesse(double octets) => $"{octets / 1e6:0} Mo/s";

    public static (string Texte, bool Alerte) Phrase(Capacite c) =>
        c.Replie ? ($"Fausse capacité. Au-delà de {FormatTaille.Texte(c.Juste)} environ, ce disque réécrit sur ce qu'il contient déjà : tes fichiers s'y perdraient sans un mot. Ne t'en sers pas, et fais-toi rembourser.", true)
        : c.Panne.Length > 0 ? ($"Ce disque a cessé de répondre après {FormatTaille.Texte(Math.Max(c.Juste, 0))} relus sans faute. N'y laisse rien d'important. Windows dit : {c.Panne}", true)
        : c.Juste < c.Ecrit ? ($"Ce disque ne rend pas ce qu'on lui confie : le contenu change après {FormatTaille.Texte(c.Juste)}. N'y laisse rien d'important.", true)
        : ($"{FormatTaille.Texte(c.Ecrit)} écrits, et tout a été relu sans une faute : la place libre annoncée est bien là. {Phrase(c.Debits)}", false);

    public static (string Texte, bool Alerte) Phrase(Relecture r)
    {
        var lus = $"{Mots.Nombre(r.Lus, "fichier relu", "fichiers relus")}, {FormatTaille.Texte(r.Octets)}";
        var suite = (r.Occupes > 0 ? $" {Mots.Nombre(r.Occupes, "fichier")} {Mots.Accorder(r.Occupes, "n'a pas pu être ouvert", "n'ont pas pu être ouverts")} : utilisés ou réservés, cela ne dit rien de leur état." : "")
            + (r.Arretee ? " Arrêté avant la fin." : "");
        return r.Illisibles.Count == 0 ? ($"{lus} : aucun n'est abîmé.{suite}", false)
            : ($"{lus}. {Mots.Nombre(r.Illisibles.Count, "fichier ne se lit plus", "fichiers ne se lisent plus")} : mets le reste à l'abri dès maintenant, ce disque fatigue.{suite}", true);
    }
}
