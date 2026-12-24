using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Depannage;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Supervision;
using Changement = Hygie.Coeur.Depannage.Changement;

namespace Hygie.Tests;

public sealed class DepuisQuandTests
{
    private static readonly DateTime Jour = new(2026, 12, 20, 10, 0, 0);
    private const string Son = "{4d36e96c-e325-11ce-bfc1-08002be10318}", Image = "{4d36e968-e325-11ce-bfc1-08002be10318}";

    private static string Evenement(int id, DateTime date, string donnees) =>
        "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System>"
        + $"<EventID>{id}</EventID><TimeCreated SystemTime='{date.ToUniversalTime():o}'/></System><EventData>{donnees}</EventData></Event>";

    private static string Pilote(DateTime date, string paquet, string version, string classe = Son, string inf = "oem5.inf") => Evenement(400, date,
        $"<Data Name='DriverName'>{inf}</Data><Data Name='ClassGuid'>{classe}</Data><Data Name='DriverVersion'>{version}</Data><Data Name='DriverProvider'>Fabricant</Data><Data Name='DriverPackageId'>{paquet}.inf_amd64_0123</Data>");

    private static string Msi(int id, DateTime date, string nom, string editeur = "Éditeur", string code = "0") => Evenement(id, date,
        $"<Data>{nom}</Data><Data>1.0</Data><Data>1036</Data><Data>{code}</Data><Data>{editeur}</Data><Data>(NULL)</Data>");

    [Fact]
    public void Un_pilote_compte_quand_sa_version_change_ou_qu_il_est_nouveau()
    {
        var trouves = DepuisQuand.Pilotes(
        [
            Pilote(Jour.AddDays(-30), "son", "1.0"), Pilote(Jour.AddDays(-29), "manette", "3.0"),
            // Reconfiguré à chaque allumage, sans changer.
            Pilote(Jour.AddDays(-2), "manette", "3.0"), Pilote(Jour.AddDays(-1), "son", "2.0"), Pilote(Jour, "carte", "9.0", Image),
            // Celui de Windows suit ses mises à jour, et se dit avec elles.
            Pilote(Jour, "windows", "10.0", inf: "hdaudio.inf"),
        ]);
        Assert.Equal([("Pilote du son Fabricant", "version 1.0 remplacée par 2.0", Souci.Son), ("Pilote de l'affichage Fabricant", "version 9.0, nouveau sur ce PC", Souci.Image)], trouves.Select(t => (t.Nom, t.Detail, t.Touche)));
    }

    [Fact]
    public void Un_journal_trop_court_ne_prend_pas_un_pilote_ancien_pour_un_nouveau() =>
        Assert.Empty(DepuisQuand.Pilotes([Pilote(Jour.AddDays(-3), "a", "1.0"), Pilote(Jour, "b", "1.0")]));

    [Fact]
    public void Installe_et_retire_dans_l_heure_est_une_mise_a_jour()
    {
        var trouves = DepuisQuand.Installations(
        [
            Msi(1034, Jour, "Outil 1.2.0"), Msi(1033, Jour.AddMinutes(1), "Outil 1.3.0"), Msi(1033, Jour, "Nouveau", "(NULL)"),
            Msi(1034, Jour.AddHours(-5), "Parti"), Msi(1033, Jour, "Raté", code: "1603"),
        ]);
        Assert.Equal([("Outil 1.3.0", GenreChangement.MisAJour, "Éditeur"), ("Nouveau", GenreChangement.Installe, ""), ("Parti", GenreChangement.Retire, "Éditeur")], trouves.Select(t => (t.Nom, t.Genre, t.Detail)));
    }

    [Fact]
    public void Repose_a_l_identique_n_est_pas_un_changement()
    {
        var trouves = DepuisQuand.Installations([Msi(1033, Jour.AddDays(-3), "Outil"), Msi(1033, Jour.AddDays(-2), "Outil"), Msi(1034, Jour.AddDays(-1), "Outil"), Msi(1033, Jour, "Outil")]);
        Assert.Equal([(Jour, GenreChangement.Installe), (Jour.AddDays(-3), GenreChangement.Installe), (Jour.AddDays(-1), GenreChangement.Retire)], trouves.OrderBy(t => t.Genre).ThenByDescending(t => t.Date).Select(t => (t.Date, t.Genre)));
    }

    [Fact]
    public void Un_logiciel_vu_deux_fois_se_dit_une_fois_avec_son_heure()
    {
        Changement[] tous = [new(Jour.Date, GenreChangement.Installe, "Outil 1.3", "Éditeur", JourSeul: true), new(Jour, GenreChangement.MisAJour, "Outil 1.3", "Éditeur"), new(Jour.AddDays(-20), GenreChangement.Installe, "Vieux")];
        var c = Assert.Single(DepuisQuand.Reunir(tous, Jour.AddDays(-4), Jour.AddDays(1)));
        Assert.Equal((GenreChangement.MisAJour, false), (c.Genre, c.JourSeul));
    }

