using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <param name="Bilan">Nul si rien n'a été tenté ; <paramref name="Raison"/> dit alors pourquoi.</param>
/// <param name="Absent">Le disque n'est pas branché, ou le dossier du réseau ne répond pas.</param>
public sealed record IssueSauvegarde(BilanSauvegarde? Bilan, string? Raison, bool Absent = false);

/// <summary>Un passage complet : trouver le disque, ne jamais en lancer deux à la fois, copier, noter le bilan.</summary>
public static class PassageSauvegarde
{
    public const string Tache = "Hygie - sauvegarde";
    public const string Argument = "--sauvegarde-auto";

    /// <summary>Partagé par la fenêtre et la tâche planifiée : sans lui, deux copies écriraient les mêmes fichiers.</summary>
    private const string Exclusion = @"Local\Hygie-Sauvegarde";

    /// <summary>Jours sans sauvegarde au-delà desquels la tâche le rappelle, une fois tous les trois jours au plus.</summary>
    public const int JoursAvantRappel = 7;

    /// <summary>Le second endroit est souvent un disque gardé ailleurs, qu'on ne rapporte pas chaque semaine.</summary>
    public const int JoursAvantRappelSecond = 45;

    /// <summary>Répondre « c'est voulu » à un dossier vidé ne vaut pas pour des fichiers pris en otage depuis.</summary>
    internal static PlanSauvegarde Trancher(PlanSauvegarde plan, ReglageSauvegarde reglage, bool voulu) =>
        voulu && (plan.Doute is not { Otage: true } || reglage.AttenteOtage) ? plan : plan.Retenir();

    /// <param name="voulu">On vient de dire que le grand changement est voulu : la copie le suit.</param>
    public static IssueSauvegarde Passer(ReglageSauvegarde reglage, DateTime maintenant, IProgress<AvanceSauvegarde>? avance, CancellationToken jeton, bool voulu = false)
    {
        if (!reglage.EstChoisie)
            return new(null, "aucun disque ni dossier choisi.");
        if (Volumes.Retrouver(reglage.Volume) is not { } lecteur)
            return new(null, reglage.Absence, Absent: true);
        var (bilan, raison) = Seul(() =>
        {
            var plan = CopieSauvegarde.Preparer(reglage.Dossiers, ReglageSauvegarde.Racine(lecteur), jeton);
            plan = Trancher(plan, reglage, voulu);
            var fait = CopieSauvegarde.Executer(plan, maintenant, reglage.JoursVersions, avance, jeton);
            Noter(reglage.Volume, maintenant, fait);
            // Le carnet part avec les copies : le jour où le PC meurt, c'est là qu'on le cherchera.
            if (fait.Arret is null)
            {
                CarnetPc.TenirAJour(plan.Racine, reglage.Dossiers, maintenant, jeton);
                if (reglage.Favoris)
                    Favoris.TenirAJour(plan.Racine, maintenant);
            }
            return fait;
        });
        return new(bilan, raison);
    }

    /// <summary>Relit des copies prises au hasard et en garde le bilan ; nul, avec la raison, si rien n'a pu être relu.</summary>
    public static (BilanControle? Bilan, string? Raison) Controler(ReglageSauvegarde reglage, DateTime maintenant, long octets, IProgress<AvanceSauvegarde>? avance, CancellationToken jeton)
    {
        if (Volumes.Retrouver(reglage.Volume) is not { } lecteur)
            return (null, reglage.Absence);
        return Seul(() =>
        {
            var bilan = ControleSauvegarde.Relire(ReglageSauvegarde.Racine(lecteur), reglage.Dossiers, octets, Random.Shared, avance, jeton);
            Preferences.Modifier(p =>
            {
                if (De(p, reglage.Volume) is { } s && bilan.Lus > 0)
                    (s.DernierControle, s.BilanControle, s.ControleMauvais) = (maintenant, $"{maintenant:dd/MM à HH:mm} : {bilan.Texte}", !bilan.Bon);
            });
            return bilan;
        });
    }

