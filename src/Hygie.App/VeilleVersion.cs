using System.IO;
using System.Windows;
using System.Windows.Threading;
using Hygie.App.VuesModeles;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>
/// Les nouvelles versions d'Hygie elle-même : cherchées une fois par jour tant qu'elle tourne, puis installées sans clic
/// quand la fenêtre est rangée. Sans droits d'administrateur, ou si ce réglage est coupé, annoncées une seule fois.
/// </summary>
internal static class VeilleVersion
{
    public const string Page = "Mises à jour › Hygie Keeper";

    private static readonly TimeSpan Chaque = TimeSpan.FromHours(24), Regard = TimeSpan.FromMinutes(30);
    private static DispatcherTimer? _minuteur;
    private static bool _cherchee, _enCours, _arrete;

    /// <summary>Version qui attend d'être installée, nulle si Hygie est à jour ou n'a pas encore cherché.</summary>
    public static VersionPubliee? Disponible { get; private set; }

    /// <summary>Levé dans le fil de la fenêtre quand Disponible change.</summary>
    public static event Action? Change;

    public static void Demarrer()
    {
        _arrete = false;
        // Laisse l'ouverture se faire ; ensuite, un regard toutes les demi-heures suffit à tenir le rythme après une veille.
        var minuteur = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _minuteur = minuteur;
        minuteur.Tick += async (_, _) =>
        {
            if (_enCours || _arrete)
                return;
            _enCours = true;
            minuteur.Stop();
            minuteur.Interval = Regard;
            try
            {
                await Task.Run(Ranger);
                DireLeResultat();
                await RonderAsync();
                await InstallerSeuleAsync();
            }
            catch (Exception e) when (e is not OutOfMemoryException) { Suivi.NoterErreur("nouvelle version", e); }
            finally
            {
                _enCours = false;
                if (!_arrete)
                    minuteur.Start();
            }
        };
        minuteur.Start();
    }

    public static void Arreter()
    {
        _arrete = true;
        _minuteur?.Stop();
    }

    private static async Task RonderAsync()
    {
        var preferences = Preferences.Lire();
        // Le résultat ne se garde pas d'un lancement à l'autre (un fichier du profil ne doit pas dire quoi installer) :
        // sans une recherche à chaque ouverture, l'annonce disparaîtrait jusqu'au lendemain.
        // Une horloge reculée ne doit pas faire taire la recherche pour des mois.
        if (!preferences.ChercherVersions || _cherchee && preferences.DerniereRechercheVersion is { } derniere && DateTime.Now - derniere < Chaque && derniere <= DateTime.Now)
            return;
        try
        {
            if (await ChercherAsync() is not { } version || preferences.VersionAnnoncee == version.Version || PeutSInstallerSeule(version))
                return;
            Preferences.Modifier(p => p.VersionAnnoncee = version.Version);
            Notification.Afficher($"{Produit.Nom} {version.Version} est disponible", "Clique ici pour voir ce qui change et l'installer.", Page);
        }
        // Sans connexion, on réessaiera dans une demi-heure : rien à en dire.
        catch (ErreurMiseAJour e) { Suivi.NoterErreur("nouvelle version", e); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Suivi.NoterErreur("nouvelle version", e); }
    }

    private static bool PeutSInstallerSeule(VersionPubliee version) =>
        MiseAJourHygie.PeutSInstallerSeule(version.Version, Preferences.Lire(), Privileges.EstAdministrateur());

    /// <summary>Le moment de se fermer sans que personne le remarque.</summary>
    private static bool PersonneNeRegarde() =>
        Application.Current is App { FenetreVisible: false } && Empechement() is null && !CommandeAsynchrone.UneEnCours
        && !System.Windows.Interop.ComponentDispatcher.IsThreadModal && !Hygie.Coeur.Surveillance.PcLibre.PleinEcran();

