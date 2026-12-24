using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hygie.App.VuesModeles;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>
/// Outil de développement : <c>Hygie.exe --captures dossier [--sombre|--clair|--contraste] [--attente secondes] [--pages titre,titre] [--taille 900x560] [--espace dossier] [--photos] [--vides] [--verifier] [--demo] [--acces] [--zoom 150] [--langue-essai] [--simple]</c>
/// affiche chaque page hors de l'écran, l'enregistre en PNG et rend 1 si l'une d'elles a levé une erreur.
/// À lancer avec la variable HYGIE_DONNEES pour ne pas lire les vraies données.
/// </summary>
internal static class Captures
{
    public const string Argument = "--captures";
    public const string ArgumentLangue = "--langue";

    public static async Task ProduireAsync(Application application, string dossier, string[] arguments)
    {
        Directory.CreateDirectory(dossier);
        int erreurs = 0;
        var page = "ouverture";
        // Pas de « using » : une erreur peut encore arriver pendant la fermeture. AutoFlush écrit au fur et à mesure.
        var rapport = new StreamWriter(Path.Combine(dossier, "rapport.txt")) { AutoFlush = true };
        application.DispatcherUnhandledException += (_, e) =>
        {
            erreurs++;
            // Une erreur peut arriver après la fermeture du rapport, pendant que la fenêtre se ferme.
            try { rapport.WriteLine($"ERREUR {page} : {e.Exception}"); }
            catch (ObjectDisposedException) { }
            e.Handled = true;
            // Une vue cassée lève à chaque mesure, sans fin.
            if (erreurs == 20)
                Environment.Exit(1);
        };
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Add(
            new System.Diagnostics.TextWriterTraceListener(rapport));
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Switch.Level = System.Diagnostics.SourceLevels.Error;

        Theme.Appliquer(application, arguments.Contains("--sombre") ? true : arguments.Contains("--clair") ? false : null,
            arguments.Contains("--contraste") ? Theme.Contrastes.Exemple : null);
        int i = Array.IndexOf(arguments, "--attente");
        var attente = TimeSpan.FromSeconds(i >= 0 && int.TryParse(arguments[i + 1], out var s) ? s : 4);
        int t = Array.IndexOf(arguments, "--taille");
        var taille = t >= 0 ? arguments[t + 1].Split('x').Select(double.Parse).ToArray() : [1200, 1000];
        int d = Array.IndexOf(arguments, "--espace");
        int z = Array.IndexOf(arguments, "--zoom");
        TailleTexte.Imposee = z >= 0 && int.TryParse(arguments[z + 1], out var zoom) ? zoom : 100;
        // Chaque texte prêt à être traduit s'affiche entre crochets.
        Langue.Essai = arguments.Contains("--langue-essai");
        Langue.Manquants = new();
        // Une image publique ne dit pas à qui est ce PC ; « --entreprise » montre un PC géré.
        Entreprise.NomImpose = arguments.Contains("--entreprise") ? "exemple.fr" : arguments.Contains(Demonstration.Argument) ? "" : null;
        FenetrePrincipale fenetre;
        try
        {
            fenetre = new FenetrePrincipale
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -8000, Top = 0, Width = taille[0], Height = taille[1], ShowInTaskbar = false, ShowActivated = false,
            };
        }
        catch (Exception e)
        {
            rapport.WriteLine($"ERREUR {page} : {e}");
            application.Shutdown(1);
            return;
        }
        fenetre.Show();
        var modele = (FenetrePrincipaleVM)fenetre.DataContext;
        int numero = 0;
        foreach (var lieu in VerificationGenerale.Toutes().Select(v => v.Page).Concat(Hygie.Coeur.Supervision.CatalogueSupervision.Tous.Select(v => v.Page))
            .Append(VeilleVersion.Page).Append(Ronde.Page).Append(Hygie.Coeur.Sauvegarde.CopieSauvegarde.Page).Append(Hygie.Coeur.Securite.Arnaque.Page).Append(Hygie.Coeur.Depannage.DossierAide.Page)
            .Concat(Enumerable.Range(1, 31).SelectMany(c => Hygie.Coeur.Securite.Arnaque.Gestes((Hygie.Coeur.Securite.CasArnaque)c, ["X"])).Concat(Hygie.Coeur.Entretien.Cession.Etapes(Demonstration.Cession(), DateTime.Now))
                .Select(g => g.Lien).Where(l => l.Contains(" › ", StringComparison.Ordinal)))
            .Concat(Hygie.Coeur.Sauvegarde.AideFamille.Gestes.Select(g => g.Lieu)).Concat(["Mises à jour › Pilotes", "Sécurité › Protections", "Programmes › Programmes", Hygie.Coeur.Entretien.VersionWindows.Page])
            .Concat(Demonstration.Arnaque().Traces.Select(t => t.Lien).Where(l => l.Contains(" › ", StringComparison.Ordinal))).Where(l => l.Length > 0 && !modele.Existe(l)).Distinct())
        {
            erreurs++;
            rapport.WriteLine($"ERREUR lien : « {lieu} » ne mène nulle part");
        }
        int f = Array.IndexOf(arguments, "--pages");
        var filtre = f >= 0 && f + 1 < arguments.Length ? arguments[f + 1].Split(',') : null;
        if (arguments.Contains("--simple"))
        {
            // Les gros boutons, puis ce que montre le premier.
            page = "Affichage simple";
            modele.Simplifier(true);
            for (int etape = 1; etape <= 2; etape++)
            {
                await Task.Delay(attente);
                Enregistrer(fenetre, Path.Combine(dossier, $"00 {page} {etape}.png"));
                if (arguments.Contains("--acces"))
                    foreach (var defaut in ControleAcces.Examiner(fenetre, fenetre.Contenu))
                    {
                        erreurs++;
                        rapport.WriteLine($"ERREUR accès {page} {etape} : {defaut}");
                    }
                modele.Simple.VerifierCommande.Execute(null);
            }
            modele.Simplifier(false);
        }
        foreach (var section in modele.Sections)
        {
            // Une partie se demande aussi par son propre nom : ses onglets seuls sont alors montrés.
            var montres = (section is PageReunie reunie && filtre?.Contains(section.Titre) == false ? reunie.Volets.Select((v, rang) => (v, rang)).Where(v => filtre.Contains(v.v.Partie.Titre)).Select(v => v.rang)
                : filtre?.Contains(section.Titre) == false ? [] : Enumerable.Range(0, Math.Max(1, section.Onglets.Count))).ToList();
            if (montres.Count == 0)
                continue;
            page = section.Titre;
            numero++;
            Section? preparee = null;
            foreach (int rang in montres)
            {
                section.Onglet = rang;
                modele.SectionCourante = section;
                if (modele.PartieCourante != preparee)
                {
                    preparee = modele.PartieCourante;
                    await PreparerAsync(preparee);
                }
                await Task.Delay(attente);
                Enregistrer(fenetre, Path.Combine(dossier, $"{numero:00} {page}{(rang == 0 ? "" : $" {rang + 1}")}.png"));
                if (arguments.Contains("--acces"))
                    foreach (var defaut in ControleAcces.Examiner(fenetre, fenetre.Contenu))
                    {
                        erreurs++;
                        rapport.WriteLine($"ERREUR accès {page} {rang + 1} : {defaut}");
                    }
            }
            rapport.WriteLine($"page {page}");
        }
        rapport.WriteLine($"{numero} pages, erreurs : {erreurs}");
        if (Langue.Code != "fr")
            File.WriteAllLines(Path.Combine(dossier, "manquants.txt"), Langue.Manquants.Keys.Where(m => m.Any(char.IsLetter)).Order(StringComparer.Ordinal).Select(m => m.Replace("\n", "\\n")));
        application.Shutdown(erreurs == 0 ? 0 : 1);

