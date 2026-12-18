using System.Windows;
using System.Windows.Threading;

namespace Udpcast.Client;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Langue enregistrée, appliquée avant l'ouverture de la fenêtre
        Udpcast.Core.L.Definir(Udpcast.Core.Reglages.Charger<Udpcast.Core.ReglagesClient>("client").Langue);
        Udpcast.Wpf.Traduction.Installer();

        // Toute erreur imprévue est affichée au lieu de fermer l'application sans explication
        DispatcherUnhandledException += (_, ev) =>
        {
            MessageBox.Show(ev.Exception.Message, Udpcast.Core.L.T("c.erreurInattendue"), MessageBoxButton.OK, MessageBoxImage.Error);
            ev.Handled = true;
        };
        base.OnStartup(e);

        // Une seule instance : une deuxième arrêterait l'udp-receiver de la première et enverrait son état sous le
        // même nom de poste. Le second lancement ramène la fenêtre déjà ouverte au premier plan.
        if (!Udpcast.Wpf.InstanceUnique.Prendre("Client"))
        {
            if (!Udpcast.Wpf.InstanceUnique.AutreRamenee)
                MessageBox.Show(Udpcast.Core.L.F("c.dejaOuvertAilleurs", "Udpcast Client"), "Udpcast Client",
                                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        MainWindow = new FenetrePrincipale();
        MainWindow.Show();
    }
}
