using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

namespace Hygie.Installateur
{
    /// <summary>
    /// Ce que Windows ouvre en administrateur à la place de cet installateur. Celui-ci tourne sur .NET Framework, qui charge
    /// avant la première ligne de code un fichier « .config » posé à côté, ou une bibliothèque nommée par une variable :
    /// dans Téléchargements, n'importe quel programme peut les y mettre d'avance. Le lanceur d'Hygie, lui, est en code natif.
    /// Il vérifie l'empreinte de l'installateur, le recopie dans Program Files et l'y démarre, sans ces variables.
    /// </summary>
    public sealed class Relais : IDisposable
    {
        public const string Argument = "--installer";
        private const string NomLanceur = "Hygie.Lanceur.exe";

        private readonly string _dossier;
        private FileStream? _tenu;

        private Relais(string dossier) => _dossier = dossier;

        public string Lanceur => Path.Combine(_dossier, NomLanceur);

        /// <summary>À faire suivre de ce que l'installateur doit recevoir.</summary>
        public string Arguments { get; private set; } = "";

        /// <summary>Nul si l'archive n'a pas de lanceur : Hygie a été compilée sans les outils C++.</summary>
        /// <param name="parent">Dossier temporaire où tout poser.</param>
        public static Relais? Preparer(Stream archive, byte[] installateur, string parent)
        {
            byte[] lanceur;
            using (var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true))
            {
                var entree = zip.GetEntry(NomLanceur);
                if (entree is null)
                    return null;
                using (var flux = entree.Open())
                    lanceur = Lire(flux);
            }
            var relais = new Relais(Path.Combine(parent, "hygie-installation-" + Guid.NewGuid().ToString("N")));
            try
            {
                Directory.CreateDirectory(relais._dossier);
                // Une copie, car un lecteur réseau peut être invisible d'un programme ouvert en administrateur.
                var copie = Path.Combine(relais._dossier, "Installer-Hygie-Keeper.exe");
                Ecrire(copie, installateur);
                Ecrire(relais.Lanceur, lanceur);
                // Tenu ouvert, puis relu : personne ne peut plus prendre sa place entre la question de Windows et ta réponse.
                relais._tenu = new FileStream(relais.Lanceur, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (!Lire(relais._tenu).SequenceEqual(lanceur))
                    throw new IOException("Un autre programme a changé un fichier de l'installation pendant qu'elle se préparait.");
                relais.Arguments = Argument + " \"" + copie + "\" " + Empreinte(installateur);
                return relais;
            }
            catch
            {
                relais.Dispose();
                throw;
            }
        }

        private static string Empreinte(byte[] octets)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(octets)).Replace("-", "");
        }

        private static void Ecrire(string fichier, byte[] octets)
        {
            using (var flux = new FileStream(fichier, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                flux.Write(octets, 0, octets.Length);
        }

        private static byte[] Lire(Stream flux)
        {
            using (var memoire = new MemoryStream())
            {
                flux.CopyTo(memoire);
                return memoire.ToArray();
            }
        }

        public void Dispose()
        {
            _tenu?.Dispose();
            // Un reste dans le dossier temporaire ne gêne personne.
            try
            {
                foreach (var fichier in Directory.GetFiles(_dossier))
                    File.Delete(fichier);
                Directory.Delete(_dossier);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
    }
}
