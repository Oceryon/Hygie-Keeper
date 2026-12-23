using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;

namespace Hygie.App;

/// <summary>
/// Les onglets d'une partie montrée dans une page réunie : c'est la rangée de la page qui les porte, celle-ci ne se voit
/// ni ne s'entend, et laisse à la page les touches qui passent d'un onglet à l'autre.
/// </summary>
public sealed class OngletsReunis : TabControl
{
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnKeyDown(KeyEventArgs e) { }
}