    [Fact]
    public void Une_longue_serie_du_meme_editeur_fait_une_ligne()
    {
        var serie = Enumerable.Range(0, 9).Select(i => new Changement(Jour.AddMinutes(i), GenreChangement.Installe, $"Morceau {(char)('A' + i)}", "Grand éditeur")).Append(new(Jour, GenreChangement.Installe, "Seul", "Petit"));
        var lignes = DepuisQuand.Reunir(serie.ToList(), Jour.AddDays(-1), Jour.AddDays(1));
        Assert.Equal(["Grand éditeur", "Seul"], lignes.Select(l => l.Nom));
        Assert.Equal("9 éléments, dont Morceau A, Morceau B, Morceau C", lignes[0].Detail);
    }

    [Fact]
    public void Ce_qui_touche_au_souci_passe_devant()
    {
        Changement[] tous = [new(Jour, GenreChangement.Installe, "Jeu"), new(Jour, GenreChangement.Pilote, "Son", Touche: Souci.Son), new(Jour, GenreChangement.Windows, "Cumulative"), new(Jour, GenreChangement.Pilote, "Image", Touche: Souci.Image)];
        string Premiers(Souci s) => string.Join(",", DepuisQuand.Rapprocher(tous, s).Premiers.Select(c => c.Nom));
        Assert.Equal("Son,Cumulative", Premiers(Souci.Son));
        Assert.Equal("Jeu,Cumulative,Image", Premiers(Souci.Lenteur));
        Assert.Equal("Jeu,Cumulative", Premiers(Souci.Logiciel));
        Assert.Equal("", Premiers(Souci.Autre));
        Assert.Equal(2, DepuisQuand.Rapprocher(tous, Souci.Son).Autres.Count);
    }

    [Fact]
    public void Windows_update_dit_ses_reussites_et_le_journal_ses_services()
    {
        var w = DepuisQuand.DeWindows([new("2026-12 Mise à jour cumulative (KB5000001)", Jour, IssueMiseAJour.Reussie, 0), new("Autre (KB5000002)", Jour, IssueMiseAJour.Echouee, 5), new("Realtek - Media", Jour, IssueMiseAJour.Reussie, 0)]);
        Assert.Equal([GenreChangement.Windows, GenreChangement.MisAJour], w.Select(c => c.Genre));
        Assert.Equal("S", Assert.Single(DepuisQuand.DuJournal([new Evenement(Jour, "services", default, "S", ""), new Evenement(Jour, "programmes", default, "P", "")])).Nom);
    }

    [Fact]
    public void Les_epoques_se_suivent_sans_trou_ni_avenir()
    {
        var epoques = DepuisQuand.Epoques(Jour);
        Assert.All(epoques, e => Assert.True(e.Debut <= e.Fin && e.Fin <= Jour));
        Assert.All(epoques.Zip(epoques.Skip(1)), p => Assert.True(p.Second.Debut < p.First.Debut));
        // Le recul de chaque époque couvre l'intervalle jusqu'à la suivante.
        Assert.All(epoques.Take(5).Zip(epoques.Skip(1)), p => Assert.True(p.First.Debut - DepuisQuand.Recul <= p.Second.Fin.AddDays(4)));
    }

    // --- Allumages ---

    private static List<DureeDemarrage> Durees(params int[] secondes) => secondes.Select((s, i) => new DureeDemarrage(Jour.AddDays(-i), TimeSpan.FromSeconds(s), TimeSpan.FromSeconds(s / 2))).ToList();

    [Fact]
    public void Un_ralentissement_net_a_une_date()
    {
        var t = Allumages.Juger(Durees(61, 58, 66, 60, 62, 31, 29, 33, 30, 32, 30))!;
        Assert.True(t.PlusLent);
        Assert.Equal((Jour.AddDays(-4), 61, 30.5), (t.Depuis, t.Maintenant.TotalSeconds, t.Avant.TotalSeconds));
        Assert.StartsWith("Depuis le 16/12, 61 s au lieu de", t.Texte);
        var mieux = Allumages.Juger(Durees(20, 21, 19, 20, 48, 50, 47, 52, 49))!;
        Assert.False(mieux.PlusLent);
        Assert.Contains("plus vite", mieux.Texte);
    }

    [Theory]
    // Un allumage isolé, une mise à jour, des valeurs qui dansent, un écart sans importance.
    [InlineData(95, 30, 31, 29, 30, 32, 31, 30, 29, 30)]
    [InlineData(30, 55, 31, 60, 29, 52, 33, 58, 30, 57)]
    [InlineData(15, 16, 15, 14, 10, 10, 11, 10, 10, 11)]
    public void Ce_qui_n_est_pas_net_ne_se_dit_pas(params int[] secondes) => Assert.Null(Allumages.Juger(Durees(secondes))!.Depuis);

    [Fact]
    public void Trop_peu_d_allumages_ne_disent_rien() => Assert.Null(Allumages.Juger(Durees(60, 60, 60, 30, 30, 30, 30)));

    [EssaiReel]
    public void La_lecture_sur_ce_PC_aboutit()
    {
        var montre = System.Diagnostics.Stopwatch.StartNew();
        foreach (var e in DepuisQuand.Epoques(DateTime.Now))
        {
            var (c, n) = DepuisQuand.Lire(e);
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "depuis-reel.txt"), $"{e.Nom} : {c.Count}, {montre.ElapsedMilliseconds} ms, {string.Join(", ", n)}\n{string.Join("\n", c.Take(12).Select(x => $"   {x.Date:dd/MM HH:mm} {x.Genre} {x.Nom} | {x.Detail} | {x.Touche}"))}\n");
        }
    }
}
