using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Hygie.Coeur.Entretien;

public enum NaturePlantage { Plantage, NeRepondPlus, CoupureBrutale, EcranBleu }

/// <summary>Un plantage tel que Windows l'a noté dans ses journaux.</summary>
/// <param name="Programme">Le programme, ou « Windows » pour un arrêt du système.</param>
/// <param name="Module">Le fichier où le programme s'est arrêté ; pour un écran bleu, le code d'arrêt.</param>
/// <summary>Où mène le geste qui suit le conseil.</summary>
public enum PistePlantage { Aucune, Pilotes, Memoire, WindowsUpdate, Disques, Dossier }

/// <param name="Erreur">Pour un programme .NET, le type de l'erreur qui l'a fait tomber.</param>
public sealed record Plantage(DateTime Date, NaturePlantage Nature, string Programme, string? Module = null, string? Chemin = null, string? Erreur = null);

/// <summary>Les plantages d'un même programme, ou ceux de Windows, réunis.</summary>
public sealed record GroupePlantages(string Programme, NaturePlantage Nature, int Nombre, DateTime Dernier, string? Module, string? Chemin, string Conseil,
    string? Erreur = null, DateTime Premier = default)
{
    /// <summary>Ce qui dit le mieux où il s'est arrêté : l'erreur .NET, sinon le fichier, sinon le code d'arrêt.</summary>
    public string Ou => Erreur ?? Module ?? "";

    /// <summary>Le geste qui suit le conseil : la page des pilotes, l'outil de mémoire, Windows Update, les disques, ou le dossier du programme.</summary>
    public PistePlantage Piste => Plantages.Piste(Nature, Module, Chemin);

    public bool EstWindows => Nature is NaturePlantage.CoupureBrutale or NaturePlantage.EcranBleu;
}

/// <summary>
/// Les plantages du mois, regroupés : programmes qui se ferment brutalement ou ne répondent plus, écrans bleus et
/// coupures brutales de Windows. Lus dans les journaux de Windows, les mêmes que le Moniteur de fiabilité.
/// </summary>
public static partial class Plantages
{
    private const int Maximum = 3000;

    public static IReadOnlyList<Plantage> Lire(DateTime depuis)
    {
        var liste = new List<Plantage>();
        var erreurs = new List<(DateTime Date, string Programme, string Erreur)>();
        var quand = depuis.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
        foreach (var (journal, filtre) in new[]
                 {
                     ("Application", "(Provider[@Name='Application Error'] and EventID=1000) or (Provider[@Name='Application Hang'] and EventID=1002)"),
                     ("System", "(Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41) or (Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001)"),
                     ("Application", "(Provider[@Name='.NET Runtime'] and EventID=1026)"),
                 })
        {
            using var lecteur = new EventLogReader(new EventLogQuery(journal, PathType.LogName, $"*[System[({filtre}) and TimeCreated[@SystemTime > '{quand}']]]"));
            for (int i = 0; i < Maximum && lecteur.ReadEvent() is { } e; i++)
                using (e)
                {
                    var proprietes = e.Properties.Select(p => Convert.ToString(p.Value, CultureInfo.InvariantCulture)?.Trim() ?? "").ToList();
                    if (e.Id == 1026)
                    {
                        if (ErreurDotNet(proprietes.FirstOrDefault() ?? "") is { } erreur)
                            erreurs.Add((e.TimeCreated ?? DateTime.Now, erreur.Programme, erreur.Erreur));
                    }
                    else if (Decrire(e.Id, e.TimeCreated ?? DateTime.Now, proprietes) is { } p)
                        liste.Add(p);
                }
        }
        return Rapprocher(liste, erreurs);
    }

    /// <summary>
    /// .NET note l'erreur d'un programme qui tombe juste avant que Windows ne note le plantage : les deux se rejoignent
    /// par le nom du programme, à quelques secondes près.
    /// </summary>
    internal static IReadOnlyList<Plantage> Rapprocher(IReadOnlyList<Plantage> plantages, IReadOnlyList<(DateTime Date, string Programme, string Erreur)> erreurs) =>
        plantages.Select(p => p.Nature != NaturePlantage.Plantage ? p
            : erreurs.Where(e => e.Programme.Equals(p.Programme, StringComparison.OrdinalIgnoreCase) && Math.Abs((e.Date - p.Date).TotalSeconds) <= 10)
                .OrderBy(e => Math.Abs((e.Date - p.Date).TotalSeconds)).Select(e => e.Erreur).FirstOrDefault() is { } erreur ? p with { Erreur = erreur } : p)
            .ToList();

    /// <summary>« Application: X.exe » et « Exception Info: System.Type: message » dans le texte de .NET Runtime 1026.</summary>
    internal static (string Programme, string Erreur)? ErreurDotNet(string texte)
    {
        var programme = ApplicationDotNet().Match(texte);
        var erreur = ExceptionDotNet().Match(texte);
        return programme.Success && erreur.Success ? (programme.Groups[1].Value.Trim(), erreur.Groups[1].Value) : null;
    }

