using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Udpcast.Core;
using Udpcast.Wpf;

namespace Udpcast.Client;

public partial class FenetrePrincipale : Window
{
    private readonly ClientReception _client;
    /// <summary>Carte enregistrée absente au démarrage (réseau pas prêt, adaptateur USB débranché) : gardée tant qu'on n'en choisit pas une autre.</summary>
    private string? _carteAbsente;
    private readonly ObservableCollection<string> _journal = new();

    public FenetrePrincipale()
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
        InitializeComponent();
        Ecran.Ajuster(this, Defilement, Contenu);

        var reglages = Reglages.Charger<ReglagesClient>("client");
        var interfaces = OutilsReseau.Interfaces();
        ChoixInterface.ItemsSource = interfaces;

        _client = new ClientReception
        {
            Interface = Reglages.Retrouver(interfaces, reglages.InterfaceIp),
            Actif = reglages.Actif,
            CodeSalle = reglages.CodeSalle,
        };
        if (!string.IsNullOrWhiteSpace(reglages.InterfaceIp) && _client.Interface.EstAuto)
            _carteAbsente = reglages.InterfaceIp;   // réseau pas prêt au démarrage : le choix est gardé
        if (!string.IsNullOrWhiteSpace(reglages.Dossier)) _client.Dossier = reglages.Dossier;
        _client.Journal += Journaliser;
        if (_carteAbsente != null) Journaliser(L.F("s.carteAbsente", _carteAbsente));
        _client.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ClientReception.Interface)) _carteAbsente = null; };
        DataContext = _client;
        ListeJournal.ItemsSource = _journal;
        Traduction.BrancherChoix(ChoixLangue, () =>
        {
            var itf = _client.Interface;
            ChoixInterface.ItemsSource = OutilsReseau.Interfaces();
            ChoixInterface.SelectedItem = itf;
            Sauver();
        });

        try
        {
            _client.Ouvrir();
        }
        catch (SocketException e)
        {
            // UI-13 : l'en-tête ne doit pas continuer d'afficher « Recherche d'un serveur… » : rien ne sera reçu
            _client.Bloquer(L.F("cl.portOccupe", Constantes.PortAnnonces));
            MessageBox.Show(L.F("k.msgPort", Constantes.PortAnnonces, e.Message), Title,
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Journaliser(string message)
    {
        Dispatcher.InvokeAsync(() =>
        {
            _journal.Add($"{DateTime.Now:HH:mm:ss}  {message}");
            while (_journal.Count > 1000) _journal.RemoveAt(0);
            ListeJournal.ScrollIntoView(_journal[^1]);
        });
    }

    private void ChoisirDossier(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = L.T("k.dossier"), InitialDirectory = _client.Dossier };
        if (dlg.ShowDialog(this) == true) _client.Dossier = dlg.FolderName;
    }

    private void OuvrirDossier(object sender, RoutedEventArgs e)
    {
        System.IO.Directory.CreateDirectory(_client.Dossier);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_client.Dossier}\"") { UseShellExecute = true });
    }

    /// <summary>Double-clic sur une ligne (pas sur la barre de défilement ni dans le vide).</summary>
    private void AfficherFichier(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject o && ItemsControl.ContainerFromElement(ListeHistorique, o) is ListBoxItem)
            AfficherSelection();
    }

    private void AfficherFichierMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FichierRecu f) ListeHistorique.SelectedItem = f;
        AfficherSelection();
    }

    /// <summary>Entrée sur un fichier reçu : même effet que le double-clic (accessible au clavier).</summary>
    private void ToucheHistorique(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        AfficherSelection();
        e.Handled = true;
    }

    private void AfficherSelection()
    {
        if (ListeHistorique.SelectedItem is FichierRecu { Reussi: true } f && System.IO.File.Exists(f.Chemin))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{f.Chemin}\"") { UseShellExecute = true });
    }

    private void Annuler(object sender, RoutedEventArgs e)
    {
        var fichier = _client.Courant;   // celui que l'utilisateur voit au moment de cliquer
        if (fichier != null &&
            MessageBox.Show(L.T("k.msgAnnuler"), Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            _client.Annuler(fichier);
    }

    private void PareFeu(object sender, RoutedEventArgs e)
    {
        bool ok = OutilsReseau.OuvrirPareFeu(Constantes.PortBaseDefaut);
        MessageBox.Show(ok ? L.T("c.parefeuOk") : L.T("c.parefeuKo"),
                        Title, MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void Sauver() => Reglages.Sauver("client", new ReglagesClient
    {
        Langue = L.Langue,
        InterfaceIp = _client.Interface.EstAuto ? _carteAbsente : _client.Interface.Ip.ToString(),
        Dossier = _client.Dossier,
        Actif = _client.Actif,
        CodeSalle = _client.CodeSalle,
    });

    protected override void OnClosing(CancelEventArgs e)
    {
        // Réception en cours, ou fichier reçu qui attend sa vérification : fermer les perdrait
        if ((_client.EnReception || _client.VerificationEnCours) &&
            MessageBox.Show(L.T("k.msgQuitter"), Title,
                            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        Sauver();
        _client.Dispose();
        base.OnClosing(e);
    }
}