    /// <summary>Fait ce travail si aucune autre Hygie ne touche à la sauvegarde ; sinon, ou s'il échoue, rend la raison.</summary>
    private static (T? Fait, string? Raison) Seul<T>(Func<T> travail) where T : class
    {
        Mutex exclusion;
        try { exclusion = new Mutex(false, Exclusion); }
        // Ouvert par une Hygie en administrateur : l'autre a la main.
        catch (UnauthorizedAccessException) { return (null, "une autre sauvegarde est en cours."); }
        using (exclusion)
        {
            bool tenue;
            try { tenue = exclusion.WaitOne(0); }
            catch (AbandonedMutexException) { tenue = true; }
            if (!tenue)
                return (null, "une autre sauvegarde est en cours.");
            try { return (travail(), null); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Suivi.NoterErreur("sauvegarde", e);
                return (null, e.Message);
            }
            catch (OperationCanceledException) { return (null, "arrêtée à ta demande."); }
            finally { exclusion.ReleaseMutex(); }
        }
    }

    /// <summary>La sauvegarde réglée vers ce volume : elle a pu changer d'endroit, ou être abandonnée, pendant la copie.</summary>
    public static ReglageSauvegarde? De(Preferences p, string volume) => p.Sauvegardes.FirstOrDefault(s => s.Volume.Equals(volume, StringComparison.OrdinalIgnoreCase));

    private static void Noter(string volume, DateTime maintenant, BilanSauvegarde bilan) => Preferences.Modifier(p =>
    {
        if (De(p, volume) is not { } s)
            return;
        // Réglée avant que cette date existe : l'essai annuel se compte à partir de maintenant.
        s.Choisie ??= maintenant;
        // Un passage arrêté en route n'est pas une sauvegarde : l'Accueil continue de la réclamer.
        if (bilan.Arret is null)
        {
            (s.Derniere, s.Incomplete) = (maintenant, !bilan.Complet);
            s.NoterReussite(maintenant);
            (s.Attente, s.AttenteOtage) = (bilan.Doute?.Texte ?? "", bilan.Doute?.Otage ?? false);
        }
        s.DernierBilan = $"{maintenant:dd/MM à HH:mm} : {bilan.Texte}";
    });

    /// <summary>Ce que la tâche dit tout haut : un problème, la toute première copie, ou un long retard. Le reste, l'Accueil le montre.</summary>
    public static string? Annonce(ReglageSauvegarde avant, IssueSauvegarde issue, DateTime maintenant, int jours = JoursAvantRappel)
    {
        // Une copie qui s'arrête est retentée dans l'heure : la même raison ne se répète qu'une fois par jour.
        if (issue.Bilan is { Arret: not null } arretee)
            return avant.DernierRappel is { } dit && maintenant - dit < TimeSpan.FromDays(1) ? null : arretee.Texte;
        // Tant qu'on n'a pas répondu, chaque passage retrouve le même doute.
        if (issue.Bilan is { Doute: { } doute })
            return avant.DernierRappel is { } rappele && maintenant - rappele < TimeSpan.FromDays(1) ? null : $"Un grand changement attend ta réponse. {doute.Texte}";
        if (issue.Bilan is { } b)
            return !b.Complet || avant.Derniere is null ? b.Texte : null;
        return (avant.Derniere ?? avant.Choisie) is { } d && maintenant - d > TimeSpan.FromDays(jours)
            && (avant.DernierRappel is not { } r || maintenant - r > TimeSpan.FromDays(3))
            && issue is { Absent: true, Raison: { } raison }
            ? $"{(avant.Derniere is null ? "Aucune sauvegarde depuis que tu l'as réglée," : "Dernière sauvegarde")} il y a {(maintenant - d).Days} jours : {raison}" : null;
    }

    public static bool EstPlanifiee() => NettoyagePlanifie.Lire(Tache) is not null;

    public static void Planifier(string executable) => NettoyagePlanifie.EnregistrerHoraire(executable, Tache, Argument,
        "Sauvegarde des dossiers personnels choisis dans Hygie. Passe toutes les heures et ne copie que lorsque c'est l'heure et que le disque est branché.");

    public static void Deplanifier() => NettoyagePlanifie.Supprimer(Tache);
}
