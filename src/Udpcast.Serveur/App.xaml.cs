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

        // Une seule instance : une deuxième n'entendrait aucun poste (port des états déjà pris) et écraserait les
        // réglages de la première en se fermant. Lancement manuel : la fenêtre déjà ouverte revient au premier plan.
        bool automatique = e.Args.Any(a => a.Equals("--diffuser", StringComparison.OrdinalIgnoreCase));
        if (!Udpcast.Wpf.InstanceUnique.Prendre("Serveur", ramenerAutre: !automatique))
        {
            if (automatique) JournalRefus();
            Shutdown(automatique ? 2 : 0);   // 2 = serveur impossible à démarrer (voir README)
            return;
        }
        MainWindow = new FenetrePrincipale();
        MainWindow.Show();
    }

    /// <summary>--diffuser refusé : une trace à côté des rapports, comme pour un lancement automatique normal.</summary>
    private static void JournalRefus()
    {
        try
        {
            var dossier = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Udpcast", "Rapports");   // même dossier que ServeurDiffusion.DossierRapports
            System.IO.Directory.CreateDirectory(dossier);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dossier, $"journal-{DateTime.Now:yyyyMMdd-HHmmss}.txt"),
                                        $"{DateTime.Now:HH:mm:ss}  {Udpcast.Core.L.T("s.dejaOuvert")}\r\n", new System.Text.UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }
}
