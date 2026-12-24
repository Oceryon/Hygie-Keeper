using System.Text.Json;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <summary>Où ce PC dépose son résumé, et sous quel nom ; dans preferences.json.</summary>
public sealed class ReglageFamille
{
    /// <summary>Le dossier partagé ; vide tant que ce PC ne participe pas.</summary>
    public string Dossier { get; set; } = "";

    /// <summary>« PC de Léa » ; vide, le nom que Windows donne au PC.</summary>
    public string Nom { get; set; } = "";

    /// <summary>Dire, une fois par semaine au plus, qu'un des PC a besoin de quelque chose.</summary>
    public bool Prevenir { get; set; } = true;

    public DateTime? DernierDepot { get; set; }
    public DateTime? DernierAvis { get; set; }

    /// <summary>Ce qui ne va pas, dit à la famille : un des sujets d'<see cref="AideFamille"/> ; vide, rien.</summary>
    public string Appel { get; set; } = "";
    public DateTime? AppelLe { get; set; }

    /// <summary>La réponse en cours, reconnue à sa date, et les gestes que l'on dit faits.</summary>
    public DateTime? AideDu { get; set; }
    public List<string> GestesFaits { get; set; } = [];

    /// <summary>Appels et réponses déjà annoncés : chacun ne l'est qu'une fois.</summary>
    public List<string> AidesAnnoncees { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Participe => Dossier.Length > 0;
}

/// <summary>
/// Ce qu'un PC dit de lui aux autres : sa place, l'âge de sa sauvegarde, et le nom des points à voir. Ni fichier, ni
/// logiciel, ni compte, ni adresse.
/// </summary>
/// <param name="Points">Sujets en alerte du dernier « Tout vérifier », sans leur détail.</param>
public sealed record ResumePc(string Machine, string Nom, DateTime Date, IReadOnlyList<DisquePlein> Disques, bool SauvegardeReglee, DateTime? Sauvegarde, IReadOnlyList<string> Points)
{
    /// <summary>Ce PC demande de l'aide : l'un des sujets d'<see cref="AideFamille"/>, ou vide.</summary>
    public string Appel { get; init; } = "";
    public DateTime? AppelLe { get; init; }

    /// <summary>La réponse qu'il suit, et les gestes qu'il dit faits.</summary>
    public DateTime? AideDu { get; init; }
    public IReadOnlyList<string> GestesFaits { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public string Affiche => Nom.Length > 0 ? Nom : Machine;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool EstCePc => Machine.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
}

public sealed record AvisFamille(string Texte, Niveau Niveau);

/// <summary>
/// Les PC d'une même maison se laissent un résumé dans un dossier qu'ils partagent déjà. Aucun ne commande aux autres,
/// et rien ne passe par Internet. N'importe qui écrit dans ce dossier : ce qui s'y lit n'est ni cru ni suivi, seulement
/// montré, et c'est ici que se décide ce qui est grave.
/// </summary>
public static class PcDeLaFamille
{
    public const string Page = "Sauvegarde › Famille";
    internal const string SousDossier = "Hygie-Famille";
    private const long TailleMaximale = 64 << 10;
    private const int PcMaximum = 50, DisquesMaximum = 26;

    /// <summary>Quatre résumés par jour suffisent : rien ici ne change d'une minute à l'autre.</summary>
    internal static readonly TimeSpan Rythme = TimeSpan.FromHours(6);
    internal static readonly TimeSpan Silence = TimeSpan.FromDays(14), SauvegardeVieille = TimeSpan.FromDays(14);
    private static readonly TimeSpan EntreDeuxAvis = TimeSpan.FromDays(7);
    private const int PartLibre = 10;

    internal static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Les seuls sujets repris d'un autre PC : un texte libre venu du dossier ne s'affiche pas comme une alerte d'Hygie.</summary>
    internal static readonly string[] Sujets = ["Santé des disques", "Protections", "Failles connues", "Lancements", "Windows Update", "Matériel"];

    public static ResumePc Etablir(string nom, IEnumerable<ReglageSauvegarde> sauvegardes, IReadOnlyList<DisquePlein> disques, DerniereVerification? verification, DateTime maintenant)
    {
        var reglees = sauvegardes.Where(s => s.EstChoisie).ToList();
        return new(Environment.MachineName, nom.Trim(), maintenant, disques, reglees.Count > 0, reglees.Max(s => s.Derniere),
            verification is null || verification.EstAncienne(maintenant) ? [] : verification.Points.Where(p => p.Niveau == Niveau.Alerte).Select(p => p.Sujet).Intersect(Sujets).ToList());
    }

    /// <summary>Tel qu'il s'écrira, pour le montrer avant de le déposer.</summary>
    public static string Texte(ResumePc resume) => JsonSerializer.Serialize(resume, Options);

    private static string Fichier(string dossier, string machine) => Path.Combine(dossier, SousDossier, machine + ".json");

    /// <exception cref="IOException">Le dossier ne répond pas, ou refuse l'écriture.</exception>
    public static void Deposer(string dossier, ResumePc resume)
    {
        if (!Volumes.Repond(dossier))
            throw new DirectoryNotFoundException($"{dossier} ne répond pas.");
        var fichier = Fichier(dossier, resume.Machine);
        using var tenu = DossierTenu.Creer(Path.GetDirectoryName(fichier)!);
        DossierDonnees.Ecrire(fichier, Texte(resume));
    }

    /// <summary>Reprend son propre résumé, et rien d'autre.</summary>
    public static void Retirer(string dossier)
    {
        if (Volumes.Repond(dossier) && File.Exists(Fichier(dossier, Environment.MachineName)) && !CheminReel.Supprimer(Fichier(dossier, Environment.MachineName)))
            throw new IOException($"Le résumé de ce PC n'a pas pu être retiré de {dossier}.");
    }

