// Fichier partagé par les deux applications WPF (inclus par lien dans chaque .csproj).
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Udpcast.Wpf;

/// <summary>
/// Texte d'état annoncé par les lecteurs d'écran quand il change (« région active ») :
/// <c>w:Annonce.Active="True"</c> sur un TextBlock. Sans cela, un utilisateur non voyant doit parcourir
/// l'écran pour savoir qu'une diffusion a démarré, qu'un serveur a été trouvé ou qu'une réception est finie.
/// </summary>
public static class Annonce
{
    public static readonly DependencyProperty ActiveProperty = DependencyProperty.RegisterAttached(
        "Active", typeof(bool), typeof(Annonce), new PropertyMetadata(false, Changee));

    public static bool GetActive(DependencyObject o) => (bool)o.GetValue(ActiveProperty);
    public static void SetActive(DependencyObject o, bool valeur) => o.SetValue(ActiveProperty, valeur);

    private static readonly DependencyPropertyDescriptor Texte =
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));

    private static void Changee(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not TextBlock tb || e.NewValue is not true) return;
        AutomationProperties.SetLiveSetting(tb, AutomationLiveSetting.Polite);
        // Changements rapprochés (arrivées en salle d'attente, états successifs) : une seule annonce, celle du texte
        // final, au plus toutes les 2 s ; sinon le lecteur d'écran parle sans arrêt
        var minuterie = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        string? dernier = null;
        minuterie.Tick += (_, _) =>
        {
            minuterie.Stop();
            if (!tb.IsVisible || tb.Text == dernier || string.IsNullOrEmpty(tb.Text)) return;
            dernier = tb.Text;
            (UIElementAutomationPeer.FromElement(tb) ?? UIElementAutomationPeer.CreatePeerForElement(tb))
                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        };
        Texte.AddValueChanged(tb, (_, _) => { if (!minuterie.IsEnabled) minuterie.Start(); });
    }
}
