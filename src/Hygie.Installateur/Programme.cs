using System;
using System.IO;
using System.Linq;
using System.Windows;
using Hygie.Coeur.Systeme;

namespace Hygie.Installateur
{
    /// <summary>
    /// Installe ou met à jour Hygie. Sans argument, une fenêtre et un bouton ; lancé par Hygie (--mise-a-jour), il
    /// commence tout seul et rend à Hygie les arguments qui suivent. Avec --silencieux, ni fenêtre ni question, hormis celle
    /// de Windows pour écrire dans Program Files : c'est ainsi que winget l'appelle.
    /// </summary>
    internal static class Programme
    {
        private const string ArgumentMiseAJour = "--mise-a-jour";

        private const string ArgumentSilencieux = "--silencieux";

        /// <summary>Suivi d'un chemin : où écrire ce qui n'a pas marché, faute de fenêtre pour le dire.</summary>
        private const string ArgumentJournal = "--journal";

        /// <summary>Pose l'application dans un dossier, sans rien déclarer à Windows : pour les essais.</summary>
        private const string ArgumentEssai = "--essai";

        [STAThread]
        private static int Main(string[] arguments)
        {
            // Dans le dossier Téléchargements, n'importe quelle bibliothèque peut attendre à côté de ce programme :
            // celles de Windows se prennent dans System32.
            SetDefaultDllDirectories(0x800);
            // Hygie et winget héritent des variables d'ici : celles qui leur feraient charger du code étranger s'en vont
            // d'abord. La copie en administrateur repasse par ici, car Windows lui redonne les variables de l'utilisateur.
            foreach (var (nom, valeur) in VariablesPiegees.Corriger(Environment.GetEnvironmentVariables().Keys.Cast<string>()))
                Environment.SetEnvironmentVariable(nom, valeur);
            try
            {
                if (arguments.Length >= 2 && arguments[0] == Etapes.ArgumentCopier)
                    return Etapes.CopierIci(arguments[1], arguments.Contains(Etapes.ArgumentAdministrateur));
                if (arguments.Length == 2 && arguments[0] == ArgumentEssai)
                {
                    using (var archive = Etapes.Archive())
                        Pose.Installer(archive, Path.GetFullPath(arguments[1]));
                    return 0;
                }
                if (arguments.Contains(ArgumentSilencieux))
                    return Silencieux(arguments);
            }
            catch (Exception e)
            {
                MessageBox.Show(e.Message, Dit.T("Installation d'Hygie Keeper", "Hygie Keeper installation", "Instalación de Hygie Keeper"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return 1;
            }
            bool miseAJour = arguments.Length > 0 && arguments[0] == ArgumentMiseAJour;
            var fenetre = new Fenetre(miseAJour, miseAJour ? arguments.Skip(1).ToArray() : new string[0]);
            new Application().Run(fenetre);
            return fenetre.Reussie ? 0 : 1;
        }

        private static int Silencieux(string[] arguments)
        {
            int j = Array.IndexOf(arguments, ArgumentJournal);
            var journal = j >= 0 && j + 1 < arguments.Length ? arguments[j + 1] : null;
            var etape = "";
            try
            {
                etape = "version";
                if (Etapes.VersionInstallee() > Etapes.Version)
                    throw new Obstacle("une version plus récente est déjà installée.");
                etape = ".NET 10";
                if (!Etapes.DotNetPresent())
                    Etapes.PoserDotNet();
                etape = "fermeture d'Hygie";
                bool ouverte = Etapes.Fermer();
                etape = "copie";
                // Les droits d'administrateur permanents ne se donnent pas sans que quelqu'un l'ait choisi.
                Etapes.Copier(administrateur: false);
                etape = "déclaration à Windows";
                Etapes.Declarer();
                if (ouverte)
                    Etapes.Ouvrir(new[] { "--zone" });
                Noter("Hygie Keeper " + Etapes.Version + " installée dans " + Etapes.Cible + ".");
                return 0;
            }
            catch (Exception e)
            {
                Noter("Arrêt à l'étape « " + etape + " » : " + e.Message);
                return 1;
            }

            void Noter(string texte)
            {
                if (journal is null)
                    return;
                // Un journal impossible à écrire ne change rien à l'installation.
                try { File.WriteAllText(journal, texte + Environment.NewLine); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) { }
            }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool SetDefaultDllDirectories(uint options);
    }
}