    /// <summary>Les PC qui ont déposé un résumé, celui-ci en tête ; nul si le dossier ne répond pas.</summary>
    public static IReadOnlyList<ResumePc>? Lire(string dossier)
    {
        if (!Volumes.Repond(dossier))
            return null;
        var commun = Path.Combine(dossier, SousDossier);
        if (!Directory.Exists(commun))
            return [];
        return Directory.EnumerateFiles(commun, "*.json").Take(PcMaximum).Select(LireUn).OfType<ResumePc>()
            .OrderByDescending(r => r.EstCePc).ThenBy(r => r.Affiche, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static ResumePc? LireUn(string fichier) => LireFichier<ResumePc>(fichier) is { } r ? Propre(r, Path.GetFileNameWithoutExtension(fichier)) : null;

    internal static T? LireFichier<T>(string fichier) where T : class
    {
        try
        {
            var infos = new FileInfo(fichier);
            // Un lien laissé là mènerait la lecture sur ce PC-ci. Un fichier que OneDrive garde en ligne n'en est pas un.
            if (!infos.Exists || infos.Length > TailleMaximale || CopieSauvegarde.EstUnLien(infos))
                return null;
            return JsonSerializer.Deserialize<T>(File.ReadAllText(fichier), Options);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return null; }
    }

    /// <summary>C'est le nom du fichier qui dit de quel PC il s'agit : deux résumés ne peuvent pas se faire passer l'un pour l'autre.</summary>
    internal static ResumePc Propre(ResumePc r, string machine) => new(Court(machine), Court(r.Nom), r.Date,
        [.. (r.Disques ?? []).Where(d => d is { Total: > 0, Libre: >= 0 } && d.Libre <= d.Total && d.Nom is [>= 'A' and <= 'Z', ':']).Take(DisquesMaximum)],
        r.SauvegardeReglee, r.Sauvegarde, [.. (r.Points ?? []).Where(p => Sujets.Contains(p)).Distinct()])
    {
        Appel = AideFamille.Dire(r.Appel ?? "").Length > 0 ? r.Appel! : "", AppelLe = r.AppelLe, AideDu = r.AideDu, GestesFaits = AideFamille.Connus(r.GestesFaits),
    };

    internal static string Court(string? texte) => string.Concat((texte ?? "").Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).Take(40)).Trim();

    /// <summary>Ce qu'il faut savoir de ce PC, le plus grave d'abord ; une seule ligne rassurante si tout va bien.</summary>
    public static IReadOnlyList<AvisFamille> Juger(ResumePc r, DateTime maintenant)
    {
        var avis = new List<AvisFamille>();
        if (r.Points.Contains("Santé des disques"))
            avis.Add(new("Un disque donne des signes de panne : ses fichiers sont à copier tout de suite.", Niveau.Alerte));
        // L'âge se compte jusqu'au résumé : un PC resté éteint n'a rien de nouveau à copier.
        if (!r.SauvegardeReglee)
            avis.Add(new("Aucune sauvegarde réglée dans Hygie.", Niveau.Alerte));
        else if (r.Sauvegarde is not { } derniere)
            avis.Add(new("Sauvegarde réglée, mais jamais faite.", Niveau.Alerte));
        else if (r.Date - derniere > SauvegardeVieille)
            avis.Add(new($"Plus sauvegardé depuis le {derniere:dd/MM/yyyy}.", Niveau.Alerte));
        avis.AddRange(r.Disques.Where(d => 100.0 * d.Libre / d.Total < PartLibre).Select(d => new AvisFamille($"{d.Nom} presque plein : {FormatTaille.Texte(d.Libre)} libres sur {FormatTaille.Texte(d.Total)}.", Niveau.Alerte)));
        avis.AddRange(r.Points.Where(p => p != "Santé des disques").Select(p => new AvisFamille($"{p} : à voir sur ce PC.", Niveau.Information)));
        if (r.Date > maintenant.AddDays(1))
            avis.Add(new("Son horloge est fausse : la date de son résumé est dans le futur.", Niveau.Information));
        else if (maintenant - r.Date > Silence)
            avis.Add(new($"Pas de nouvelles depuis le {r.Date:dd/MM/yyyy} : il est éteint, ou Hygie n'y tourne plus.", Niveau.Information));
        if (avis.Count == 0)
            avis.Add(new($"Sauvegardé le {r.Sauvegarde:dd/MM/yyyy}, et de la place partout.", Niveau.Bon));
        return avis;
    }

    public static bool DepotDu(ReglageFamille reglage, DateTime maintenant) => reglage.Participe && (reglage.DernierDepot is not { } d || maintenant - d >= Rythme || d > maintenant);

    /// <summary>« PC de Léa : plus sauvegardé depuis le 02/12/2026. », pour les autres PC seulement ; nul s'il n'y a rien à dire ou si c'est trop tôt.</summary>
    public static string? Annoncer(ReglageFamille reglage, IReadOnlyList<ResumePc> pcs, DateTime maintenant)
    {
        if (!reglage.Prevenir || reglage.DernierAvis is { } dit && maintenant - dit < EntreDeuxAvis && dit <= maintenant)
            return null;
        var alertes = pcs.Where(r => !r.EstCePc).Select(r => (Pc: r, Avis: Juger(r, maintenant).FirstOrDefault(a => a.Niveau == Niveau.Alerte))).Where(x => x.Avis is not null).ToList();
        return alertes.Count == 0 ? null : string.Join("\n", alertes.Take(3).Select(x => $"{x.Pc.Affiche} : {x.Avis!.Texte}"));
    }
}
