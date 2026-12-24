using System.Globalization;
using System.Text.RegularExpressions;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Rend dans une autre langue une phrase française déjà faite. « Le disque C: est plein à 93 % » se retrouve sous
/// « Le disque {0} est plein à {1} », et ce qui remplit les trous se traduit à son tour. Plusieurs lectures sont souvent
/// possibles : la bonne est celle qui laisse le moins de français. Ce que personne n'a traduit reste tel quel.
/// </summary>
internal sealed partial class Traducteur
{
    /// <param name="Morceaux">Ce qui est écrit entre les trous ; le premier et le dernier peuvent être vides.</param>
    /// <param name="Poids">Lettres écrites : plus il y en a, plus on est sûr de reconnaître la phrase.</param>
    private sealed record Modele(string[] Morceaux, int[] Trous, string Traduction, int Poids, string Repere);

    /// <param name="Reste">Lettres que rien n'a reconnues.</param>
    private readonly record struct Rendu(string Texte, int Reste);

    /// <summary>En dessous, « {0} de {1} » reconnaîtrait le nom d'un fichier.</summary>
    private const int PoidsMinimal = 3, PoidsSur = 12;
    private const int ProfondeurMaximale = 12;

    private readonly Dictionary<string, string> _exacts = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, string> _noms;
    private readonly List<Modele> _modeles;
    /// <summary>Un bout de phrase ajouté selon le cas : « , dont 3 à revoir », « (réseau) ».</summary>
    private readonly List<Modele> _suites;

    /// <param name="noms">Des noms propres à traduire aussi : ceux de la démonstration.</param>
    public Traducteur(IReadOnlyDictionary<string, string> textes, IReadOnlyDictionary<string, string>? noms = null)
    {
        _noms = noms ?? new Dictionary<string, string>();
        var modeles = new List<Modele>();
        var suites = new List<Modele>();
        foreach (var (francais, traduit) in textes.Concat(_noms).Where(t => t.Value.Length > 0))
        {
            _exacts[francais] = traduit;
            var nu = francais.Trim();
            // Un bout de phrase se retrouve aussi sans l'espace qui le lie au suivant.
            if (nu.Length > 0 && nu != francais && !textes.ContainsKey(nu))
                _exacts.TryAdd(nu, traduit.Trim());
            if (Trou().IsMatch(francais))
                modeles.Add(Modeler(nu, traduit.Trim()));
            if (francais.Length > 2 && francais[0] is ' ' or ',' or '.' or ';' or ':' or '(' or '\n')
                suites.Add(Modeler(francais, traduit));
        }
        _modeles = Trier(modeles);
        _suites = Trier(suites);
    }

    private static Modele Modeler(string francais, string traduit)
    {
        var morceaux = Trou().Split(francais);
        return new(morceaux, [.. Trou().Matches(francais).Select(t => int.Parse(t.Value[1..^1], CultureInfo.InvariantCulture))], traduit, morceaux.Sum(m => m.Count(char.IsLetter)), morceaux.MaxBy(m => m.Length)!);
    }

    private static List<Modele> Trier(List<Modele> modeles) => [.. modeles.Where(m => m.Poids >= PoidsMinimal).OrderByDescending(m => m.Poids).ThenByDescending(m => m.Morceaux.Sum(p => p.Length)).ThenBy(m => m.Trous.Length)];

    /// <summary>
    /// Un nom propre garde sa langue : le dossier « Images » ne devient pas « Pictures ». Seule se traduit une phrase mise à la
    /// place d'un nom, « (fichiers à la racine) ».
    /// </summary>
    public string Nommer(string nom) => _noms.TryGetValue(nom, out var traduit) ? traduit
        : nom.Contains(' ') && Traduire(nom, out int reste) is { } phrase && reste * 3 <= Lettres(nom) ? phrase : nom;

