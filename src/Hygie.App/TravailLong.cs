using System.ComponentModel;
using System.IO;

namespace Hygie.App;

/// <summary>Un outil de Windows qui travaille de longues minutes sans fenêtre : son avancement et sa conclusion s'écrivent sur la page.</summary>
internal static class TravailLong
{
    /// <param name="debut">Ce qui se passe ; l'avancement s'écrit à la suite.</param>
    /// <param name="echec">Début de la phrase quand l'outil n'a pas pu finir.</param>
    public static async Task ExecuterAsync(string debut, string echec, Action<string> montrer, Func<IProgress<string>, Task<string>> travail)
    {
        montrer(debut);
        // Un dernier pourcentage peut arriver après la fin.
        bool fini = false;
        var avance = new Progress<string>(a =>
        {
            if (!fini)
                montrer($"{debut} {a}");
        });
        // Éteindre le PC au milieu laisse le travail à refaire : Windows pose la question.
        using var retenue = RetenueArret.Poser("Hygie fait travailler un outil de Windows : mieux vaut le laisser finir.");
        string message;
        try { message = await travail(avance); }
        catch (Exception e) when (e is TimeoutException or InvalidOperationException or Win32Exception or IOException) { message = $"{echec} : {e.Message.Trim()}"; }
        fini = true;
        montrer(message);
    }
}
