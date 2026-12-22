using System.Windows;
using System.Windows.Threading;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>
/// Les logiciels qui ont une version plus récente, relus quatre fois par jour tant qu'Hygie tourne : l'Accueil, les
/// Suggestions et le menu les annoncent sans qu'on ait à ouvrir la page. Rien ne s'installe ici.
/// </summary>
internal static class VeilleLogiciels
{
    private static readonly TimeSpan Regard = TimeSpan.FromMinutes(30);
    private static DispatcherTimer? _minuteur;
    private static DateTime _suivi = DateTime.Now;

    /// <summary>Ceux que l'utilisateur peut mettre à jour ; vide tant que winget n'a pas répondu.</summary>
    public static IReadOnlyList<MiseAJour> Liste => Demonstration.Active ? Demonstration.Logiciels : MisesAJour.Proposees ?? [];

    /// <summary>Vrai dès que winget a répondu une fois : « aucun » veut alors dire quelque chose.</summary>
    public static bool Connue => Demonstration.Active || MisesAJour.Proposees is not null;

    /// <summary>Levé dans le fil de la fenêtre quand la liste ou la version d'Hygie change.</summary>
    public static event Action? Change;

    private static IReadOnlySet<string> _correctifs = new HashSet<string>();

    /// <summary>Identifiants de ceux qui ferment une faille connue ; vide tant que la base de failles n'a pas été prise.</summary>
    private static IReadOnlySet<string> Correctifs => Demonstration.Active ? Corriges(Demonstration.Logiciels, Demonstration.Touches) : _correctifs;

    public static IReadOnlyList<Suggestion> Suggestions() => MisesAJourAttendues.Donner(VeilleVersion.Disponible?.Version, Produit.Version, Liste, Correctifs);

    /// <summary>La ligne de l'Accueil.</summary>
    public static PointVerifie Point => VerificationGenerale.Logiciels(Liste.Count, Liste.Count(l => Correctifs.Contains(l.Id)));

    private static IReadOnlySet<string> Corriges(IReadOnlyList<MiseAJour> liste, IReadOnlyList<LogicielTouche> touches) =>
        liste.Where(l => l.Corrige(touches)).Select(l => l.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>La liste d'abord, aussitôt ; puis ce que la page Sécurité en sait, plus long à lire.</summary>
    private static async Task AnnoncerAsync()
    {
        Change?.Invoke();
        var liste = Liste;
        if (Demonstration.Active || liste.Count == 0)
            return;
        var lectures = new Lectures("logiciels");
        var touches = await Task.Run(() => lectures.Essayer("les failles des logiciels", Touches, []));
        if (lectures.Manquees.Count > 0)
            return;
        var corriges = Corriges(liste, touches);
        if (!ReferenceEquals(liste, Liste) || _correctifs.SetEquals(corriges))
            return;
        _correctifs = corriges;
        Change?.Invoke();
    }

    /// <summary>Ce que la page Sécurité sait, si sa base a été prise ; ses réponses « Ignorer » comptent aussi.</summary>
    internal static IReadOnlyList<LogicielTouche> Touches()
    {
        var source = new BaseFailles();
        try { return source.Etat() is null ? [] : EcartsSecurite.Filtrer(ExamenFailles.Examiner(source).Touches, Preferences.Lire()); }
        // Sans elle, la liste reste bonne.
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException) { Suivi.NoterErreur("failles", e); return []; }
    }

    /// <summary>Ce qui attend en tout, Hygie comprise.</summary>
    public static int Nombre => Liste.Count + (VeilleVersion.Disponible is null ? 0 : 1);

    /// <summary>La liste vient de la page Mises à jour, de « Tout vérifier », de la Sécurité ou d'ici : chaque lecture compte.</summary>
    static VeilleLogiciels()
    {
        MisesAJour.ProposeesChangees += () => Application.Current?.Dispatcher.BeginInvoke(() => _ = AnnoncerAsync());
        VeilleVersion.Change += () => Change?.Invoke();
        // Un logiciel s'est mis à jour sans passer par Hygie : l'annonce ne doit pas rester jusqu'à la prochaine lecture.
        Ronde.Change += () =>
        {
            if (_minuteur is null || Liste.Count == 0 || !Ronde.Journal.Lire(_suivi).Any(e => e.Veilleur == "programmes" && e.Date > _suivi))
                return;
            _suivi = DateTime.Now;
            MisesAJour.Lecture.Oublier();
            _minuteur.Interval = TimeSpan.FromSeconds(20);
        };
    }

    public static void Demarrer()
    {
        // Après la recherche d'une nouvelle Hygie, avant la base de failles.
        _minuteur = new DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
        _minuteur.Tick += async (_, _) =>
        {
            _minuteur.Interval = Regard;
            // winget ne fait qu'une chose à la fois : une installation en cours passe avant.
            if (!Preferences.Lire().ChercherLogiciels || PassageMisesAJour.EnCours || !MisesAJour.Lecture.EstPerimee)
                return;
            try { await MisesAJour.ListerProposeesAsync(); }
            // Sans connexion ou sans winget, la page Mises à jour dit pourquoi ; ici, on réessaie dans une demi-heure.
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { Suivi.NoterErreur("winget", e); }
        };
        _minuteur.Start();
    }

    public static void Arreter() => _minuteur?.Stop();
}
