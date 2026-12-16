using System.Diagnostics;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;
using Xunit.Abstractions;

namespace Hygie.Tests;

public class MesuresReellesTests(ITestOutputHelper sortie)
{
    /// <summary>La pesée rapide doit trouver le même poids que la lecture fichier par fichier, à ce qui bouge près.</summary>
    [EssaiReel("HYGIE_MESURES")]
    public void Pesee_RapideEtJuste()
    {
        for (int i = 0; i < 2; i++)
        {
            long depart = Stopwatch.GetTimestamp();
            var rapide = RelevesEspace.Mesurer(RelevesEspace.Racines(), CancellationToken.None);
            sortie.WriteLine($"Pesée : {rapide.Count} dossiers, {FormatTaille.Texte(rapide.Values.Sum())}, en {Stopwatch.GetElapsedTime(depart).TotalSeconds:N1} s");
            depart = Stopwatch.GetTimestamp();
            long lente = rapide.Keys.Sum(d => ExplorateurFichiers.Fichiers(new DirectoryInfo(d), "*", true, CancellationToken.None).Sum(f => { try { return f.Length; } catch (IOException) { return 0; } }));
            sortie.WriteLine($"Fichier par fichier : {FormatTaille.Texte(lente)}, en {Stopwatch.GetElapsedTime(depart).TotalSeconds:N1} s");
            Assert.InRange(rapide.Values.Sum(), lente * 0.995, lente * 1.005);
        }
    }

    /// <summary>Plus d'un an de connexion reconstitué depuis le journal de Windows, sans rien écrire.</summary>
    [EssaiReel("HYGIE_MESURES")]
    public void Connexion_HistoriqueDeCePc()
    {
        long depart = Stopwatch.GetTimestamp();
        var passages = new JournalConnexions(() => true).Depuis(DateTime.Now.AddYears(-3));
        var coupures = HistoriqueConnexion.Reconstituer(passages, c => c[..4]);
        sortie.WriteLine($"{passages.Count} passages, {coupures.Count} coupures, en {Stopwatch.GetElapsedTime(depart).TotalMilliseconds:N0} ms");
        foreach (var m in coupures.GroupBy(c => c.Debut.ToString("yyyy-MM")))
            sortie.WriteLine($"{m.Key} : {m.Count(),3} coupures, {HistoriqueConnexion.Total(m)}, dont {m.Count(c => c.Relais.Length == 0)} sans relais ; cartes {string.Join(" ", m.GroupBy(c => c.Nom).Select(g => $"{g.Key}={g.Count()}"))}");
        foreach (var c in coupures.OrderByDescending(c => c.Duree).Take(15))
            sortie.WriteLine($"Longue : {c.Debut:dd/MM/yyyy HH:mm:ss} pendant {c.Duree}, {c.Nom}, relais « {c.Relais} »");
    }
}
