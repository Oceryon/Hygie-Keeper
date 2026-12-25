using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

public class OngletsRepliesTests
{
    private static readonly DateTime Jour = new(2026, 12, 25, 9, 0, 0);
    private static readonly string[] Longue = ["Un", "Deux", "Trois", "Quatre", "Cinq", "Six", "Sept"], Courte = ["Un", "Deux"];

    private static Preferences Decouvertes()
    {
        var p = new Preferences();
        Assert.True(OngletsReplies.Decouvrir(p, [("P", Longue), ("C", Courte)], Jour));
        return p;
    }

    private static bool Replie(Preferences p, int rang, int jours, bool attend = false) => OngletsReplies.EstReplie(p, "P", Longue, rang, attend, Jour.AddDays(jours));

    [Fact]
    public void Un_onglet_jamais_ouvert_se_range_au_bout_d_un_mois_pas_avant()
    {
        var p = Decouvertes();
        Assert.False(Replie(p, 3, 28));
        Assert.True(Replie(p, 3, 31));
        // Le premier est la page elle-même ; un onglet qui a quelque chose à dire reste.
        Assert.False(Replie(p, 0, 31));
        Assert.False(Replie(p, 3, 31, attend: true));
        Assert.False(OngletsReplies.EstReplie(p, "C", Courte, 1, false, Jour.AddDays(90)));
    }

    [Fact]
    public void Un_onglet_ouvert_une_fois_ne_se_range_plus_de_lui_meme()
    {
        var p = Decouvertes();
        Assert.True(OngletsReplies.Ouvrir(p, "P", "Quatre"));
        Assert.False(OngletsReplies.Ouvrir(p, "P", "Quatre"));
        Assert.False(Replie(p, 3, 400));
        // Le revoir au démarrage suivant ne lui rend pas une date.
        Assert.False(OngletsReplies.Decouvrir(p, [("P", Longue)], Jour.AddDays(400)));
        Assert.False(Replie(p, 3, 800));
    }

    [Fact]
    public void Un_onglet_neuf_a_son_mois_a_lui()
    {
        var p = Decouvertes();
        string[] plus = [.. Longue, "Huit"];
        Assert.True(OngletsReplies.Decouvrir(p, [("P", plus)], Jour.AddDays(40)));
        Assert.True(OngletsReplies.EstReplie(p, "P", plus, 3, false, Jour.AddDays(41)));
        Assert.False(OngletsReplies.EstReplie(p, "P", plus, 7, false, Jour.AddDays(41)));
    }

    [Fact]
    public void Range_a_la_main_il_le_reste_jusqu_a_ce_qu_on_change_d_avis()
    {
        var p = Decouvertes();
        OngletsReplies.Ranger(p, "P", "Quatre", true);
        OngletsReplies.Ranger(p, "P", "Quatre", true);
        Assert.Single(p.OngletsRanges);
        Assert.True(Replie(p, 3, 0));
        OngletsReplies.Ouvrir(p, "P", "Quatre");
        Assert.True(Replie(p, 3, 0));
        OngletsReplies.Ranger(p, "P", "Quatre", false);
        Assert.False(Replie(p, 3, 400));
        // Le premier onglet est la page elle-même : même rangé par un réglage venu d'ailleurs, il reste.
        OngletsReplies.Ranger(p, "P", Longue[0], true);
        Assert.False(Replie(p, 0, 0));
        OngletsReplies.Ranger(p, "P", "Cinq", true);
        p.TousLesOnglets = true;
        Assert.False(Replie(p, 4, 400));
    }
}
