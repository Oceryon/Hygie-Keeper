using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Programmes;

namespace Hygie.Tests;

public sealed class ImpactEtStoreTests
{
    private static string Evenement(int id, string donnees) =>
        "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System>"
        + $"<EventID>{id}</EventID><TimeCreated SystemTime='2026-12-14T07:00:00.0000000Z'/></System><EventData>{donnees}</EventData></Event>";

    [Fact]
    public void Lit_durees_et_programmes_lents()
    {
        var bilan = ImpactDemarrage.Analyser(
        [
            Evenement(100, "<Data Name='BootTime'>40000</Data><Data Name='MainPathBootTime'>15000</Data>"),
            Evenement(101, "<Data Name='Name'>Lent.exe</Data><Data Name='FriendlyName'>Logiciel lent</Data><Data Name='TotalTime'>5000</Data><Data Name='DegradationTime'>3000</Data><Data Name='Path'>C:\\x\\Lent.exe</Data>"),
            Evenement(101, "<Data Name='Name'>lent.exe</Data><Data Name='DegradationTime'>1000</Data>"),
            Evenement(101, "<Data Name='Name'>Autre.exe</Data><Data Name='FriendlyName'></Data><Data Name='DegradationTime'>500</Data>"),
            Evenement(100, "<Data Name='BootTime'>20000</Data><Data Name='MainPathBootTime'>10000</Data>"),
        ]);
        Assert.Equal(TimeSpan.FromSeconds(30), bilan.Moyenne);
        Assert.Equal(TimeSpan.FromSeconds(15), bilan.Durees[0].JusquAuBureau);
        Assert.Equal(2, bilan.Ralentissements.Count);
        Assert.Equal(("Logiciel lent", 2, TimeSpan.FromSeconds(2)),
            (bilan.Ralentissements[0].Nom, bilan.Ralentissements[0].Fois, bilan.Ralentissements[0].RetardMoyen));
        Assert.Equal("Autre.exe", bilan.Ralentissements[1].Nom);
    }

    [Fact]
    public void Aucun_demarrage_enregistre_n_invente_pas_de_moyenne() => Assert.Null(ImpactDemarrage.Analyser([]).Moyenne);

    [Fact]
    public void Liste_les_applications_du_store_sans_les_composants_du_systeme()
    {
        var applications = ApplicationsStore.Lister();
        Assert.All(applications, a => Assert.False(string.IsNullOrWhiteSpace(a.Nom)));
        Assert.DoesNotContain(applications, a => a.NomComplet.StartsWith("Microsoft.VCLibs", StringComparison.Ordinal));
        Assert.DoesNotContain(applications, a => a.NomComplet.StartsWith("Microsoft.Windows.ShellExperienceHost", StringComparison.Ordinal));
    }
}
