using System.IO;
using System.Windows;
using Hygie.Coeur.Systeme;
using Formulaires = System.Windows.Forms;

namespace Hygie.App;

/// <summary>
/// Icône d'Hygie en bas à droite : ouvrir, lancer le nettoyage, voir le dernier passage et le prochain, savoir ce
/// que la supervision a vu et la mettre en pause. WPF n'a pas d'icône de zone : celle
/// de Windows Forms, livrée avec .NET, évite tout paquet tiers.
/// </summary>
internal sealed class ZoneNotification : IDisposable
{
    private readonly Formulaires.NotifyIcon _icone;
    private readonly Formulaires.ToolStripMenuItem _dernier = new() { Enabled = false };
    private readonly Formulaires.ToolStripMenuItem _prochain = new() { Enabled = false };
    private readonly Formulaires.ToolStripMenuItem _nettoyer = new(Langue.T("Lancer le nettoyage"));
    private readonly Formulaires.ToolStripMenuItem _evenements = new();
    private readonly Formulaires.ToolStripMenuItem _pause = new();
    private readonly Formulaires.ToolStripMenuItem _version = new();

    public ZoneNotification(Action<string?> ouvrir, Action quitter)
    {
        var ouvrirMenu = new Formulaires.ToolStripMenuItem(Langue.T($"Ouvrir {Produit.Nom}"), null, (_, _) => ouvrir(null));
        ouvrirMenu.Font = new System.Drawing.Font(System.Drawing.SystemFonts.MenuFont ?? System.Drawing.SystemFonts.DefaultFont, System.Drawing.FontStyle.Bold);
        _evenements.Click += (_, _) => ouvrir(Ronde.Page);
        _pause.Click += (_, _) => Ronde.Regler(p => p.SupervisionActive = !p.SupervisionActive);
        _version.Click += (_, _) => ouvrir(VeilleVersion.Page);
        _nettoyer.Click += async (_, _) => await NettoyerAsync();
        var menu = new Formulaires.ContextMenuStrip();
        menu.Items.AddRange([ouvrirMenu, _nettoyer, new Formulaires.ToolStripSeparator(), _evenements, _pause, new Formulaires.ToolStripSeparator(), _dernier, _prochain,
            new Formulaires.ToolStripSeparator(), _version, new Formulaires.ToolStripMenuItem(Langue.T("Quitter"), null, (_, _) => quitter())]);
        menu.Opening += (_, _) => Rafraichir();
        menu.ItemClicked += (_, e) => Suivi.Noter("clic", $"zone de notification : « {e.ClickedItem?.Text} »");

        // Le fichier copié à côté de l'exécutable, comme pour les notifications : la ressource embarquée du
        // même nom n'est pas lisible par GetResourceStream, qui la prend pour ce fichier et rend nul.
        _icone = new Formulaires.NotifyIcon
        {
            Icon = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Ressources", "Hygie.ico"), Formulaires.SystemInformation.SmallIconSize),
            Text = Produit.Nom,
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icone.MouseClick += (_, e) =>
        {
            if (e.Button == Formulaires.MouseButtons.Left)
                ouvrir(null);
        };
        Ronde.Change += Compter;
        Ronde.Vus += Compter;
        Compter();
    }

    private void Rafraichir()
    {
        _nettoyer.Enabled = !PassageAutomatique.EnCours;
        _dernier.Text = Langue.T(PassageAutomatique.Dernier());
        _prochain.Text = Langue.T(PassageAutomatique.Prochain());
        _evenements.Text = Langue.T(Nouveaux() is > 0 and var n ? $"Voir ce qui s'est passé ({n} à regarder)" : "Voir ce qui s'est passé");
        _version.Text = Langue.T(VeilleVersion.Disponible is { } v ? $"Installer Hygie Keeper {v.Version}…" : "Mise à jour d'Hygie Keeper…");
        _pause.Text = Langue.T(Preferences.Lire().SupervisionActive ? "Mettre la supervision en pause" : "Reprendre la supervision");
    }

    private static async Task NettoyerAsync()
    {
        if (!PassageAutomatique.Confirmer())
            return;
        try { await PassageAutomatique.ExecuterAsync(); }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Notification.Afficher("Nettoyage non lancé", e.Message);
        }
    }

    private static int Nouveaux()
    {
        try { return Ronde.Nouveaux().Count; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private void Compter() => _icone.Text = Langue.T(!Preferences.Lire().SupervisionActive ? $"{Produit.Nom} : supervision en pause"
        : Nouveaux() is > 0 and var n ? $"{Produit.Nom} : {Mots.Nombre(n, "événement")} à regarder" : Produit.Nom);

    public void Dispose()
    {
        Ronde.Change -= Compter;
        Ronde.Vus -= Compter;
        _icone.Visible = false;
        _icone.Dispose();
    }
}