    /// <param name="reste">Reçoit ce qui, dans la phrase rendue, est resté en français.</param>
    /// <returns>Nul si rien, dans cette phrase, n'est connu.</returns>
    public string? Traduire(string francais, out int reste)
    {
        var rendu = Rendre(francais, 0, []);
        reste = rendu.Reste;
        // Une description venue de Windows où deux mots seulement se reconnaissent se lit mieux en français.
        return rendu.Reste > 0 && (rendu.Texte == francais || rendu.Reste * 2 > Lettres(francais) && MotOutil().Count(rendu.Texte) > 1) ? null : rendu.Texte;
    }

    public string? Traduire(string francais) => Traduire(francais, out _);

    private static int Lettres(string t) => t.Count(char.IsLetter);

    private Rendu Rendre(string t, int profondeur, Dictionary<string, Rendu> vus)
    {
        if (t.Length == 0)
            return new(t, 0);
        if (vus.TryGetValue(t, out var vu))
            return vu;
        // Le temps de chercher, la phrase vaut ce qu'elle est : une lecture qui y reviendrait ne tourne pas en rond.
        vus[t] = new(t, Lettres(t));
        return vus[t] = Chercher(t, profondeur, vus);
    }

    private Rendu Chercher(string t, int profondeur, Dictionary<string, Rendu> vus)
    {
        if ((Exact(t) ?? Valeur(t)) is { } connu)
            return new(connu, 0);
        var brut = new Rendu(t, Lettres(t));
        if (brut.Reste == 0 || profondeur > ProfondeurMaximale)
            return brut;
        if (char.IsWhiteSpace(t[0]) || char.IsWhiteSpace(t[^1]))
        {
            var nu = t.Trim();
            int debut = t.IndexOf(nu, StringComparison.Ordinal);
            var dedans = Rendre(nu, profondeur + 1, vus);
            return dedans with { Texte = t[..debut] + dedans.Texte + t[(debut + nu.Length)..] };
        }
        if (Entete().Match(t) is { Success: true } entete)
        {
            var suite = Rendre(t[entete.Length..], profondeur + 1, vus);
            return suite with { Texte = entete.Value + suite.Texte };
        }

        // Zéro prend le singulier en français, le pluriel ailleurs.
        if (t.StartsWith("0 ", StringComparison.Ordinal) && Rendre("0 " + string.Join(' ', t[2..].Split(' ').Select(m => m.Length == 0 || m[^1] is 's' or 'x' or 'z' ? m : m + "s")), profondeur + 1, vus) is { Reste: 0 } aucun)
            return aucun;

        // La meilleure lecture ; à égalité, la première trouvée, donc celle du modèle le plus long.
        var mieux = brut;
        foreach (var lecture in Lectures(t, profondeur, vus))
            if (lecture.Reste < mieux.Reste && (mieux = lecture).Reste == 0)
                break;
        return mieux;
    }