    /// <summary>
    /// Un événement en plantage. 1000 : nom, version, …, module, …, chemin (rang 10). 1002 : nom. 41 : code d'arrêt en
    /// tête, nul pour une simple coupure. 1001 : le code d'arrêt en texte (« 0x0000009f (…) »).
    /// </summary>
    internal static Plantage? Decrire(int id, DateTime date, IReadOnlyList<string> p)
    {
        string Rang(int i) => i < p.Count ? p[i] : "";
        return id switch
        {
            1000 when Rang(0).Length > 0 => new(date, NaturePlantage.Plantage, Rang(0), Vide(Rang(3)), Vide(Rang(10))),
            1002 when Rang(0).Length > 0 => new(date, NaturePlantage.NeRepondPlus, Rang(0)),
            // Kernel-Power 41 accompagne aussi chaque écran bleu, déjà noté par 1001 : seule la coupure sans code compte.
            41 => ulong.TryParse(Rang(0), out var arret) && arret != 0 ? null : new(date, NaturePlantage.CoupureBrutale, "Windows"),
            1001 => CodeArret().Match(Rang(0)) is { Success: true } m ? new(date, NaturePlantage.EcranBleu, "Windows", "0x" + m.Groups[1].Value.TrimStart('0').ToUpperInvariant().PadLeft(2, '0')) : null,
            _ => null,
        };
    }

    /// <summary>Par programme, et pour Windows par nature : le plus fréquent d'abord.</summary>
    public static IReadOnlyList<GroupePlantages> Regrouper(IEnumerable<Plantage> plantages) =>
        plantages.GroupBy(p => (Programme: p.Programme.ToLowerInvariant(), Windows: p.Nature is NaturePlantage.CoupureBrutale or NaturePlantage.EcranBleu ? p.Nature : NaturePlantage.Plantage))
            .Select(g =>
            {
                var dernier = g.MaxBy(p => p.Date)!;
                var nature = g.Key.Windows != NaturePlantage.Plantage ? g.Key.Windows
                    : g.Count(p => p.Nature == NaturePlantage.NeRepondPlus) > g.Count() / 2 ? NaturePlantage.NeRepondPlus : NaturePlantage.Plantage;
                var module = g.Where(p => p.Module is not null).GroupBy(p => p.Module!, StringComparer.OrdinalIgnoreCase).MaxBy(m => m.Count())?.Key;
                var erreur = g.Where(p => p.Erreur is not null).GroupBy(p => p.Erreur!, StringComparer.Ordinal).MaxBy(m => m.Count())?.Key;
                return new GroupePlantages(dernier.Programme, nature, g.Count(), dernier.Date, module, g.Select(p => p.Chemin).FirstOrDefault(c => c is not null),
                    Conseil(nature, dernier.Programme, module, g.Count()), erreur, g.Min(p => p.Date));
            })
            .OrderByDescending(g => g.Nombre).ThenByDescending(g => g.Dernier)
            .ToList();

    internal static PistePlantage Piste(NaturePlantage nature, string? module, string? chemin) => nature switch
    {
        NaturePlantage.EcranBleu => module?.ToUpperInvariant() switch
        {
            "0X1A" or "0X50" or "0X4E" => PistePlantage.Memoire,
            "0XEF" => PistePlantage.WindowsUpdate,
            "0X154" or "0X7A" or "0X24" => PistePlantage.Disques,
            "0X9F" or "0XD1" or "0XA" or "0X3B" or "0X7E" or "0X1E" or "0XC2" or "0X116" or "0X117" or "0X119" or "0X133" => PistePlantage.Pilotes,
            _ => PistePlantage.Aucune,
        },
        NaturePlantage.CoupureBrutale => PistePlantage.Aucune,
        _ when ModuleEnCause(module) is { } cause && cause.Contains("pilote", StringComparison.Ordinal) => PistePlantage.Pilotes,
        _ => chemin is { Length: > 3 } && Path.IsPathFullyQualified(chemin) ? PistePlantage.Dossier : PistePlantage.Aucune,
    };

    /// <summary>Que faire, d'après la nature et, pour un programme, le fichier où il s'arrête.</summary>
    internal static string Conseil(NaturePlantage nature, string programme, string? module, int nombre)
    {
        var souvent = nombre >= 3;
        return nature switch
        {
            NaturePlantage.CoupureBrutale => "Windows s'est arrêté sans s'éteindre : coupure de courant, appui long sur le bouton, ou PC figé."
                + (souvent ? " Répété, cela vient souvent de l'alimentation, de la chaleur ou de réglages de mémoire trop poussés dans le BIOS (XMP, surcadençage)." : ""),
            NaturePlantage.EcranBleu => Arret(module),
            NaturePlantage.NeRepondPlus => $"{programme} a cessé de répondre, et il a fallu le fermer." + (souvent ? " Mets-le à jour ; s'il travaille sur un disque réseau ou un disque qui s'endort, c'est souvent là." : ""),
            _ => ModuleEnCause(module) is { } cause ? cause
                : souvent ? $"Mets {programme} à jour, ou réinstalle-le. S'il plante toujours, son éditeur a sans doute un correctif ou un rapport de bogue."
                : nombre == 2 ? "Deux fois en un mois : à surveiller. S'il recommence, mets-le à jour."
                : "Un plantage isolé n'appelle rien de particulier.",
        };
    }

