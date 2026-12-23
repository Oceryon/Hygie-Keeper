using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

public sealed class LenteurTests
{
    private static readonly ObservationLenteur Calme = new()
    {
        Cpu = 8, Coeurs = 8, Memoire = 16L << 30, MemoireLibre = 50, Vitesse = 100, Pilotes = 1,
        Programmes = [new("editeur", "Éditeur", 3, 1000, 1 << 28, 0, null)],
        Disques = [new("0 C:", 5, 2)],
    };

    private static ProgrammeObserve Programme(string nom, double cpu = 0, double debit = 0, long memoire = 0, double graphique = 0) => new(nom, nom, cpu, debit, memoire, graphique, null);

    private static string Titres(ObservationLenteur o) => string.Join(" | ", Lenteur.Juger(o).Select(c => c.Titre));

    [Fact]
    public void Un_pc_tranquille_n_a_pas_de_coupable() => Assert.Empty(Lenteur.Juger(Calme));

    [Fact]
    public void Le_programme_qui_prend_le_processeur_est_nomme()
    {
        var causes = Lenteur.Juger(Calme with { Cpu = 95, Programmes = [Programme("montage", 70), Programme("musique", 5)] });
        Assert.Equal("montage occupe le processeur", causes.Single().Titre);
    }

    [Fact]
    public void L_antivirus_ne_doit_pas_etre_arrete() =>
        Assert.Contains("Il ne faut pas l'arrêter", Lenteur.Juger(Calme with { Cpu = 95, Programmes = [Programme("MsMpEng", 70)] }).Single().Conseil);

    [Fact]
    public void Beaucoup_de_petits_ne_designent_personne() =>
        Assert.Equal("Démarrage", Lenteur.Juger(Calme with { Cpu = 90, Programmes = Enumerable.Range(0, 9).Select(i => Programme($"p{i}", 10)).ToList() }).Single().Page);

    [Fact]
    public void Un_coeur_plein_n_est_qu_une_information()
    {
        var cause = Lenteur.Juger(Calme with { Cpu = 20, Programmes = [Programme("calcul", 12.4)] }).Single();
        Assert.Equal(Niveau.Information, cause.Niveau);
        Assert.Contains("travaille sans arrêt", cause.Titre);
    }

    [Fact]
    public void La_memoire_pleine_se_dit_si_windows_relit_le_disque()
    {
        // Bien remplie sans rien relire : c'est l'usage normal.
        Assert.Empty(Lenteur.Juger(Calme with { MemoireLibre = 10 }));
        var cause = Lenteur.Juger(Calme with { MemoireLibre = 10, PagesRelues = 900, Programmes = [Programme("navigateur", memoire: 9L << 30)] }).Single();
        Assert.Equal("La mémoire est pleine", cause.Titre);
        Assert.Contains("Ferme navigateur", cause.Conseil);
    }

    [Fact]
    public void Un_disque_deborde_et_un_disque_qui_repond_mal_ne_se_confondent_pas()
    {
        Assert.Contains("est débordé", Titres(Calme with { Disques = [new("0 C: D:", 96, 20)], Programmes = [Programme("copie", debit: 90 << 20)] }));
        var mal = Calme with { Disques = [new("1 E:", 97, 240)], Programmes = [Programme("lecteur", debit: 200_000)] };
        Assert.Equal("Le disque E: répond mal", Titres(mal));
    }

    [Fact]
    public void Un_processeur_bride_s_explique_par_la_chaleur_ou_par_l_economie()
    {
        Assert.Equal("Le processeur ralentit", Titres(Calme with { Vitesse = 40 }));
        Assert.Equal("L'économie d'énergie bride le processeur", Titres(Calme with { Vitesse = 40, Economie = true }));
        Assert.Empty(Lenteur.Juger(Calme with { Vitesse = null }));
    }

    [Fact]
    public void Le_reste_se_voit_aussi()
    {
        SanteDisque Disque(bool alerte, int? temperature, int? limite) => new("SSD", "SSD", 1, alerte ? "Défaillant" : "Bon", alerte, temperature, null, null, null, limite);
        Assert.Contains("mauvaise santé", Titres(Calme with { Sante = [Disque(true, 40, 80)] }));
        Assert.Contains("trop chaud", Titres(Calme with { Sante = [Disque(false, 84, 82)] }));
        Assert.Empty(Lenteur.Juger(Calme with { Sante = [Disque(false, 72, 82)] }));
        Assert.Contains("pilote", Titres(Calme with { Pilotes = 22 }));
        Assert.Contains("bloqué", Titres(Calme with { Figees = ["Classeur1"] }));
        Assert.Contains("carte graphique", Titres(Calme with { Programmes = [Programme("jeu", graphique: 97)] }));
        Assert.Contains("presque plein", Titres(Calme with { Pleins = [new DisquePlein("C:", 1, 100)] }));
    }

    [Fact]
    public void Les_alertes_passent_avant_les_informations() =>
        Assert.Equal([Niveau.Alerte, Niveau.Information], Lenteur.Juger(Calme with { Vitesse = 40, Programmes = [Programme("jeu", graphique: 97)] }).Select(c => c.Niveau));

    [Fact]
    public async Task L_observation_reelle_mesure_ce_pc_et_s_arrete_sur_demande()
    {
        using var compteurs = new Hygie.Coeur.Supervision.CompteursWindows();
        await Task.Delay(1100);
        compteurs.Relever();
        Assert.All(compteurs.ParNom(Hygie.Coeur.Supervision.CompteursWindows.Repos).Keys, n => Assert.NotEqual("_Total", n));
        using var annulation = new CancellationTokenSource(1500);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Lenteur.ObserverAsync(null, annulation.Token));
    }
}