    private IEnumerable<Rendu> Lectures(string t, int profondeur, Dictionary<string, Rendu> vus)
    {
        foreach (var phrases in new[] { false, true })
            foreach (var capitale in new[] { false, true })
            {
                var cherche = capitale ? Basculer(t) : t;
                foreach (var m in _modeles)
                    if (cherche.Contains(m.Repere, StringComparison.Ordinal) && Remplir(m, cherche) is { } trous && trous.All(UneSeulePhrase) != phrases && !(m.Poids < PoidsSur && trous.Any(EnProse)))
                    {
                        var ecrit = Ecrire(m, trous, profondeur, vus);
                        yield return capitale ? ecrit with { Texte = Basculer(ecrit.Texte, char.IsUpper(t[0])) } : ecrit;
                    }
            }
        // « 73 programmes installés. » se connaît sans son point, « 3 programmes » sans son nombre.
        if (t[^1] is '.' or '…' or ':')
        {
            var sans = Rendre(t[..^1].TrimEnd(), profondeur + 1, vus);
            yield return sans with { Texte = sans.Texte + t[^1] };
        }
        if (Compte().Match(t) is { Success: true } compte && Exact(t[compte.Length..]) is { } compté)
            yield return new(compte.Value + compté, 0);
        if (Datee().Match(t) is { Success: true } datee && Valeur(t[3..]) is { } jour)
            yield return new(datee.Value switch { "le " => "on ", "Le " => "On ", "du " => "dated ", _ => "Dated " } + jour, 0);
        foreach (var m in _suites)
            if (t.Contains(m.Repere, StringComparison.Ordinal))
                for (int debut = t.LastIndexOf(m.Morceaux[0], StringComparison.Ordinal); debut > 0; debut = t.LastIndexOf(m.Morceaux[0], debut - 1, StringComparison.Ordinal))
                    if (Remplir(m, t[debut..]) is { } trous && trous.All(UneSeulePhrase) && Rendre(t[..debut], profondeur + 1, vus) is var tete && (m.Poids >= PoidsSur || !Inconnue(tete)))
                        yield return Joindre(tete, "", Ecrire(m, trous, profondeur, vus));
        foreach (Match fin in FinDePhrase().Matches(t))
            yield return Joindre(Rendre(t[..(fin.Index + 1)], profondeur + 1, vus), "", Rendre(t[(fin.Index + 1)..], profondeur + 1, vus));
        if (Precision().Match(t) is { Success: true } p)
            yield return Joindre(Joindre(Rendre(p.Groups["nom"].Value, profondeur + 1, vus), " (", Rendre(p.Groups["dedans"].Value, profondeur + 1, vus)), "", new(")", 0));
        foreach (Match lien in Liens().Matches(t))
        {
            var (tete, queue) = (Rendre(t[..lien.Index], profondeur + 1, vus), Rendre(t[(lien.Index + lien.Length)..], profondeur + 1, vus));
            // « Thé et café » est peut-être un nom : il faut qu'un côté au moins soit connu.
            if (lien.Value is " et " or " ou " or " du " or " le " && tete.Reste > 0 && queue.Reste > 0)
                continue;
            yield return Joindre(tete, lien.Value switch { " et " => " and ", " ou " => " or ", " : " => ": ", " ; " => "; ", " du " => ", ", " le " => " on ", var l => l }, queue);
        }
    }

    private static Rendu Joindre(Rendu tete, string lien, Rendu queue) => new(tete.Texte + lien + queue.Texte, tete.Reste + queue.Reste);

    private string? Exact(string t)
    {
        if (_exacts.TryGetValue(t, out var traduit))
            return traduit;
        // La même phrase, mise en tête ou au milieu d'une autre.
        var autre = Basculer(t);
        return autre != t && _exacts.TryGetValue(autre, out traduit) ? Basculer(traduit, char.IsUpper(t[0])) : null;
    }

    private static string Basculer(string t) => char.IsUpper(t[0]) ? char.ToLower(t[0], CultureInfo.InvariantCulture) + t[1..] : char.ToUpper(t[0], CultureInfo.InvariantCulture) + t[1..];

    // « I » et les noms propres gardent leur capitale : on ne sait que la mettre, pas l'ôter à un sigle.
    private static string Basculer(string t, bool capitale) => t.Length == 0 || char.IsUpper(t[0]) == capitale || !capitale && t.Length > 1 && !char.IsLower(t[1]) ? t : Basculer(t);

    /// <summary>
    /// « Vers {0} » attend un nom, pas la suite d'une phrase que personne n'a traduite, ni ce qui suit deux points. Mieux vaut
    /// tout laisser en français que d'en traduire un mot.
    /// </summary>
    private static bool EnProse(string trou) => trou.StartsWith(": ", StringComparison.Ordinal) || trou.Length > 40 && MotOutil().Count(trou) > 2;

    /// <summary>Une phrase restée en français, et non le nom d'un programme.</summary>
    private static bool Inconnue(Rendu r) => r.Reste > 0 && MotOutil().IsMatch(r.Texte);