    private static async Task InstallerSeuleAsync()
    {
        if (Disponible is not { } version || !PeutSInstallerSeule(version) || !PersonneNeRegarde())
            return;
        try
        {
            await using (var installateur = await new MiseAJourHygie().TelechargerAsync(version, MiseAJourHygie.Depot))
            {
                // Le téléchargement a pris du temps : la fenêtre a pu se rouvrir. On réessaiera dans une demi-heure.
                if (!PersonneNeRegarde())
                    return;
                Preferences.Modifier(p => p.VersionTentee = version.Version);
                MiseAJourHygie.LancerSansFenetre(installateur);
            }
            Suivi.Noter("nouvelle version", $"installateur {version.Version} lancé, sans fenêtre");
            ((App)Application.Current).Quitter();
        }
        catch (Exception e) when (e is ErreurMiseAJour or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Suivi.NoterErreur("nouvelle version", e); }
    }

    /// <summary>Après une installation sans personne : dit qu'elle a eu lieu. Ratée, RonderAsync l'annonce avec son bouton.</summary>
    private static void DireLeResultat()
    {
        if (Preferences.Lire().VersionTentee is not { } tentee || MiseAJourHygie.EstPlusRecente(tentee, Produit.Version))
            return;
        Preferences.Modifier(p => p.VersionTentee = null);
        Notification.Afficher($"{Produit.Nom} {Produit.Version} est installée", "Elle s'est mise à jour toute seule.", Page);
    }

    /// <exception cref="ErreurMiseAJour">La recherche n'a pas abouti.</exception>
    public static async Task<VersionPubliee?> ChercherAsync()
    {
        var version = await new MiseAJourHygie().ChercherAsync(Produit.Version);
        _cherchee = true;
        Suivi.Noter("nouvelle version", version?.Version ?? "aucune");
        Preferences.Modifier(p => p.DerniereRechercheVersion = DateTime.Now);
        Montrer(version);
        return version;
    }

    internal static void Montrer(VersionPubliee? version)
    {
        Disponible = version;
        // « Tout vérifier » cherche hors du fil de la fenêtre, et les pages qui écoutent y touchent.
        if (Application.Current?.Dispatcher is { } fil && !fil.CheckAccess())
            fil.BeginInvoke(() => Change?.Invoke());
        else
            Change?.Invoke();
    }

    /// <summary>Ce qui empêche de fermer Hygie maintenant ; nul, la voie est libre.</summary>
    public static string? Empechement() =>
        RetenueArret.EnCours || Hygie.Coeur.Programmes.PassageMisesAJour.EnCours || PassageAutomatique.EnCours || CommandeAsynchrone.Ouvertes > 1
            ? "Hygie travaille encore : laisse-la finir, puis réessaie." : null;

    /// <summary>Télécharge, vérifie, lance l'installateur et quitte. Ne rend la main que si la mise à jour n'a pas pu partir.</summary>
    public static async Task InstallerAsync(VersionPubliee version, IProgress<double> avance)
    {
        await using (var installateur = await new MiseAJourHygie().TelechargerAsync(version, MiseAJourHygie.Depot, avance))
        {
            // Le téléchargement a pris du temps : un autre travail a pu commencer.
            if (Empechement() is { } raison)
                throw new ErreurMiseAJour(raison);
            // Un clic n'est pas une mise à jour « toute seule ».
            Preferences.Modifier(p => p.VersionTentee = null);
            try { MiseAJourHygie.Lancer(installateur, OuvertureAdministrateur.ArgumentPage, Page); }
            catch (System.ComponentModel.Win32Exception e) { throw new ErreurMiseAJour($"L'installateur n'a pas pu s'ouvrir : {e.Message}", e); }
        }
        Suivi.Noter("nouvelle version", $"installateur {version.Version} lancé");
        ((App)Application.Current).Quitter();
    }

    /// <summary>L'installateur ne peut pas s'effacer lui-même : la version qu'il a posée s'en charge.</summary>
    private static void Ranger()
    {
        try
        {
            if (File.Exists(MiseAJourHygie.Journal))
                Suivi.Noter("nouvelle version", File.ReadAllText(MiseAJourHygie.Journal).Trim());
            MiseAJourHygie.Vider(MiseAJourHygie.Depot);
            // Sans quoi la page Registre proposerait de nettoyer derrière Hygie à chaque mise à jour.
            Hygie.Coeur.Registre.NettoyageRegistre.Oublier(MiseAJourHygie.Depot);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Suivi.NoterErreur("nouvelle version", e); }
    }
}
