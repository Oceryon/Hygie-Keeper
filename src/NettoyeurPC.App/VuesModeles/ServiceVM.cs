using System.ComponentModel;
using System.Windows;
using NettoyeurPC.Coeur.Demarrage;

namespace NettoyeurPC.App.VuesModeles;

public sealed record ChoixDemarrage(TypeDemarrageService Valeur, string Libelle);

public sealed class ServiceVM(ServiceTiers service, bool estAdmin) : ObservableObject
{
    private ServiceTiers _service = service;
    private bool _enCours;

    public static IReadOnlyList<ChoixDemarrage> Choix { get; } =
    [
        new(TypeDemarrageService.Automatique, "Automatique"),
        new(TypeDemarrageService.Manuel, "Manuel (à la demande)"),
        new(TypeDemarrageService.Desactive, "Désactivé"),
    ];

    public string NomAffiche => _service.NomAffiche;
    public string Details => $"{_service.Editeur ?? "Éditeur inconnu"}  ·  {_service.Nom}  ·  {(_service.EnCours ? "en cours d'exécution" : "arrêté")}";
    public string? Description => _service.Description;
    public bool PeutModifier => estAdmin && !_enCours;

    public ChoixDemarrage Demarrage
    {
        get => Choix.First(c => c.Valeur == _service.Demarrage);
        set
        {
            if (value is null || value.Valeur == _service.Demarrage || _enCours)
                return;
            _ = ChangerAsync(value.Valeur);
        }
    }

    private async Task ChangerAsync(TypeDemarrageService demarrage)
    {
        _enCours = true;
        Signaler(nameof(PeutModifier));
        try
        {
            var nom = _service.Nom;
            await Task.Run(() => ServicesTiers.ChangerDemarrage(nom, demarrage));
            _service = _service with { Demarrage = demarrage };
        }
        catch (Win32Exception e)
        {
            MessageBox.Show($"Impossible de modifier le service « {_service.NomAffiche} ».\n\n{e.Message}",
                "Services", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _enCours = false;
            Signaler(nameof(Demarrage));
            Signaler(nameof(PeutModifier));
        }
    }
}