        async Task PreparerAsync(Section partie)
        {
            // Analyse sans effet sur le poste : la page vide ne montrerait rien.
            (partie as RegistreVM)?.AnalyserCommande.Execute(null);
            // L'examen lit tout le profil : on attend sa fin plutôt qu'une durée au hasard.
            if (partie is SuggestionsVM suggestions)
            {
                while (suggestions.EnCours)
                    await Task.Delay(500);
                suggestions.Suggestions.FirstOrDefault(x => x.ADesElements)?.BasculerCommande.Execute(null);
            }
            if (arguments.Contains("--verifier"))
                (partie as AccueilVM)?.VerifierCommande.Execute(null);
            if (d >= 0 && partie is EspaceVM espace)
            {
                espace.Racine = arguments[d + 1];
                espace.AnalyserCommande.Execute(null);
                foreach (var (option, commande) in new[] { ("--photos", espace.ChercherPhotosCommande), ("--vides", espace.ChercherVidesCommande) })
                {
                    while (espace.EnCours)
                        await Task.Delay(200);
                    if (arguments.Contains(option))
                        commande.Execute(null);
                }
            }
            if (arguments.Contains(Demonstration.Argument))
                await Demonstration.RemplirAsync(partie);
        }
    }

    private static void Enregistrer(Window fenetre, string fichier)
    {
        var contenu = (FrameworkElement)fenetre.Content;
        double facteur = contenu.LayoutTransform.Value.M11, largeur = contenu.ActualWidth * facteur, hauteur = contenu.ActualHeight * facteur;
        var image = new RenderTargetBitmap((int)largeur, (int)hauteur, 96, 96, PixelFormats.Pbgra32);
        var fond = new DrawingVisual();
        using (var dessin = fond.RenderOpen())
            dessin.DrawRectangle(fenetre.Background, null, new Rect(0, 0, largeur, hauteur));
        image.Render(fond);
        image.Render(contenu);
        var encodeur = new PngBitmapEncoder();
        encodeur.Frames.Add(BitmapFrame.Create(image));
        using var flux = File.Create(fichier);
        encodeur.Save(flux);
    }
}
