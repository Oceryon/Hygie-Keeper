using System.IO;
using System.Windows;
using System.Windows.Threading;
using Hygie.Coeur.Systeme;
using Formulaires = System.Windows.Forms;

namespace Hygie.App;

/// <summary>
/// Icône d'Hygie en bas à droite : ouvrir, lancer le nettoyage, voir le dernier passage et le prochain.
/// Signale une fois par jour et par lecteur un disque presque plein. WPF n'a pas d'icône de zone : celle
/// de Windows Forms, livrée avec .NET, évite tout paquet tiers.
/// </summary>
internal sealed class ZoneNotification : IDisposable
{
    private readonly Formulaires.NotifyIcon _icone;
    private readonly Formulaires.ToolStripMenuItem _dernier = new() { Enabled = false };
    private readonly Formulaires.ToolStripMenuItem _prochain = new() { Enabled = false };
    private readonly Formulaires.ToolStripMenuItem _nettoyer = new("Lancer le nettoyage");
    private readonly DispatcherTimer _disques = new() { Interval = TimeSpan.FromMinutes(30) };
    private readonly Dictionary<string, DateTime> _signales = [];

    public ZoneNotification(Action ouvrir, Action quitter)
    {
        var ouvrirMenu = new Formulaires.ToolStripMenuItem("Ouvrir " + Produit.Nom, null, (_, _) => ouvrir());
        ouvrirMenu.Font = new System.Drawing.Font(System.Drawing.SystemFonts.MenuFont ?? System.Drawing.SystemFonts.DefaultFont, System.Drawing.FontStyle.Bold);
        _nettoyer.Click += async (_, _) => await NettoyerAsync();
        var menu = new Formulaires.ContextMenuStrip();
        menu.Items.AddRange([ouvrirMenu, _nettoyer, new Formulaires.ToolStripSeparator(), _dernier, _prochain,
            new Formulaires.ToolStripSeparator(), new Formulaires.ToolStripMenuItem("Quitter", null, (_, _) => quitter())]);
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
                ouvrir();
        };
        _disques.Tick += (_, _) => VerifierDisques();
        _disques.Start();
        VerifierDisques();
    }

    private void Rafraichir()
    {
        _nettoyer.Enabled = !PassageAutomatique.EnCours;
        _dernier.Text = PassageAutomatique.Dernier();
        _prochain.Text = PassageAutomatique.Prochain();
    }

    private static async Task NettoyerAsync()
    {
        if (!PassageAutomatique.Confirmer())
            return;
        try { await PassageAutomatique.ExecuterAsync(); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or System.ComponentModel.Win32Exception)
        {
            Notification.Afficher("Nettoyage non lancé", e.Message);
        }
    }

    private void VerifierDisques()
    {
        var preferences = Preferences.Lire();
        var pleins = preferences.AlerteDisque ? DisquesPleins.Chercher(preferences.SeuilDisque) : [];
        // 63 caractères au plus pour une infobulle de la zone.
        var texte = pleins.Count == 0 ? Produit.Nom : $"{Produit.Nom} : {pleins[0].Nom} presque plein ({FormatTaille.Texte(pleins[0].Libre)})";
        _icone.Text = texte.Length > 63 ? texte[..63] : texte;
        foreach (var d in pleins.Where(d => !_signales.TryGetValue(d.Nom, out var jour) || jour < DateTime.Today))
        {
            _signales[d.Nom] = DateTime.Today;
            Notification.Afficher($"{d.Nom} est presque plein", $"{FormatTaille.Texte(d.Libre)} libres sur {FormatTaille.Texte(d.Total)}.");
        }
    }

    public void Dispose()
    {
        _disques.Stop();
        _icone.Visible = false;
        _icone.Dispose();
    }
}
