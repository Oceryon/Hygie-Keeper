using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Hygie pense, écrit et garde tout en français ; la traduction se fait au moment d'afficher, et nulle part ailleurs. Ce
/// qui n'est pas encore traduit s'affiche en français plutôt que de manquer.
/// </summary>
public static class Langue
{
    /// <summary>Les langues offertes, par leur code : le français, puis celles de Langues\*.json.</summary>
    public static IReadOnlyList<(string Code, string Nom)> Offertes { get; } = [("fr", "Français"), ("en", "English"), ("es", "Español")];

    private const int CacheMaximal = 4000;
    private static readonly ConcurrentDictionary<string, string> Cache = new(StringComparer.Ordinal);
    private static Traducteur? _traducteur;

    /// <summary>Faux tant qu'Hygie parle français : il n'y a alors rien à traduire.</summary>
    public static bool Active => _traducteur is not null || Essai;

    public static string Code { get; private set; } = "fr";

    /// <summary>Encadre chaque texte passé par ici : ce qui reste nu à l'écran ne se traduirait pas.</summary>
    public static bool Essai { get; set; }

    /// <summary>Reçoit, pendant les captures, chaque phrase que personne n'a traduite.</summary>
    public static ConcurrentDictionary<string, byte>? Manquants { get; set; }

    /// <summary>Du français vers la langue choisie ; nul, Hygie parle français.</summary>
    /// <param name="noms">Les noms propres de la démonstration, qui se traduisent aussi.</param>
    public static void Choisir(IReadOnlyDictionary<string, string>? textes, IReadOnlyDictionary<string, string>? noms = null, string code = "en")
    {
        (_traducteur, Essai) = (textes is null ? null : new Traducteur(textes, noms, Parler.Pour(code)), false);
        Code = textes is null ? "fr" : code;
        Cache.Clear();
    }

    /// <param name="code">« fr », « en », « es », ou vide pour suivre Windows.</param>
    /// <param name="enPlus">D'autres textes, qui ne valent que cette fois : ceux de la démonstration.</param>
    public static void ChoisirCode(string code, Func<string, Stream?>? enPlus = null)
    {
        code = CodePour(code);
        var textes = code == "fr" ? null : Lire(code);
        using var flux = textes is null ? null : enPlus?.Invoke(code);
        Choisir(textes, flux is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(flux), code);
    }

    /// <summary>La langue qu'un réglage donne sur ce PC : celle de Windows si Hygie la parle, l'anglais sinon.</summary>
    public static string CodePour(string reglage) => CodePour(reglage, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    internal static string CodePour(string reglage, string windows) => Offertes.Any(l => l.Code == reglage) ? reglage : Offertes.Any(l => l.Code == windows) ? windows : "en";

    /// <summary>Les textes d'une langue ; nul si Hygie ne la parle pas.</summary>
    internal static Dictionary<string, string>? Lire(string code)
    {
        using var flux = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Hygie.Langues.{code}.json");
        return flux is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(flux);
    }

    /// <summary>Le nom d'un dossier, d'un programme ou d'un réseau : il ne se traduit pas.</summary>
    public static string Nom(string nom) => _traducteur?.Nommer(nom) ?? T(nom);

    /// <summary>Une phrase française, telle qu'elle allait s'afficher, dans la langue d'Hygie.</summary>
    public static string T(string francais)
    {
        if (Essai)
            return francais.Length == 0 ? francais : $"[{francais}]";
        if (_traducteur is not { } traducteur || francais.Length == 0)
            return francais;
        if (Cache.TryGetValue(francais, out var connu))
            return connu;
        var traduit = traducteur.Traduire(francais, out int reste);
        if (reste > 0)
            Manquants?.TryAdd(traduit is null ? francais : $"{traduit}   <=   {francais}", 0);
        // Une valeur qui change chaque seconde ne doit pas remplir la mémoire.
        if (Cache.Count >= CacheMaximal)
            Cache.Clear();
        return Cache[francais] = traduit ?? francais;
    }
}
