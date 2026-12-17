using System;
using System.IO;
using System.Linq;
using System.Windows;

namespace Hygie.Installateur
{
    /// <summary>
    /// Installe ou met à jour Hygie. Sans argument, une fenêtre et un bouton ; lancé par Hygie (--mise-a-jour), il
    /// commence tout seul et rend à Hygie les arguments qui suivent.
    /// </summary>
    internal static class Programme
    {
        private const string ArgumentMiseAJour = "--mise-a-jour";

        /// <summary>Pose l'application dans un dossier, sans rien déclarer à Windows : pour les essais.</summary>
        private const string ArgumentEssai = "--essai";

        [STAThread]
        private static int Main(string[] arguments)
        {
            // Dans le dossier Téléchargements, n'importe quelle bibliothèque peut attendre à côté de ce programme :
            // celles de Windows se prennent dans System32.
            SetDefaultDllDirectories(0x800);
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
            }
            catch (Exception e)
            {
                MessageBox.Show(e.Message, "Installation d'Hygie Keeper", MessageBoxButton.OK, MessageBoxImage.Warning);
                return 1;
            }
            bool miseAJour = arguments.Length > 0 && arguments[0] == ArgumentMiseAJour;
            var fenetre = new Fenetre(miseAJour, miseAJour ? arguments.Skip(1).ToArray() : new string[0]);
            new Application().Run(fenetre);
            return fenetre.Reussie ? 0 : 1;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool SetDefaultDllDirectories(uint options);
    }
}