    private static bool UneSeulePhrase(string trou) => !trou.Contains('\n') && !FinDePhrase().IsMatch(trou);

    /// <summary>Ce qui remplit chaque trou, au plus court ; nul si la phrase n'est pas de ce modèle.</summary>
    private static string[]? Remplir(Modele m, string t)
    {
        if (!t.StartsWith(m.Morceaux[0], StringComparison.Ordinal))
            return null;
        var trous = new string[m.Trous.Length];
        int ici = m.Morceaux[0].Length;
        for (int i = 1; i < m.Morceaux.Length; i++)
        {
            var suivant = m.Morceaux[i];
            int la = i < m.Morceaux.Length - 1 ? t.IndexOf(suivant, ici, StringComparison.Ordinal)
                : t.EndsWith(suivant, StringComparison.Ordinal) ? t.Length - suivant.Length : -1;
            if (la < ici)
                return null;
            trous[i - 1] = t[ici..la];
            ici = la + suivant.Length;
        }
        return ici == t.Length ? trous : null;
    }

    private Rendu Ecrire(Modele m, string[] trous, int profondeur, Dictionary<string, Rendu> vus)
    {
        int reste = 0;
        var parNumero = new Dictionary<int, string>();
        for (int i = 0; i < trous.Length; i++)
        {
            var dedans = Rendre(trous[i], profondeur + 1, vus);
            // « Fournit des droits élevés pour Brave » : ce qui précède « pour » est une phrase, pas un nom.
            if (i == 0 && m.Poids < PoidsSur && m.Morceaux[0].Length == 0 && Inconnue(dedans))
                return new("", int.MaxValue / 2);
            parNumero[m.Trous[i]] = dedans.Texte;
            // Un trou que la traduction laisse tomber n'est pas du français resté là.
            reste += m.Traduction.Contains($"{{{m.Trous[i]}}}", StringComparison.Ordinal) ? dedans.Reste : 0;
        }
        return new(Trou().Replace(m.Traduction, x => parNumero.GetValueOrDefault(int.Parse(x.Value[1..^1], CultureInfo.InvariantCulture), "")), reste);
    }

    // --- Dates, nombres et tailles ---

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR"), En = CultureInfo.GetCultureInfo("en-US");
    private static readonly Dictionary<string, string> Mois = Paires(f => f.MonthNames, f => f.AbbreviatedMonthNames), Jours = Paires(f => f.DayNames, f => f.AbbreviatedDayNames);