    /// <summary>Le module en cause dit souvent mieux que le programme d'où vient le problème.</summary>
    internal static string? ModuleEnCause(string? module) => module?.ToLowerInvariant() switch
    {
        null => null,
        var m when m.StartsWith("amdxx", StringComparison.Ordinal) || m.StartsWith("atig", StringComparison.Ordinal) || m.StartsWith("aticfx", StringComparison.Ordinal) || m.StartsWith("amdvlk", StringComparison.Ordinal) || m.StartsWith("amdihk", StringComparison.Ordinal) =>
            "Il s'arrête dans le pilote graphique AMD : mets-le à jour (page Mises à jour, onglet Pilotes), ou reviens à la version d'avant si le problème date de la dernière.",
        var m when m.StartsWith("nvwgf", StringComparison.Ordinal) || m.StartsWith("nvd3d", StringComparison.Ordinal) || m.StartsWith("nvoglv", StringComparison.Ordinal) || m.StartsWith("nvcuda", StringComparison.Ordinal) =>
            "Il s'arrête dans le pilote graphique NVIDIA : mets-le à jour (page Mises à jour, onglet Pilotes), ou reviens à la version d'avant si le problème date de la dernière.",
        var m when m.StartsWith("igd", StringComparison.Ordinal) || m.StartsWith("igxe", StringComparison.Ordinal) || m.StartsWith("igc", StringComparison.Ordinal) =>
            "Il s'arrête dans le pilote graphique Intel : mets-le à jour (page Mises à jour, onglet Pilotes).",
        "coreclr.dll" or "clr.dll" or "clrjit.dll" => "Il s'arrête dans le moteur .NET : c'est presque toujours le programme lui-même. Mets-le à jour.",
        var m when m.EndsWith(".sys", StringComparison.Ordinal) => "Il s'arrête dans un pilote : mets à jour les pilotes de ton matériel.",
        _ => null,
    };

    /// <summary>Les codes d'arrêt les plus courants, et ce qu'ils désignent le plus souvent.</summary>
    internal static string Arret(string? code) => code?.ToUpperInvariant() switch
    {
        "0X124" => "Erreur matérielle signalée par le processeur : chaleur, alimentation, ou réglages de mémoire et de processeur trop poussés dans le BIOS (XMP, surcadençage). Reviens aux réglages d'origine pour vérifier.",
        "0X9F" => "Un pilote n'a pas répondu à la mise en veille : mets à jour les pilotes, celui de la carte graphique et du réseau d'abord.",
        "0XD1" or "0XA" or "0X3B" or "0X7E" or "0X1E" or "0XC2" => "Un pilote a fait une erreur : mets à jour les pilotes de ton matériel, en commençant par le plus récemment installé.",
        "0X116" or "0X117" or "0X119" => "La carte graphique n'a plus répondu : mets à jour son pilote ; si cela continue, surveille sa température.",
        "0X1A" or "0X50" or "0X4E" => "Souvent la mémoire : reviens aux réglages de mémoire d'origine dans le BIOS, puis lance l'outil « Diagnostic de mémoire Windows ».",
        "0X133" => "Un pilote ou un disque a mis trop longtemps à répondre : mets à jour les pilotes et le microprogramme du SSD.",
        "0X154" or "0X7A" or "0X24" => "Le disque a eu du mal à lire des données : regarde sa santé (page Supervision) et garde une sauvegarde à jour.",
        "0XEF" => "Un processus essentiel de Windows s'est arrêté : « Réparer les fichiers de Windows » (Mises à jour, onglet Windows Update) vérifie ses fichiers.",
        "0X139" => "Une structure interne a été abîmée, souvent par un pilote : mets à jour les pilotes de ton matériel.",
        null => "Écran bleu.",
        var c => $"Écran bleu, code d'arrêt {c.ToLowerInvariant()} : il se cherche tel quel sur le site d'assistance de Microsoft.",
    };

    private static string? Vide(string texte) => texte.Length == 0 ? null : texte;

    [GeneratedRegex(@"0x([0-9a-fA-F]{1,8})")]
    private static partial Regex CodeArret();

    [GeneratedRegex(@"^Application:\s*(.+?)\s*$", RegexOptions.Multiline)]
    private static partial Regex ApplicationDotNet();

    [GeneratedRegex(@"Exception Info:\s*([\w.`]+)")]
    private static partial Regex ExceptionDotNet();
}
