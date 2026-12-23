using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hygie.App.VuesModeles;

namespace Hygie.App;

/// <summary>
/// Outil de développement : <c>Hygie.exe --captures dossier [--sombre|--clair|--contraste] [--attente secondes] [--pages titre,titre] [--taille 900x560] [--espace dossier] [--photos] [--vides] [--verifier] [--demo]</c>
/// affiche chaque page hors de l'écran, l'enregistre en PNG et rend 1 si l'une d'elles a levé une erreur.
/// À lancer avec la variable HYGIE_DONNEES pour ne pas lire les vraies données.
/// </summary>
internal static class Captures
{
    public const string Argument = "--captures";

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
        int f = Array.IndexOf(arguments, "--pages");
        var filtre = f >= 0 && f + 1 < arguments.Length ? arguments[f + 1].Split(',') : null;
        foreach (var section in modele.Sections.Where(s => filtre is null || filtre.Contains(s.Titre)))
        {
            page = section.Titre;
            modele.SectionCourante = section;
            // Analyse sans effet sur le poste : la page vide ne montrerait rien.
            (section as RegistreVM)?.AnalyserCommande.Execute(null);
            // L'examen lit tout le profil : on attend sa fin plutôt qu'une durée au hasard.
            if (section is SuggestionsVM suggestions)
            {
                while (suggestions.EnCours)
                    await Task.Delay(500);
                suggestions.Suggestions.FirstOrDefault(x => x.ADesElements)?.BasculerCommande.Execute(null);
            }
            if (arguments.Contains("--verifier"))
                (section as AccueilVM)?.VerifierCommande.Execute(null);
            if (d >= 0 && section is EspaceVM espace)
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
                await Demonstration.RemplirAsync(section);
            await Task.Delay(attente);
            Enregistrer(fenetre, Path.Combine(dossier, $"{++numero:00} {page}.png"));
            if (Descendant<TabControl>(fenetre) is { } onglets)
                for (int o = 1; o < onglets.Items.Count; o++)
                {
                    onglets.SelectedIndex = o;
                    await Task.Delay(attente);
                    Enregistrer(fenetre, Path.Combine(dossier, $"{numero:00} {page} {o + 1}.png"));
                }
            rapport.WriteLine($"page {page}");
        }
        rapport.WriteLine($"{numero} pages, erreurs : {erreurs}");
        application.Shutdown(erreurs == 0 ? 0 : 1);
    }

    private static void Enregistrer(Window fenetre, string fichier)
    {
        var contenu = (FrameworkElement)fenetre.Content;
        var image = new RenderTargetBitmap((int)contenu.ActualWidth, (int)contenu.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var fond = new DrawingVisual();
        using (var dessin = fond.RenderOpen())
            dessin.DrawRectangle(fenetre.Background, null, new Rect(0, 0, contenu.ActualWidth, contenu.ActualHeight));
        image.Render(fond);
        image.Render(contenu);
        var encodeur = new PngBitmapEncoder();
        encodeur.Frames.Add(BitmapFrame.Create(image));
        using var flux = File.Create(fichier);
        encodeur.Save(flux);
    }

    private static T? Descendant<T>(DependencyObject racine) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(racine); i++)
        {
            var enfant = VisualTreeHelper.GetChild(racine, i);
            if (enfant as T is { } trouve || (trouve = Descendant<T>(enfant)!) is not null)
                return trouve;
        }
        return null;
    }
}
