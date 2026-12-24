using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Hygie.Installateur
{
    /// <summary>La seule fenêtre : ce qui va se passer, un bouton, où on en est.</summary>
    internal sealed class Fenetre : Window
    {
        // Les couleurs du menu d'Hygie, les mêmes en clair et en sombre (Theme.cs).
        private static readonly Brush Fond = Pinceau("#101A33"), Texte = Pinceau("#E6ECF7"), Discret = Pinceau("#93A4C6"),
            Accent = Pinceau("#2563EB"), Survol = Pinceau("#1B2849"), Alerte = Pinceau("#F5AC5F");

        private readonly bool _miseAJour;
        private readonly string[] _arguments;
        private readonly Version? _avant = Etapes.VersionInstallee();
        private readonly TextBlock _etat = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = Texte };
        private readonly CheckBox _administrateur = new CheckBox { IsChecked = true, Margin = new Thickness(0, 18, 0, 0), Foreground = Texte };
        private readonly ProgressBar _avance = new ProgressBar { IsIndeterminate = true, Height = 4, BorderThickness = new Thickness(0), Background = Survol, Foreground = Accent, Margin = new Thickness(0, 18, 0, 0), Visibility = Visibility.Collapsed };
        private readonly Button _installer, _fermer, _dotnet;
        private bool _occupee, _fermee;

        public bool Reussie { get; private set; }

        public Fenetre(bool miseAJour, string[] arguments)
        {
            _miseAJour = miseAJour;
            _arguments = arguments;
            Title = "Hygie Keeper " + Etapes.Version;
            Width = 560;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Fond;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;
            var icone = new Uri("pack://application:,,,/Hygie.ico");
            Icon = BitmapFrame.Create(icone);

            var titre = new StackPanel { Orientation = Orientation.Horizontal };
            titre.Children.Add(new Image { Source = Grande(icone), Width = 52, Height = 52, Margin = new Thickness(0, 0, 16, 0) });
            var noms = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            noms.Children.Add(new TextBlock { Text = "Hygie Keeper", FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = Texte });
            noms.Children.Add(new TextBlock { Text = _avant is null || _avant == Etapes.Version ? "Version " + Etapes.Version : "Version " + _avant + Dit.T(" vers ", " to ", " a ") + Etapes.Version, Foreground = Discret });
            titre.Children.Add(noms);

            _administrateur.Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = Dit.T("Ouvrir Hygie en administrateur sans que Windows le demande à chaque fois. Certains nettoyages en ont besoin ; se change dans ses Réglages.", "Open Hygie as administrator without Windows asking each time. Some cleanups need it; it can be changed in its Settings.", "Abrir Hygie como administrador sin que Windows lo pregunte cada vez. Algunas limpiezas lo necesitan; se cambia en sus Ajustes."),
            };
            AutomationProperties.SetName(_administrateur, Dit.T("Ouvrir Hygie en administrateur sans que Windows le demande à chaque fois", "Open Hygie as administrator without Windows asking each time", "Abrir Hygie como administrador sin que Windows lo pregunte cada vez"));
            // À la première installation seulement : ensuite, le choix fait dans les Réglages est gardé.
            _administrateur.Visibility = _avant is null ? Visibility.Visible : Visibility.Collapsed;

            _installer = Bouton(_avant is null ? Dit.T("Installer", "Install", "Instalar") : _avant < Etapes.Version ? Dit.T("Mettre à jour", "Update", "Actualizar") : Dit.T("Réinstaller", "Reinstall", "Reinstalar"), Accent);
            _installer.IsDefault = true;
            _installer.Click += async (_, __) => await ExecuterAsync();
            _fermer = Bouton(Dit.T("Annuler", "Cancel", "Cancelar"), Survol);
            _fermer.IsCancel = true;
            _fermer.Click += (_, __) => Close();
            _dotnet = Bouton(Dit.T("Page de Microsoft", "Microsoft page", "Página de Microsoft"), Survol);
            _dotnet.Visibility = Visibility.Collapsed;
            _dotnet.Click += (_, __) => Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), Etapes.PageDotNet) { UseShellExecute = false })?.Dispose();
            var boutons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 26, 0, 0) };
            boutons.Children.Add(_dotnet);
            boutons.Children.Add(_fermer);
            boutons.Children.Add(_installer);

            AutomationProperties.SetLiveSetting(_etat, AutomationLiveSetting.Polite);
            AutomationProperties.SetName(_avance, Dit.T("Avancement", "Progress", "Avance"));
            var page = new StackPanel { Margin = new Thickness(30, 28, 30, 26) };
            page.Children.Add(titre);
            page.Children.Add(new Border { Height = 24 });
            page.Children.Add(_etat);
            page.Children.Add(_administrateur);
            page.Children.Add(_avance);
            page.Children.Add(boutons);
            Content = page;

            _etat.Text = Annonce();
            Closing += (_, e) => e.Cancel = _occupee;
            // Abandonnée après avoir fermé Hygie : celle d'avant est toujours là, on la rouvre.
            Closed += (_, __) =>
            {
                if (!Reussie && (_fermee || _miseAJour) && Etapes.VersionInstallee() != null)
                    Etapes.Ouvrir(_arguments);
            };
            if (miseAJour)
                Loaded += async (_, __) => await ExecuterAsync();
        }

        private string Annonce()
        {
            var dotnet = Etapes.DotNetPresent() ? "" : Dit.T("\n\nIl manque .NET 10, le moteur gratuit de Microsoft dont Hygie a besoin : il sera installé d'abord.", "\n\n.NET 10, the free Microsoft engine Hygie needs, is missing: it will be installed first.", "\n\nFalta .NET 10, el motor gratuito de Microsoft que Hygie necesita: se instalará primero.");
            var accord = Etapes.EstAdministrateur() ? "" : Dit.T(" Windows te demandera ton accord pour écrire dans ", " Windows will ask for your approval to write to ", " Windows te pedirá permiso para escribir en ") + Etapes.Cible + ".";
            if (_avant is null)
                return Dit.T("Hygie nettoie, range et surveille ce PC. Gratuite et libre, elle n'envoie rien de ce qu'elle y voit.", "Hygie cleans, tidies and watches over this PC. Free and open source, it sends nothing of what it sees there.", "Hygie limpia, ordena y vigila este PC. Gratuita y libre, no envía nada de lo que ve en él.") + accord + dotnet;
            if (_avant > Etapes.Version)
                return Dit.T("Une version plus récente est déjà installée. Continuer te ferait revenir en arrière.", "A newer version is already installed. Continuing would take you back to an older one.", "Ya hay instalada una versión más reciente. Continuar te haría volver atrás.") + dotnet;
            return Dit.T("Hygie se ferme, change de version et se rouvre. Tes réglages et ton historique sont gardés.", "Hygie closes, changes version and reopens. Your settings and history are kept.", "Hygie se cierra, cambia de versión y se vuelve a abrir. Tus ajustes y tu historial se conservan.") + accord + dotnet;
        }

        private async Task ExecuterAsync()
        {
            _occupee = true;
            _installer.IsEnabled = _fermer.IsEnabled = _administrateur.IsEnabled = false;
            _dotnet.Visibility = Visibility.Collapsed;
            _avance.Visibility = Visibility.Visible;
            _etat.Foreground = Texte;
            bool administrateur = _avant is null && _administrateur.IsChecked == true, droits = true;
            string? obstacle = null;
            try
            {
                if (!Etapes.DotNetPresent())
                {
                    _etat.Text = Dit.T("Installation de .NET 10 par Microsoft. Windows peut demander ton accord…", "Microsoft is installing .NET 10. Windows may ask for your approval…", "Microsoft está instalando .NET 10. Windows puede pedirte permiso…");
                    await Task.Run(() => Etapes.PoserDotNet());
                }
                _etat.Text = Dit.T("Fermeture d'Hygie…", "Closing Hygie…", "Cerrando Hygie…");
                _fermee |= await Task.Run(() => Etapes.Fermer());
                _etat.Text = Etapes.EstAdministrateur() ? Dit.T("Copie de la nouvelle version…", "Copying the new version…", "Copiando la nueva versión…")
                    : Dit.T("Windows te demande ton accord. Rien à l'écran ? Regarde si un bouclier clignote dans la barre des tâches.", "Windows is asking for your approval. Nothing on screen? See whether a shield is flashing in the taskbar.", "Windows te pide permiso. ¿No ves nada en la pantalla? Mira si parpadea un escudo en la barra de tareas.");
                droits = await Task.Run(() => Etapes.Copier(administrateur));
                _etat.Text = Dit.T("Derniers réglages…", "Finishing up…", "Últimos ajustes…");
                await Task.Run(() => Etapes.Declarer());
            }
            catch (Obstacle e) { obstacle = e.Message; }
            catch (Exception e) { obstacle = Dit.T("L'installation s'est arrêtée : ", "The installation stopped: ", "La instalación se ha detenido: ") + e.Message; }
            _occupee = false;
            if (obstacle is null)
            {
                Reussie = true;
                if (!droits)
                    MessageBox.Show(this, Dit.T("Hygie est installée, mais s'ouvrira avec des droits ordinaires. Tu peux changer cela dans ses Réglages.", "Hygie is installed, but will open with ordinary rights. You can change this in its Settings.", "Hygie está instalada, pero se abrirá con permisos normales. Puedes cambiarlo en sus Ajustes."), Title, MessageBoxButton.OK, MessageBoxImage.Information);
                Etapes.Ouvrir(_arguments);
                Close();
                return;
            }
            _etat.Text = obstacle;
            _etat.Foreground = Alerte;
            _avance.Visibility = Visibility.Collapsed;
            _dotnet.Visibility = Etapes.DotNetPresent() ? Visibility.Collapsed : Visibility.Visible;
            _installer.Content = Dit.T("Réessayer", "Try again", "Reintentar");
            _fermer.Content = Dit.T("Fermer", "Close", "Cerrar");
            _installer.IsEnabled = _fermer.IsEnabled = _administrateur.IsEnabled = true;
            Activate();
        }

        private static Button Bouton(string texte, Brush fond)
        {
            var cadre = new FrameworkElementFactory(typeof(Border));
            cadre.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            cadre.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            cadre.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var contenu = new FrameworkElementFactory(typeof(ContentPresenter));
            contenu.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cadre.AppendChild(contenu);
            var gabarit = new ControlTemplate(typeof(Button)) { VisualTree = cadre };
            foreach (var (propriete, valeur, opacite) in new[] { (IsMouseOverProperty, true, 0.85), (IsEnabledProperty, false, 0.45) })
            {
                var declencheur = new Trigger { Property = propriete, Value = valeur };
                declencheur.Setters.Add(new Setter(OpacityProperty, opacite));
                gabarit.Triggers.Add(declencheur);
            }
            var focus = new FrameworkElementFactory(typeof(Rectangle));
            focus.SetValue(Shape.StrokeProperty, Texte);
            focus.SetValue(Shape.StrokeThicknessProperty, 2.0);
            focus.SetValue(Rectangle.RadiusXProperty, 9.0);
            focus.SetValue(Rectangle.RadiusYProperty, 9.0);
            focus.SetValue(MarginProperty, new Thickness(-3));
            var style = new Style(typeof(Control));
            style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Control)) { VisualTree = focus }));
            return new Button
            {
                Content = texte, Template = gabarit, Background = fond, Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(20, 9, 20, 10), Margin = new Thickness(10, 0, 0, 0), FocusVisualStyle = style,
            };
        }

        private static ImageSource Grande(Uri icone)
        {
            var images = BitmapDecoder.Create(icone, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
            BitmapFrame choisie = images[0];
            foreach (var image in images)
                if (image.PixelWidth > choisie.PixelWidth)
                    choisie = image;
            return choisie;
        }

        private static Brush Pinceau(string couleur)
        {
            var pinceau = new SolidColorBrush((Color)ColorConverter.ConvertFromString(couleur));
            pinceau.Freeze();
            return pinceau;
        }
    }
}
