using System.Windows;
using System.Windows.Threading;

namespace Udpcast.Serveur;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Langue enregistrée, appliquée avant l'ouverture de la fenêtre
        Udpcast.Core.L.Definir(Udpcast.Core.Reglages.Charger<Udpcast.Core.ReglagesServeur>("serveur").Langue);
        Udpcast.Wpf.Traduction.Installer();

        // Toute erreur imprévue est affichée au lieu de fermer l'application sans explication
        DispatcherUnhandledException += (_, ev) =>
        {
            MessageBox.Show(ev.Exception.Message, Udpcast.Core.L.T("c.erreurInattendue"), MessageBoxButton.OK, MessageBoxImage.Error);
            ev.Handled = true;
        };
        base.OnStartup(e);
    }
}
