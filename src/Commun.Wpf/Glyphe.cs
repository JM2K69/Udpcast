// Fichier partagé par les deux applications WPF (inclus par lien dans chaque .csproj).
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Udpcast.Wpf;

/// <summary>
/// Icône (caractère de la police Segoe Fluent Icons) : purement décorative, elle n'apparaît pas dans
/// l'arbre d'accessibilité, où un lecteur d'écran lirait sinon un caractère privé incompréhensible.
/// </summary>
public sealed class Glyphe : TextBlock
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Pair(this);

    private sealed class Pair(Glyphe g) : TextBlockAutomationPeer(g)
    {
        protected override bool IsControlElementCore() => false;
        protected override bool IsContentElementCore() => false;
    }
}
