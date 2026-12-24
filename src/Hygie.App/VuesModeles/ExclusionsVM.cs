using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Microsoft.Win32;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Ce que le nettoyage ne touche jamais, dans les Réglages.</summary>
public sealed class ExclusionsVM : ObservableObject
{
    private string? _exclusionSelectionnee;
    private string _message = "";

    public ObservableCollection<string> ListeExclusions { get; } = [];
    public ICommand ExclureDossierCommande { get; }
    public ICommand ExclureFichierCommande { get; }
    public ICommand RetirerExclusionCommande { get; }

    public string Message
    {
        get => _message;
        private set => Changer(ref _message, value);
    }

    public string? ExclusionSelectionnee
    {
        get => _exclusionSelectionnee;
        set => Changer(ref _exclusionSelectionnee, value);
    }

    public ExclusionsVM()
    {
        ExclureDossierCommande = new Commande(() =>
        {
            var dialogue = new OpenFolderDialog { Title = Langue.T("Dossier que le nettoyage ne doit jamais toucher") };
            if (dialogue.ShowDialog() == true)
                Exclure(dialogue.FolderName);
        });
        ExclureFichierCommande = new Commande(() =>
        {
            var dialogue = new OpenFileDialog { Title = Langue.T("Fichier que le nettoyage ne doit jamais toucher") };
            if (dialogue.ShowDialog() == true)
                Exclure(dialogue.FileName);
        });
        RetirerExclusionCommande = new Commande(() =>
        {
            Exclusions.Retirer(ExclusionSelectionnee!);
            ChargerExclusions();
        }, () => ExclusionSelectionnee is not null);
    }

    private void Exclure(string chemin)
    {
        Exclusions.Ajouter(chemin);
        ChargerExclusions();
    }

    public void ChargerExclusions()
    {
        ListeExclusions.Clear();
        Message = "";
        try
        {
            foreach (var e in Exclusions.Lister())
                ListeExclusions.Add(e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"La liste des exclusions ne se lit pas : {e.Message.Trim()}";
        }
    }
}
