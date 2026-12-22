using System.Diagnostics.Eventing.Reader;
using Hygie.Coeur.Supervision;

namespace Hygie.Tests;

/// <summary>La supervision lit les journaux de Windows toutes les minutes : sur le vrai journal « Système », rien en trop, rien d'oublié.</summary>
public sealed class SondeJournalTests : IDisposable
{
    private const string Journal = "System";
    private const int Maximum = 30;
    private static readonly string Filtre = SondeJournal.Filtre(("Service Control Manager", [7001, 7009, 7011, 7022, 7023, 7024, 7026, 7031, 7034, 7036, 7040, 7045]),
        ("Microsoft-Windows-Kernel-General", [1, 12, 13, 16, 24]));

    private readonly string _dossier = Directory.CreateTempSubdirectory("Hygie.Tests.").FullName;
    private readonly MesuresCommunes _mesures = new();
    private readonly List<long> _lus = [];

    public void Dispose()
    {
        _mesures.Dispose();
        Directory.Delete(_dossier, recursive: true);
    }

    private Contexte Contexte() => new(_dossier, "essai", () => 0, _mesures, () => []);

    private SondeJournal Sonde(DateTime depuisUtc)
    {
        Contexte().Garder(new SondeJournal.Repere(depuisUtc));
        return new(Contexte(), Journal, Filtre, e =>
        {
            _lus.Add(e.RecordId!.Value);
            return new(Gravite.Information, $"{e.RecordId}");
        });
    }

    private static List<(long Numero, DateTime Utc)> Attendus()
    {
        var tous = new List<(long, DateTime)>();
        using var lecteur = new EventLogReader(new EventLogQuery(Journal, PathType.LogName, $"*[System[{Filtre}]]"));
        while (lecteur.ReadEvent() is { } e)
            using (e)
                tous.Add((e.RecordId!.Value, e.TimeCreated!.Value.ToUniversalTime()));
        return tous;
    }

    [Fact]
    public void Chaque_passage_reprend_ou_le_precedent_s_est_arrete()
    {
        var attendus = Attendus();
        // Le début d'un journal plein s'efface à mesure : on part un peu plus loin.
        int depart = Math.Min(50, attendus.Count / 2);
        var suite = attendus.Skip(depart).Where(e => e.Utc > attendus[Math.Max(0, depart - 1)].Utc).Select(e => e.Numero).ToList();
        var sonde = Sonde(attendus.Count == 0 ? DateTime.UtcNow : attendus[Math.Max(0, depart - 1)].Utc);
        for (int i = 0; i < 4; i++)
            Assert.True(sonde.Observer(DateTime.Now).Count() <= Maximum);
        Assert.Equal(suite.Take(_lus.Count), _lus);
        Assert.True(_lus.Count >= Math.Min(4 * Maximum, suite.Count));
    }

    [Fact]
    public void Un_journal_lu_jusqu_au_bout_ne_redit_rien()
    {
        var attendus = Attendus();
        var recents = attendus.TakeLast(5).ToList();
        var sonde = Sonde(attendus.Count > 5 ? attendus[^6].Utc : DateTime.UtcNow.AddYears(-1));
        for (int i = 0; i < 3; i++)
            _ = sonde.Observer(DateTime.Now).ToList();
        // D'autres ont pu s'y ajouter pendant l'essai, jamais deux fois.
        Assert.Equal(_lus.Distinct(), _lus);
        Assert.All(recents.Where(e => attendus.Count <= 5 || e.Utc > attendus[^6].Utc), e => Assert.Contains(e.Numero, _lus));
    }

    [Fact]
    public void Au_premier_passage_rien_ne_remonte()
    {
        var sonde = new SondeJournal(Contexte(), Journal, Filtre, _ => new(Gravite.Information, "vu"));
        Assert.Empty(sonde.Observer(DateTime.Now));
        Assert.NotNull(Contexte().Charger<SondeJournal.Repere>());
    }
}

/// <summary>Deux choses du même nom ne doivent ni arrêter un veilleur, ni se cacher l'une l'autre.</summary>
public sealed class RelevesDuMemeNomTests
{
    private static Coeur.Securite.LogicielTouche Copie(string version, double gravite, bool exploitee, string id) =>
        new("Outil", version, false, [new(id, gravite, new(2026, 12, 1), exploitee, false, "")], "");

    [Fact]
    public void Deux_copies_d_un_logiciel_font_une_ligne_avec_le_pire_des_deux()
    {
        var ligne = Assert.Single(Releves.ParLogiciel([Copie("1.0", 4, true, "CVE-2026-1"), Copie("2.0", 9, false, "CVE-2026-2")]));
        Assert.Equal("Outil", ligne.Key);
        Assert.StartsWith("CVE-2026-1", ligne.Value);
        Assert.EndsWith("grave", ligne.Value);
    }

    [Fact]
    public void Le_disque_malade_ne_se_cache_pas_derriere_son_jumeau()
    {
        static Coeur.Surveillance.SanteDisque Disque(string sante, bool alerte) => new("Modèle", "SSD", 1, sante, alerte, null, null, null, null);
        Assert.Equal("Défaillant", Assert.Single(Releves.ParModele([Disque("Bon", false), Disque("Défaillant", true)])).Value);
        Assert.Equal("Bon", Assert.Single(Releves.ParModele([Disque("Bon", false), Disque("Bon", false)])).Value);
    }
}
