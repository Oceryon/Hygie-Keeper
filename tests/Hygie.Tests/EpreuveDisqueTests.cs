using Hygie.Coeur.Entretien;
using Hygie.Coeur.Sauvegarde;

namespace Hygie.Tests;

public sealed class EpreuveDisqueTests : IDisposable
{
    private const int Bloc = EpreuveDisque.Bloc;
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-epreuve-").FullName;

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    /// <summary>Une clé qui annonce plus de blocs qu'elle n'en a : au-delà, elle recommence au début, comme les vraies fausses.</summary>
    private sealed class Cle(int vrais, long? casseA = null, int? abime = null) : ISupport
    {
        private readonly byte[] _memoire = new byte[(long)vrais * Bloc];

        public void Ecrire(long position, ReadOnlySpan<byte> bloc)
        {
            if (position >= casseA)
                throw new IOException("Le périphérique n'est pas prêt.");
            bloc.CopyTo(_memoire.AsSpan((int)(position % _memoire.Length)));
        }

        public void Lire(long position, Span<byte> bloc)
        {
            _memoire.AsSpan((int)(position % _memoire.Length), Bloc).CopyTo(bloc);
            if (position / Bloc == abime)
                bloc[4321] ^= 1;
        }

        public void Dispose() { }
    }

    private static Capacite Essayer(Cle cle, int blocs = 24) => EpreuveDisque.Eprouver(cle, (long)blocs * Bloc, null, CancellationToken.None);

    [Fact]
    public void Une_cle_honnete_passe()
    {
        var c = Essayer(new(24));
        Assert.Equal((24L * Bloc, 24L * Bloc, false, ""), (c.Ecrit, c.Juste, c.Replie, c.Panne));
        Assert.False(EpreuveDisque.Phrase(c).Alerte);
    }

    [Fact]
    public void Une_fausse_capacite_se_trahit()
    {
        var c = Essayer(new(16));
        Assert.True(c.Replie);
        Assert.Contains("Fausse capacité", EpreuveDisque.Phrase(c).Texte);
    }

    [Fact]
    public void Un_seul_bit_change_se_voit()
    {
        var c = Essayer(new(24, abime: 9));
        Assert.Equal((9L * Bloc, false), (c.Juste, c.Replie));
        Assert.True(EpreuveDisque.Phrase(c).Alerte);
    }

    [Fact]
    public void Une_cle_qui_lache_rend_ce_qu_on_sait()
    {
        var c = Essayer(new(24, casseA: 6 * Bloc));
        Assert.Equal((6L * Bloc, 6L * Bloc), (c.Ecrit, c.Juste));
        Assert.Contains("n'est pas prêt", EpreuveDisque.Phrase(c).Texte);
    }

    [Fact]
    public void Deux_blocs_ne_se_ressemblent_pas()
    {
        byte[] a = new byte[Bloc], b = new byte[Bloc], encore = new byte[Bloc];
        EpreuveDisque.Composer(a, 7, 1);
        EpreuveDisque.Composer(b, 7, 2);
        EpreuveDisque.Composer(encore, 7, 1);
        Assert.Equal(a, encore);
        Assert.True(a.Zip(b).Count(p => p.First == p.Second) < Bloc / 100);
    }

    /// <summary>Sur le vrai disque, sans la mémoire de Windows, et sans rien laisser derrière.</summary>
    [EssaiReel]
    public void Le_disque_de_ce_PC_se_mesure()
    {
        var windows = Volumes.Lister().First(l => l.Racine.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase));
        string[] Dossiers() => Directory.GetDirectories(Path.GetTempPath(), "Hygie-essai-*");
        var avant = Dossiers();
        var d = EpreuveDisque.Mesurer(windows, null, CancellationToken.None);
        Assert.InRange(d.Ecriture, 1e6, 1e11);
        Assert.InRange(d.Lecture, 1e6, 1e11);
        Assert.Empty(Dossiers().Except(avant));
    }

    [Fact]
    public void Le_disque_de_Windows_n_est_jamais_rempli()
    {
        var racine = Path.GetPathRoot(Environment.SystemDirectory)!;
        var windows = new Lecteur(racine, "", "v", 1L << 40, 1L << 40, false, 0);
        Assert.Contains("trébucher", EpreuveDisque.RefusCapacite(windows));
        Assert.Throws<InvalidOperationException>(() => EpreuveDisque.Remplir(windows, null, CancellationToken.None));
        Assert.Null(EpreuveDisque.RefusCapacite(windows with { Racine = @"Q:\" }));
        Assert.NotNull(EpreuveDisque.RefusCapacite(windows with { Racine = @"Q:\", Libre = 1000 }));
    }

    [Fact]
    public void Relire_ne_confond_pas_occupe_et_abime()
    {
        File.WriteAllText(Path.Combine(_bac, "a.txt"), "bonjour");
        File.WriteAllText(Path.Combine(_bac, "b.txt"), "occupé");
        using var tenu = new FileStream(Path.Combine(_bac, "b.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var r = EpreuveDisque.Relire(_bac, 100, null, CancellationToken.None);
        Assert.Equal((1, 7L, 0, 1), (r.Lus, r.Octets, r.Illisibles.Count, r.Occupes));
        Assert.False(EpreuveDisque.Phrase(r).Alerte);
        Assert.True(EpreuveDisque.EstAbime(unchecked((int)0x80070017)));
        Assert.False(EpreuveDisque.EstAbime(unchecked((int)0x80070020)));
        Assert.StartsWith("1 fichier relu, 7 octets. 1 fichier ne se lit plus", EpreuveDisque.Phrase(r with { Illisibles = ["x"] }).Texte);
    }

    [Fact]
    public void Arreter_rend_ce_qui_est_lu()
    {
        File.WriteAllText(Path.Combine(_bac, "a.txt"), "bonjour");
        using var arret = new CancellationTokenSource();
        arret.Cancel();
        Assert.True(EpreuveDisque.Relire(_bac, 100, null, arret.Token).Arretee);
        Assert.Throws<OperationCanceledException>(() => EpreuveDisque.Eprouver(new Cle(2), 2 * Bloc, null, arret.Token));
    }
}
