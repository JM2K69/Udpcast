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
    /// <summary>Tout le journal de la session (l'affichage n'en garde que 1000 lignes), écrit sur disque en mode --diffuser.</summary>
    private readonly List<string> _journalComplet = new();

    /// <summary>« UdpcastServeur.exe --diffuser » : lancement sans surveillance (Planificateur de tâches).</summary>
    private readonly bool _automatique =
        Environment.GetCommandLineArgs().Any(a => a.Equals("--diffuser", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Fichiers enregistrés mais introuvables au démarrage (partage pas encore monté, clé USB retirée) :
    /// gardés dans les réglages pour ne pas être perdus à la fermeture.
    /// </summary>
    private readonly List<ElementEnregistre> _introuvables = new();

    /// <summary>Carte enregistrée absente au démarrage (adaptateur USB débranché) : gardée tant qu'on n'en choisit pas une autre.</summary>
    private string? _carteAbsente;
    private bool _ouvertureKo;
    /// <summary>--diffuser : fenêtre fermée à la main (arrêt demandé) / fin écrite, l'application peut se fermer.</summary>
    private bool _arretAuto, _finAuto;
    private DateTime? _programmationSuspendue;

    public FenetrePrincipale()
    {
        // Les mises à jour venant des threads réseau sont renvoyées vers le thread de l'interface
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
        InitializeComponent();
        Ecran.Ajuster(this, Defilement, Contenu);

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
        if (!string.IsNullOrEmpty(reglages.InterfaceIp) && _serveur.Interface.EstAuto)
        {
            _carteAbsente = reglages.InterfaceIp;
            Journaliser(L.F("s.carteAbsente", reglages.InterfaceIp));
        }
        var elements = reglages.Elements ?? reglages.Fichiers.Select(f => new ElementEnregistre { Chemin = f }).ToList();
        foreach (var el in elements)
        {
            if (System.IO.File.Exists(el.Chemin)) _serveur.AjouterFichier(el.Chemin, el.Relatif);
            else
            {
                _introuvables.Add(el);
                Journaliser(L.F("s.fichierIntrouvable", el.Chemin));
            }
        }
        _serveur.Introuvables = _introuvables.Count;
        _serveur.Journal += Journaliser;
        // La programmation est enregistrée dès qu'elle change (y compris quand elle se déclenche)
        _serveur.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ServeurDiffusion.Programmation)) Dispatcher.InvokeAsync(Sauver);
            if (e.PropertyName == nameof(ServeurDiffusion.Interface)) _carteAbsente = null;   // choix fait à la main
        };
        DataContext = _serveur;
        ListeJournal.ItemsSource = _journal;
        ChoixProfil.ItemsSource = ServeurDiffusion.Profils;
        Traduction.NommerElements(ChoixProfil);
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

        // « UdpcastServeur.exe --diffuser » : diffuse la liste enregistrée dès l'ouverture, puis ferme l'application
        // (Planificateur de tâches de Windows : une instance restée ouverte empêcherait le lancement du lendemain)
        if (_automatique)
        {
            _serveur.FinSalleVide = TimeSpan.FromMinutes(10);   // mode pools : personne ne cliquera sur « Arrêter »
            _serveur.DelaiSansRecepteur = TimeSpan.FromMinutes(10);   // postes éteints : udp-sender attendrait sans fin
            Loaded += async (_, _) => await DiffusionAutomatique();
        }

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
            _ouvertureKo = true;
            // Serveur bloqué : la programmation n'aurait jamais lieu ; elle est suspendue (gardée dans les réglages)
            if (_serveur.Programmation is DateTime suspendue)
            {
                _programmationSuspendue = suspendue;
                _serveur.AnnulerProgrammation();
                Journaliser(L.F("s.progSuspendue", suspendue));
            }
            _serveur.Bloquer(L.T("s.serveurBloque"));
            BoutonDiffuser.IsEnabled = false;
            BoutonProgrammer.IsEnabled = false;
            if (_automatique)
                Journaliser(L.F("s.msgPortOccupe", Constantes.PortEtats, e.Message));   // pas de fenêtre bloquante sans surveillance
            else
                MessageBox.Show(L.F("s.msgPortOccupe", Constantes.PortEtats, e.Message),
                                Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// Lancement par --diffuser : diffuse, enregistre le journal à côté des rapports, puis quitte avec un code
    /// lisible par le Planificateur de tâches : 0 = tout envoyé, 1 = diffusion incomplète ou liste vide, 2 = serveur
    /// impossible à démarrer (port déjà utilisé, par exemple par une instance restée ouverte).
    /// </summary>
    private async Task DiffusionAutomatique()
    {
        int code;
        if (_ouvertureKo) code = 2;
        else
        {
            await Task.Delay(5000);   // laisse aux clients le temps de se signaler
            if (_arretAuto) code = 1;   // fenêtre fermée à la main avant le départ
            else
            {
                Journaliser(L.T("s.lancementAuto"));
                try
                {
                    await _serveur.DiffuserAsync();
                    code = _serveur.DerniereDiffusionReussie ? 0 : 1;
                }
                catch (Exception e)
                {
                    Journaliser(L.F("sv.erreurInattendue", e.Message));
                    code = 1;
                }
                // Fichiers de la liste absents au démarrage : la diffusion n'a pas tout envoyé
                if (_introuvables.Count > 0)
                {
                    Journaliser(L.F("s.introuvablesAuto", _introuvables.Count));
                    code = Math.Max(code, 1);
                }
            }
        }
        Journaliser(L.F("s.finAuto", code));
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);   // les lignes en attente sont écrites
        try
        {
            System.IO.Directory.CreateDirectory(_serveur.DossierRapports);
            var fichier = System.IO.Path.Combine(_serveur.DossierRapports, $"journal-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            lock (_journalComplet) System.IO.File.WriteAllLines(fichier, _journalComplet, new System.Text.UTF8Encoding(true));
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { }
        _finAuto = true;
        Application.Current.Shutdown(code);
    }

    /// <summary>Raccourcis : Ctrl+O ajoute des fichiers, Ctrl+Maj+O un dossier, F5 lance la diffusion.</summary>
    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var mod = System.Windows.Input.Keyboard.Modifiers;
        if (e.Key == System.Windows.Input.Key.F5 && mod == 0 && BoutonDiffuser.IsEnabled)
        {
            e.Handled = true;
            Diffuser(this, new RoutedEventArgs());
        }
        // Ctrl+O et Ctrl+Maj+O exactement : AltGr (Ctrl+Alt) sert à taper des caractères sur certains claviers
        else if (e.Key == System.Windows.Input.Key.O && _serveur.Inactif &&
                 (mod == System.Windows.Input.ModifierKeys.Control
                  || mod == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift)))
        {
            e.Handled = true;
            if (mod.HasFlag(System.Windows.Input.ModifierKeys.Shift)) ChoisirDossier(this, new RoutedEventArgs());
            else Ajouter(this, new RoutedEventArgs());
        }
    }

    private void Journaliser(string message)
    {
        Dispatcher.InvokeAsync(() =>
        {
            string ligne = $"{DateTime.Now:HH:mm:ss}  {message}";
            if (_automatique) lock (_journalComplet) _journalComplet.Add(ligne);   // écrit sur disque à la fin ; inutile sinon
            _journal.Add(ligne);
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
        var dlg = new OpenFolderDialog { Title = L.T("s.titreDossier"), Multiselect = true };
        if (dlg.ShowDialog(this) == true)
            foreach (var d in dlg.FolderNames) AjouterDossier(d);
    }

    private void AjouterDossier(string dossier)
    {
        int n = _serveur.AjouterDossier(dossier);
        Journaliser(L.F("s.dossierAjoute", System.IO.Path.GetFileName(dossier.TrimEnd('\\', '/')), n));
    }

    private void RetirerLigne(object sender, RoutedEventArgs e)
    {
        if (_serveur.Inactif && (sender as FrameworkElement)?.DataContext is FichierDiffusion f) _serveur.Fichiers.Remove(f);
    }

    private void ToucheFichiers(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Delete || !_serveur.Inactif || ListeFichiers.SelectedItem is not FichierDiffusion f) return;
        int i = ListeFichiers.SelectedIndex;
        _serveur.Fichiers.Remove(f);
        if (_serveur.Fichiers.Count > 0)
        {
            // la sélection passe au fichier suivant : Suppr plusieurs fois de suite retire plusieurs fichiers
            ListeFichiers.SelectedIndex = Math.Min(i, _serveur.Fichiers.Count - 1);
            (ListeFichiers.ItemContainerGenerator.ContainerFromIndex(ListeFichiers.SelectedIndex) as UIElement)?.Focus();
        }
        e.Handled = true;
    }

    private void Vider(object sender, RoutedEventArgs e)
    {
        int n = _serveur.Fichiers.Count + _introuvables.Count;
        if (n == 0) return;
        string question = L.F("s.msgVider", n) + (_serveur.EstProgramme ? "\n\n" + L.T("s.msgViderProgramme") : "");
        if (MessageBox.Show(question, Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _serveur.Fichiers.Clear();
        _introuvables.Clear();
        _serveur.Introuvables = 0;
    }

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
        InterfaceIp = _serveur.Interface.EstAuto ? _carteAbsente : _serveur.Interface.Ip.ToString(),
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
        Programmation = _serveur.Programmation ?? _programmationSuspendue,
        Elements = _serveur.Fichiers.Select(f => new ElementEnregistre { Chemin = f.Chemin, Relatif = f.Nom })
                                    .Concat(_introuvables.Where(i => !_serveur.Fichiers.Any(f => string.Equals(f.Chemin, i.Chemin, StringComparison.OrdinalIgnoreCase))))
                                    .ToList(),
    });

    private bool _fermetureEnCours, _arretAttendu;

    protected override void OnClosing(CancelEventArgs e)
    {
        // --diffuser fermé à la main : la diffusion s'arrête, puis DiffusionAutomatique écrit le journal et quitte
        // avec le code 1 (fermer directement quittait avec le code 0, sans journal)
        if (_automatique && !_finAuto)
        {
            e.Cancel = true;
            if (_fermetureEnCours ||
                MessageBox.Show(L.T("s.msgQuitter"), Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            _fermetureEnCours = true;
            _arretAuto = true;
            IsEnabled = false;
            Journaliser(L.T("s.arretFermeture"));
            _serveur.Arreter();
            return;
        }
        if (_serveur.EnCours && !_arretAttendu)
        {
            e.Cancel = true;
            if (_fermetureEnCours ||
                MessageBox.Show(L.T("s.msgQuitter"), Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            // Programmation en attente : la question est posée maintenant, avant d'arrêter (posée après, un « Non »
            // laissait la fenêtre désactivée pour toujours)
            if (!ConfirmerAbandonProgrammation()) return;
            _ = FermerApresArret();
            return;
        }
        // La programmation n'a lieu que si l'application reste ouverte : fermer par réflexe l'annulerait sans bruit
        if (!_arretAttendu && !_automatique && !ConfirmerAbandonProgrammation())
        {
            e.Cancel = true;
            return;
        }
        Sauver();
        _serveur.Dispose();
        base.OnClosing(e);
    }

    /// <summary>Vrai s'il n'y a pas de diffusion programmée, ou si l'enseignant accepte de la perdre en fermant.</summary>
    private bool ConfirmerAbandonProgrammation() =>
        _serveur.Programmation is not DateTime prog ||
        MessageBox.Show(L.F("s.msgQuitterProgramme", prog), Title,
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <summary>
    /// Arrête la diffusion et attend qu'elle se termine (rapport de ce qui a été envoyé écrit) avant de fermer :
    /// fermer tout de suite arrêtait l'application avant l'écriture du rapport.
    /// </summary>
    private async Task FermerApresArret()
    {
        _fermetureEnCours = true;
        IsEnabled = false;
        Journaliser(L.T("s.arretFermeture"));
        _serveur.Arreter();
        if (_serveur.DiffusionEnCours is Task t) await Task.WhenAny(t, Task.Delay(TimeSpan.FromSeconds(30)));
        _arretAttendu = true;
        Close();
    }
}
