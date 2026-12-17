using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Udpcast.Core;
using Udpcast.Wpf;

namespace Udpcast.Serveur;

public partial class FenetrePrincipale : Window
{
    private readonly ServeurDiffusion _serveur;
    private readonly ObservableCollection<string> _journal = new();

    public FenetrePrincipale()
    {
        // Les mises à jour venant des threads réseau sont renvoyées vers le thread de l'interface
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
        InitializeComponent();

        var reglages = Reglages.Charger<ReglagesServeur>("serveur");
        var interfaces = OutilsReseau.Interfaces();
        ChoixInterface.ItemsSource = interfaces;

        _serveur = new ServeurDiffusion
        {
            Interface = Reglages.Retrouver(interfaces, reglages.InterfaceIp),
            PortBase = reglages.PortBase,
            DebitMbits = reglages.DebitMbits,
            AttendreTousLesClients = reglages.AttendreTousLesClients,
            MinRecepteurs = reglages.MinRecepteurs,
            AttenteMax = reglages.AttenteMax,
            FullDuplex = reglages.FullDuplex,
            ModePools = reglages.ModePools,
            TaillePool = reglages.TaillePool,
            AttentePool = reglages.AttentePool,
            Profil = reglages.Profil ?? (reglages.Compression ? ProfilCompression.Rapide : ProfilCompression.Aucune),
            Coeurs = reglages.Coeurs,
            ModeDirect = reglages.ModeDirect,
            CodeSalle = reglages.CodeSalle,
            IgnorerPresents = reglages.IgnorerPresents,
            RendezVousMulticast = reglages.RendezVousMulticast,
        };
        if (reglages.Elements != null)
            foreach (var el in reglages.Elements) _serveur.AjouterFichier(el.Chemin, el.Relatif);
        else
            foreach (var f in reglages.Fichiers) _serveur.AjouterFichier(f);
        _serveur.Journal += Journaliser;
        // La programmation est enregistrée dès qu'elle change (y compris quand elle se déclenche)
        _serveur.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ServeurDiffusion.Programmation)) Dispatcher.InvokeAsync(Sauver);
        };
        DataContext = _serveur;
        ListeJournal.ItemsSource = _journal;
        ChoixProfil.ItemsSource = ServeurDiffusion.Profils;
        Traduction.BrancherChoix(ChoixLangue, () =>
        {
            // Listes dont les libellés sont calculés : rechargées dans la nouvelle langue
            var profil = _serveur.Profil;
            ChoixProfil.ItemsSource = ServeurDiffusion.Profils;
            ChoixProfil.SelectedValue = profil;
            var itf = _serveur.Interface;
            ChoixInterface.ItemsSource = OutilsReseau.Interfaces();
            ChoixInterface.SelectedItem = itf;
            Sauver();
        });

        // « UdpcastServeur.exe --diffuser » : diffuse la liste enregistrée dès l'ouverture
        // (pratique depuis le Planificateur de tâches de Windows)
        if (Environment.GetCommandLineArgs().Any(a => a.Equals("--diffuser", StringComparison.OrdinalIgnoreCase)))
            Loaded += async (_, _) =>
            {
                await Task.Delay(5000);   // laisse aux clients le temps de se signaler
                Journaliser(L.T("s.lancementAuto"));
                await _serveur.DiffuserAsync();
            };

        // Programmation mémorisée : reprise si elle est encore à venir
        ChoixDate.SelectedDate = DateTime.Today;
        ChoixHeure.Text = "22:00";
        if (reglages.Programmation is DateTime prog)
        {
            if (prog > DateTime.Now)
            {
                _serveur.Programmer(prog);
                ChoixDate.SelectedDate = prog.Date;
                ChoixHeure.Text = prog.ToString("HH:mm");
            }
            else
                Journaliser(L.F("s.msgManquee", prog));
        }

        try
        {
            _serveur.Ouvrir();
        }
        catch (SocketException e)
        {
            MessageBox.Show(L.F("s.msgPortOccupe", Constantes.PortEtats, e.Message),
                            Title, MessageBoxButton.OK, MessageBoxImage.Warning);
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

    // ----- Fichiers -----

    private void Ajouter(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = L.T("s.dlgFichiers"),
            Multiselect = true,
            Filter = L.T("s.dlgFiltre"),
        };
        if (dlg.ShowDialog(this) == true)
            foreach (var f in dlg.FileNames) _serveur.AjouterFichier(f);
    }

    private void ChoisirDossier(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = L.T("s.ajouterDossierInfo"), Multiselect = true };
        if (dlg.ShowDialog(this) == true)
            foreach (var d in dlg.FolderNames) AjouterDossier(d);
    }

    private void AjouterDossier(string dossier)
    {
        int n = _serveur.AjouterDossier(dossier);
        Journaliser(L.F("s.dossierAjoute", System.IO.Path.GetFileName(dossier.TrimEnd('\\', '/')), n));
    }

    private void Retirer(object sender, RoutedEventArgs e)
    {
        if (ListeFichiers.SelectedItem is FichierDiffusion f) _serveur.Fichiers.Remove(f);
    }

    private void Vider(object sender, RoutedEventArgs e) => _serveur.Fichiers.Clear();

    private void SurvolDepot(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && _serveur.Inactif ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Deposer(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] chemins) return;
        foreach (var c in chemins)
        {
            if (System.IO.Directory.Exists(c))   // un dossier : tous ses fichiers, arborescence conservée
                AjouterDossier(c);
            else
                _serveur.AjouterFichier(c);
        }
    }

    // ----- Actions -----

    private async void Diffuser(object sender, RoutedEventArgs e)
    {
        if (_serveur.Fichiers.Count == 0)
        {
            MessageBox.Show(L.T("s.msgAjouterAvant"), Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!_serveur.ModePools && _serveur.AttendreTousLesClients && _serveur.NombreClientsEnLigne == 0 &&
            MessageBox.Show(L.T("s.msgAucunClient"),
                            Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        if (_serveur.AutreServeur is string autre &&
            MessageBox.Show(L.F("s.msgAutreServeur", autre),
                            Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        if (string.IsNullOrWhiteSpace(_serveur.CodeSalle) &&
            MessageBox.Show(L.T("s.msgSansCode"),
                            Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        Sauver();
        await _serveur.DiffuserAsync();
        if (_serveur.DernierRapport != null) Journaliser(L.F("s.rapportEnregistre", _serveur.DernierRapport));
    }

    private void DemarrerMaintenant(object sender, RoutedEventArgs e) => _serveur.DemarrerMaintenant();

    private void Programmer(object sender, RoutedEventArgs e)
    {
        string texte = ChoixHeure.Text.Trim().Replace('h', ':').Replace('H', ':');
        if (texte.EndsWith(':')) texte += "00";
        if (ChoixDate.SelectedDate is not DateTime jour ||
            !TimeSpan.TryParseExact(texte, new[] { @"h\:mm", @"hh\:mm" }, null, out var heure))
        {
            MessageBox.Show(L.T("s.msgHeure"), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var quand = jour.Date + heure;
        if (quand <= DateTime.Now)
        {
            MessageBox.Show(L.T("s.msgPassee"), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (_serveur.Fichiers.Count == 0)
        {
            MessageBox.Show(L.T("s.msgAjouterAvant"), Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _serveur.Programmer(quand);
        Sauver();
        MessageBox.Show(L.F("s.msgProgramme", _serveur.ProgrammationTexte),
                        Title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void AnnulerProgrammation(object sender, RoutedEventArgs e)
    {
        _serveur.AnnulerProgrammation();
        Sauver();
    }

    private void OuvrirRapport(object sender, RoutedEventArgs e)
    {
        if (_serveur.DernierRapport is string r && System.IO.File.Exists(r))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(r) { UseShellExecute = true });
    }

    private void OuvrirDossierRapports(object sender, RoutedEventArgs e)
    {
        System.IO.Directory.CreateDirectory(_serveur.DossierRapports);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{_serveur.DossierRapports}\"") { UseShellExecute = true });
    }

    private void Arreter(object sender, RoutedEventArgs e) => _serveur.Arreter();

    private void PareFeu(object sender, RoutedEventArgs e)
    {
        bool ok = OutilsReseau.OuvrirPareFeu(_serveur.PortBase);
        MessageBox.Show(ok ? L.T("c.parefeuOk") : L.T("c.parefeuKo"),
                        Title, MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    // ----- Fermeture -----

    private void Sauver() => Reglages.Sauver("serveur", new ReglagesServeur
    {
        Langue = L.Langue,
        InterfaceIp = _serveur.Interface.EstAuto ? null : _serveur.Interface.Ip.ToString(),
        PortBase = _serveur.PortBase,
        DebitMbits = _serveur.DebitMbits,
        AttendreTousLesClients = _serveur.AttendreTousLesClients,
        MinRecepteurs = _serveur.MinRecepteurs,
        AttenteMax = _serveur.AttenteMax,
        FullDuplex = _serveur.FullDuplex,
        ModePools = _serveur.ModePools,
        TaillePool = _serveur.TaillePool,
        AttentePool = _serveur.AttentePool,
        Profil = _serveur.Profil,
        Coeurs = _serveur.Coeurs,
        ModeDirect = _serveur.ModeDirect,
        CodeSalle = _serveur.CodeSalle,
        IgnorerPresents = _serveur.IgnorerPresents,
        RendezVousMulticast = _serveur.RendezVousMulticast,
        Programmation = _serveur.Programmation,
        Elements = _serveur.Fichiers.Select(f => new ElementEnregistre { Chemin = f.Chemin, Relatif = f.Nom }).ToList(),
    });

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_serveur.EnCours &&
            MessageBox.Show(L.T("s.msgQuitter"), Title,
                            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        Sauver();
        _serveur.Dispose();
        base.OnClosing(e);
    }
}