    private static Dictionary<string, string> Paires(params Func<DateTimeFormatInfo, string[]>[] listes)
    {
        var paires = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var liste in listes)
            foreach (var (fr, en) in liste(Fr.DateTimeFormat).Zip(liste(En.DateTimeFormat)).Where(p => p.First.Length > 0))
                paires.TryAdd(fr.TrimEnd('.'), en);
        return paires;
    }

    /// <summary>Un nombre, une taille ou une date, seul ; nul pour tout le reste.</summary>
    internal static string? Valeur(string t)
    {
        if (t.Length > 60)
            return null;
        if (Nombre().Match(t) is { Success: true } n)
        {
            var chiffres = n.Groups["n"].Value.Replace('\u202F', ',').Replace('\u00A0', ',');
            if (n.Groups["d"].Success)
                chiffres += "." + n.Groups["d"].Value;
            var unite = n.Groups["u"].Value switch { "octets" => " bytes", "octet" => " byte", "Ko" => " KB", "Mo" => " MB", "Go" => " GB", "To" => " TB", "%" => "%", "" => "", var u => " " + u };
            return n.Groups["s"].Value + chiffres + unite + (n.Groups["r"].Value is " par seconde" ? " per second" : n.Groups["r"].Value);
        }
        if (Chiffree().Match(t) is { Success: true } c && int.Parse(c.Groups["m"].Value, CultureInfo.InvariantCulture) is >= 1 and <= 12 and var mois)
            return $"{c.Groups["j"].Value.TrimStart('0')} {En.DateTimeFormat.AbbreviatedMonthNames[mois - 1]}{(c.Groups["a"].Success ? " " + c.Groups["a"].Value : "")}{(c.Groups["h"].Success ? ", " + c.Groups["h"].Value : "")}";
        if (Mensuelle().Match(t) is { Success: true } l && Mois.TryGetValue(l.Groups["mois"].Value, out var seul))
            return seul + l.Groups["a"].Value;
        if (Ecrite().Match(t) is { Success: true } e && (e.Groups["jour"].Success || e.Groups["mois"].Success)
            && (!e.Groups["jour"].Success || Jours.ContainsKey(e.Groups["jour"].Value)) && (!e.Groups["mois"].Success || Mois.ContainsKey(e.Groups["mois"].Value)))
        {
            var parties = new[] { e.Groups["jour"].Success ? Jours[e.Groups["jour"].Value] : "", e.Groups["j"].Value, e.Groups["mois"].Success ? Mois[e.Groups["mois"].Value] : "", e.Groups["a"].Value };
            var texte = string.Join(' ', parties.Where(p => p.Length > 0)) + (e.Groups["h"].Success ? ", " + e.Groups["h"].Value : "");
            return texte;
        }
        return null;
    }

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Trou();

    [GeneratedRegex(@"[.!?…](?=\s+[\p{Lu}«\d])|\n")]
    private static partial Regex FinDePhrase();

    [GeneratedRegex(@", | et | ou | : | ; | / | × |\s{2,}|\s+·\s+| → | (?:du|le) (?=\d{2}/)")]
    private static partial Regex Liens();

    /// <summary>L'heure ou la puce en tête d'une ligne.</summary>
    [GeneratedRegex(@"^(?:\d{2}:\d{2}, |[-·•]\s+)")]
    private static partial Regex Entete();

    [GeneratedRegex(@"^(?:[LlDd][eu] (?=\d)|[Ll]e (?=\w+di$|dimanche$))")]
    private static partial Regex Datee();

    [GeneratedRegex(@"\b(?:les?|la|des?|du|une?|est|ce|ne|pas|que|qui|votre|ton)\b")]
    private static partial Regex MotOutil();

    [GeneratedRegex(@"^\d{1,3}(?:[\u202F\u00A0]?\d{3})* ")]
    private static partial Regex Compte();

    [GeneratedRegex(@"^(?<nom>[^()]+) \((?<dedans>[^()]+)\)$")]
    private static partial Regex Precision();

    [GeneratedRegex(@"^(?<s>[+\-~≈]? ?)(?<n>\d{1,3}(?:[\u202F\u00A0]\d{3})+|\d+)(?:,(?<d>\d+))?(?:[ \u202F\u00A0](?<u>octets?|[KMGT]o|%|h|min|s|ms|°C|[kMG]?Hz|[MG]b(?:it)?/s))?(?<r>/s| par seconde)?$")]
    private static partial Regex Nombre();

    [GeneratedRegex(@"^(?<mois>[a-zA-Zéû]{3,9})\.?(?<a> \d{4})?$")]
    private static partial Regex Mensuelle();

    [GeneratedRegex(@"^(?<j>\d{2})/(?<m>\d{2})(?:/(?<a>\d{4}))?(?:(?: à)? (?<h>\d{2}:\d{2}(?::\d{2})?))?$")]
    private static partial Regex Chiffree();

    [GeneratedRegex(@"^(?:(?<jour>[a-zA-Zé]{3,8})\.?)?(?: ?(?<j>\d{1,2})(?:er)?)?(?: ?(?<mois>[a-zA-Zéû]{3,9})\.?)?(?: (?<a>\d{4}))?(?:,? (?:à )?(?<h>\d{2}:\d{2}(?::\d{2})?))?$")]
    private static partial Regex Ecrite();
}
