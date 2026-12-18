using System.Collections.ObjectModel;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using static Udpcast.Core.OutilsReseau;

namespace Udpcast.Core;

/// <summary>
/// Logique du client : écoute les annonces du serveur, lance udp-receiver pour chaque fichier
/// annoncé, écrit le fichier reçu (en le décompressant si besoin et en calculant son empreinte
/// SHA-256 au passage), puis renvoie son état au serveur une fois par seconde.
/// </summary>
public sealed class ClientReception : Observable, IDisposable
{
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly CancellationTokenSource _fermeture = new();
    private UdpClient? _ecoute;
    private readonly UdpClient _envoiEtats = new(AddressFamily.InterNetwork);
    private IPEndPoint? _serveur;
    private (string Session, int Index) _dernierTraite = ("", -1);
    private ProcessusUdpcast? _recepteur;
    private Annonce? _annonceCourante;
    private volatile bool _commence;   // le récepteur a commencé à recevoir des données
    private volatile bool _abandon;    // c'est nous qui avons arrêté le récepteur (annulation, changement de fichier)
    private (string Session, int Index) _cleEssais = ("", -1);
    private int _essais;               // nombre de lancements d'udp-receiver pour le fichier en cours

    public ObservableCollection<FichierRecu> Historique { get; } = new();
    public event Action<string>? Journal;

    /// <summary>Nom du poste envoyé au serveur (modifiable pour les tests).</summary>
    public string NomPoste { get; set; } = Environment.MachineName;

    // ----- Réglages -----

    private string _dossier = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Udpcast");
    public string Dossier
    {
        get => _dossier;
        set
        {
            // Un dossier vide ou relatif ferait échouer chaque réception (et serait résolu depuis System32
            // sous le Planificateur de tâches) : refusé, l'ancien est gardé
            string v = value?.Trim() ?? "";
            if (v.Length == 0 || !Path.IsPathFullyQualified(v))
            {
                Journal?.Invoke(L.F("cl.dossierRefuse", v));
                Notifier(nameof(Dossier));   // le champ réaffiche le dossier gardé
                return;
            }
            if (Changer(ref _dossier, v) && _ecoute != null) _ = Task.Run(Inventorier);
        }
    }

    private readonly CacheEmpreintes _cache = CacheEmpreintes.Ouvrir("empreintes-client");

    private InterfaceReseau _interface = InterfaceReseau.Auto;
    public InterfaceReseau Interface
    {
        get => _interface;
        set
        {
            if (!Changer(ref _interface, value) || _ecoute == null) return;
            try { OuvrirEcoute(); }
            catch (SocketException ex) { Journal?.Invoke(L.F("cl.erreurInterne", ex.Message)); }
        }
    }

    private bool _actif = true;
    /// <summary>Si faux, le client ignore les annonces (n'accepte plus de fichiers).</summary>
    public bool Actif { get => _actif; set { if (Changer(ref _actif, value)) { MajStatut(); Notifier(nameof(TitreEtat)); } } }

    private string _codeSalle = "";
    private byte[] _cle = Json.DeriverCle("");
    /// <summary>Doit être identique à celui du serveur, sinon ses annonces sont ignorées.</summary>
    public string CodeSalle { get => _codeSalle; set { if (Changer(ref _codeSalle, value ?? "")) _cle = Json.DeriverCle(_codeSalle); } }

    // ----- État affiché -----

    private string _serveurTexte = L.T("cl.recherche");
    public string ServeurTexte { get => _serveurTexte; private set => Changer(ref _serveurTexte, value); }

    private bool _bloque;
    /// <summary>Le client n'a pas pu démarrer (port d'écoute occupé) : il ne recevra rien tant qu'il n'est pas relancé.</summary>
    public bool Bloque { get => _bloque; private set { if (Changer(ref _bloque, value)) Notifier(nameof(TitreEtat)); } }

    /// <summary>Affiche l'échec du démarrage à la place de l'état normal.</summary>
    public void Bloquer(string explication)
    {
        Bloque = true;
        ServeurTexte = L.T("cl.bloque");
        Statut = explication;
    }

    private bool _serveurTrouve;
    public bool ServeurTrouve { get => _serveurTrouve; private set => Changer(ref _serveurTrouve, value); }

    private string _statut = L.T("cl.attenteServeur");
    public string Statut { get => _statut; private set { if (Changer(ref _statut, value)) Notifier(nameof(TitreEtat)); } }

    /// <summary>Titre de la carte d'état hors réception : il suit l'état au lieu de toujours dire « En attente ».</summary>
    public string TitreEtat
    {
        get
        {
            bool verification;
            lock (_enAttente) verification = _enAttente.Count > 0;
            return Bloque ? L.T("k.titreBloque") : !Actif ? L.T("k.titrePause")
                 : verification ? L.T("k.titreVerification") : L.T("k.enAttente");
        }
    }

    private string _dernierEvenement = "";
    /// <summary>
    /// Dernier événement de réception (début, fichier reçu, échec), affiché au-dessus de l'historique et annoncé par
    /// les lecteurs d'écran : le nom du fichier en cours disparaissait avant d'être lu, et le résultat n'allait que
    /// dans l'historique.
    /// </summary>
    public string DerniereAnnonce { get => _dernierEvenement; private set => Changer(ref _dernierEvenement, value); }

    private FichierRecu? _courant;
    public FichierRecu? Courant { get => _courant; private set { if (Changer(ref _courant, value)) Notifier(nameof(EnReception)); } }
    public bool EnReception => Courant != null;

    private DateTime _derniereAnnonce = DateTime.MinValue;
    private DateTime _trouveDepuis = DateTime.MinValue;

    private bool _nonEntendu;
    /// <summary>
    /// Le serveur est visible mais ne reçoit pas les messages de ce poste (port UDP 9011 bloqué
    /// en entrée sur le serveur, généralement par son pare-feu) : il ne verra pas ce client.
    /// </summary>
    public bool NonEntendu
    {
        get => _nonEntendu;
        private set
        {
            if (!Changer(ref _nonEntendu, value)) return;
            if (value)
                Journal?.Invoke(L.F("cl.nonEntenduJournal", Constantes.PortEtats));
            MajStatut();
        }
    }
    private DateTime _dernierMauvaisCode = DateTime.MinValue;

    // ----- Cycle de vie -----

    /// <summary>Changement de langue : les textes déjà affichés sont retraduits.</summary>
    private void Retraduire()
    {
        Statut = L.Retraduire(Statut);
        ServeurTexte = L.Retraduire(ServeurTexte);
        DerniereAnnonce = L.Retraduire(DerniereAnnonce);
        Notifier(nameof(TitreEtat));
        foreach (var f in Historique) { f.Detail = L.Retraduire(f.Detail); f.RafraichirTextes(); }
        MajStatut();
    }

    public void Ouvrir()
    {
        L.Changee += Retraduire;
        _rechercheDepuis = DateTime.UtcNow;
        OuvrirEcoute();
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += CartesChangees;
        // Thread dédié, prioritaire : l'état part chaque seconde même si le poste est très chargé
        // (réception, décompression, écriture disque), sinon le serveur croirait le poste déconnecté.
        new Thread(BoucleEtat) { Name = "Udpcast - état", IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        _ = Task.Run(Inventorier);
    }

    /// <summary>
    /// Calcule en tâche de fond l'empreinte des fichiers déjà présents dans le dossier de réception
    /// (copiés à la main, par exemple), pour pouvoir dire au serveur qu'il est inutile de les renvoyer.
    /// </summary>
    private async Task Inventorier()
    {
        string dossier = Dossier;
        if (!Directory.Exists(dossier)) return;
        NettoyerPartiels(dossier);
        int calcules = 0;
        foreach (var chemin in Directory.EnumerateFiles(dossier, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
        {
            if (_fermeture.IsCancellationRequested || dossier != Dossier) return;
            if (chemin.EndsWith(ExtensionPartielle, StringComparison.OrdinalIgnoreCase)) continue;   // réception en cours ou interrompue
            if (Courant?.Chemin == chemin || _cache.Lire(chemin) != null) continue;
            try
            {
                if (await Task.Run(() => _cache.Calculer(chemin, null, _fermeture.Token)) != null) calcules++;
            }
            catch (OperationCanceledException) { return; }
        }
        if (calcules > 0) Journal?.Invoke(L.F("cl.inventaire", calcules, dossier));
    }

    /// <summary>
    /// Fichiers « .udpcast-part » laissés par une réception interrompue (plantage, coupure de courant) depuis plus
    /// d'un jour : supprimés, sinon le disque se remplit peu à peu. Ceux en cours d'utilisation sont gardés.
    /// </summary>
    private void NettoyerPartiels(string dossier)
    {
        var enCours = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Courant is FichierRecu c) enCours.Add(c.Chemin + ExtensionPartielle);
        lock (_enAttente) foreach (var v in _enAttente) enCours.Add(v.Partiel);
        int n = 0;
        long octets = 0;
        try
        {
            foreach (var p in Directory.EnumerateFiles(dossier, "*" + ExtensionPartielle, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                var fi = new FileInfo(p);
                if (enCours.Contains(p) || DateTime.UtcNow - fi.LastWriteTimeUtc < TimeSpan.FromDays(1)) continue;
                try { long t = fi.Length; fi.Delete(); n++; octets += t; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (n > 0) Journal?.Invoke(L.F("cl.partielsSupprimes", n, OutilsReseau.Taille(octets)));
    }

    /// <summary>
    /// Carte réseau branchée, débranchée ou reconfigurée, sortie de veille : l'abonnement au groupe est refait,
    /// aussi pour une carte choisie à la main (Windows a pu le perdre).
    /// </summary>
    private void CartesChangees(object? sender, EventArgs e)
    {
        if (_fermeture.IsCancellationRequested) return;
        try { OuvrirEcoute(); }
        catch (SocketException ex) { Journal?.Invoke(L.F("cl.erreurInterne", ex.Message)); }
    }

    private readonly object _verrouEcoute = new();

    /// <summary>
    /// Ouvre (ou rouvre) l'écoute des annonces. La nouvelle socket remplace l'ancienne une fois prête : si elle
    /// échoue, l'ancienne continue d'écouter. Lève une SocketException seulement si le port ne peut pas être ouvert.
    /// </summary>
    private void OuvrirEcoute()
    {
        lock (_verrouEcoute)   // appelée par l'interface (choix de carte) et par le changement de réseau
        {
            var s = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = false };
            try
            {
                s.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                s.Client.Bind(new IPEndPoint(IPAddress.Any, Constantes.PortAnnonces));
            }
            catch
            {
                s.Dispose();
                throw;
            }
            try
            {
                // « Automatique » : abonnement sur chaque carte. Avec 0.0.0.0, Windows n'abonne que la carte de sa
                // route par défaut, et un serveur joignable par une autre carte n'était jamais entendu.
                OutilsReseau.RejoindreGroupe(s, IPAddress.Parse(Constantes.GroupeControle), Interface);
            }
            catch (SocketException ex)
            {
                // Réseau pas encore prêt (ouverture de session, DHCP) : le port est bien ouvert, l'abonnement sera
                // refait au prochain changement de réseau. Ce n'est pas « port occupé ».
                Journal?.Invoke(L.F("cl.abonnementKo", ex.Message));
            }
            var ancienne = _ecoute;
            _ecoute = s;
            ancienne?.Dispose();
            _ = Task.Run(() => BoucleAnnonces(s));
        }
    }

    private async Task BoucleAnnonces(UdpClient s)
    {
        while (!_fermeture.IsCancellationRequested)
        {
            UdpReceiveResult r;
            try { r = await s.ReceiveAsync(_fermeture.Token); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException)
            {
                if (s != _ecoute) return;
                await Task.Delay(50);   // erreur répétée (réseau coupé) : pas de boucle à vide sur un cœur
                continue;
            }

            switch (Json.Decoder<Annonce>(r.Buffer, 'A', _cle, out var a))
            {
                case Decodage.Valide when a != null:
                    if (!AnnonceValide(a))
                    {
                        if ((DateTime.UtcNow - _derniereAnnonceInvalide).TotalSeconds > 60)
                        {
                            _derniereAnnonceInvalide = DateTime.UtcNow;
                            Journal?.Invoke(L.F("cl.annonceInvalide", r.RemoteEndPoint.Address));
                        }
                        break;
                    }
                    if (!Nouvelle(a, r.RemoteEndPoint.Address)) break;
                    try
                    {
                        TraiterAnnonce(a, r.RemoteEndPoint.Address);
                    }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        // Une erreur sur une annonce ne doit pas couper l'écoute : sinon le poste devient sourd
                        // jusqu'au redémarrage, sans rien au journal
                        Journal?.Invoke(L.F("cl.annonceErreur", e.Message));
                    }
                    break;
                case Decodage.MauvaisCode:
                    // Un serveur avec un autre code de salle : on l'ignore, mais on le signale
                    if (!ServeurTrouve)
                        ServeurTexte = L.F("cl.serveurIgnore", r.RemoteEndPoint.Address);
                    if ((DateTime.UtcNow - _dernierMauvaisCode).TotalSeconds > 60)
                    {
                        _dernierMauvaisCode = DateTime.UtcNow;
                        Journal?.Invoke(L.F("cl.annoncesIgnorees", r.RemoteEndPoint.Address));
                    }
                    break;
            }
        }
    }

    private DateTime _derniereAnnonceInvalide, _dernierRejeu;

    // ----- Ordre des annonces -----

    /// <summary>Dernier numéro d'annonce accepté, par instance de serveur.</summary>
    private readonly Dictionary<string, long> _sequences = new();
    private long _sequenceMax;
    private DateTime _derniereSequence;

    /// <summary>
    /// Une instance de serveur jamais vue dont les annonces datent de plus de ce délai avant les plus récentes reçues
    /// est un rejeu (annonce capturée puis renvoyée par un autre poste) tant que le vrai serveur se fait entendre.
    /// </summary>
    private static readonly TimeSpan ToleranceRejeu = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Vrai si l'annonce est plus récente que la dernière reçue de ce serveur. Écarte les copies (un serveur émet sur
    /// chaque carte), les annonces arrivées dans le désordre (elles arrêtaient une réception qui venait de démarrer)
    /// et les annonces rejouées : la signature seule ne l'empêchait pas.
    /// </summary>
    private bool Nouvelle(Annonce a, IPAddress source)
    {
        if (a.Sequence <= 0 || a.IdServeur is null) return true;   // serveur d'une version précédente
        lock (_sequences)
        {
            if (_sequences.TryGetValue(a.IdServeur, out long derniere))
            {
                if (a.Sequence <= derniere) return false;
            }
            else if (_sequenceMax - a.Sequence > ToleranceRejeu.TotalMilliseconds
                     && DateTime.UtcNow - _derniereSequence < TimeSpan.FromMinutes(1))
            {
                if (DateTime.UtcNow - _dernierRejeu > TimeSpan.FromMinutes(1))
                {
                    _dernierRejeu = DateTime.UtcNow;
                    Journal?.Invoke(L.F("cl.annonceRejouee", source));
                }
                return false;
            }
            _sequences[a.IdServeur] = a.Sequence;
            _sequenceMax = Math.Max(_sequenceMax, a.Sequence);
            _derniereSequence = DateTime.UtcNow;
            return true;
        }
    }

    /// <summary>
    /// Annonce signée mais incomplète ou incohérente (champ manquant, port hors limites) : ignorée. Avec le code de
    /// salle vide par défaut, la clé est connue de tous : une telle annonce ne doit pas faire tomber le client.
    /// </summary>
    private static bool AnnonceValide(Annonce a) =>
        a.Session != null && a.Nom != null && a.Etat != null && a.NomServeur != null
        && a.Index >= -1 && a.Nombre >= 0 && a.Taille >= 0 && a.PortBase is > 0 and < 65535;

    private void TraiterAnnonce(Annonce a, IPAddress source)
    {
        if (!Suivre(a, source)) return;
        _derniereAnnonce = DateTime.UtcNow;
        bool nouveau = !ServeurTrouve;
        if (nouveau) _trouveDepuis = DateTime.UtcNow;
        ServeurTrouve = true;
        if (nouveau) MajStatut();   // remplace les pistes « aucun serveur trouvé »
        // Le serveur publie la liste des postes qu'il entend : si on n'y est pas après
        // quelques secondes, nos états ne lui parviennent pas (pare-feu du serveur, le plus souvent)
        bool entendu = a.Vus?.Contains(NomPoste, StringComparer.OrdinalIgnoreCase) ?? true;
        NonEntendu = !entendu && (DateTime.UtcNow - _trouveDepuis).TotalSeconds > 6;
        // Texte écrit une seule fois par annonce : l'en-tête ne clignote plus, et sa région active n'est pas relancée
        ServeurTexte = NonEntendu ? L.F("cl.serveurNonEntendu", a.NomServeur, _serveur!.Address)
                                  : $"{a.NomServeur} ({_serveur!.Address})";
        Traiter(a);
    }

    // ----- Serveur suivi -----

    private string? _suiviCle;          // IdServeur (ou IP pour un ancien serveur) du serveur suivi
    private DateTime _suiviVu;
    private bool _suiviActif;           // le serveur suivi a une diffusion en cours
    private DateTime _autreSignale = DateTime.MinValue;

    /// <summary>
    /// Décide si l'annonce doit être suivie. Deux serveurs avec le même code de salle (deux salles voisines
    /// sans code) envoyaient le client de l'un à l'autre, ce qui annulait les réceptions. Désormais le client
    /// reste avec son serveur tant qu'il l'entend ; il n'en change que pour rejoindre une diffusion qui démarre
    /// alors que le sien est inactif, et jamais pendant une réception ou une vérification.
    /// </summary>
    private bool Suivre(Annonce a, IPAddress source)
    {
        string cle = a.IdServeur ?? source.ToString();
        var maintenant = DateTime.UtcNow;
        bool vivant = _suiviCle != null && (maintenant - _suiviVu).TotalSeconds < 5;
        bool actif = a.Etat != EtatsAnnonce.Inactif;
        if (_suiviCle != null && cle != _suiviCle)
        {
            bool recoit;
            lock (_enAttente) recoit = _recepteur != null || _enAttente.Count > 0;
            // Pendant une réception ou une vérification, le serveur suivi garde le poste tant qu'il n'est pas muet
            // depuis DelaiServeurMuet : une perte de quelques secondes (réseau saturé par le flux) ne suffit plus à
            // laisser un serveur voisin le prendre et faire abandonner la réception
            bool garder = recoit ? (maintenant - _suiviVu).TotalSeconds < DelaiServeurMuet
                                 : vivant && (_suiviActif || !actif);
            if (garder)
            {
                if ((maintenant - _autreSignale).TotalSeconds >= 60)
                {
                    _autreSignale = maintenant;
                    Journal?.Invoke(L.F("cl.autreServeur", a.NomServeur, source));
                }
                return false;
            }
            Journal?.Invoke(L.F("cl.changeServeur", a.NomServeur, source));
        }
        // Un serveur en « Automatique » émet par chacune de ses cartes : on garde l'adresse du premier contact
        if (cle != _suiviCle || !vivant || _serveur == null)
            _serveur = new IPEndPoint(source, Constantes.PortEtats);
        _suiviCle = cle;
        _suiviVu = maintenant;
        _suiviActif = actif;
        return true;
    }

    /// <summary>
    /// Traiter est appelé par la boucle des annonces ET par Recevoir (nouvel essai) : sans verrou, deux appels
    /// simultanés pouvaient lancer deux récepteurs pour le même fichier.
    /// </summary>
    private readonly object _verrouTraitement = new();

    private void Traiter(Annonce a)
    {
        lock (_verrouTraitement) TraiterSansVerrou(a);
    }

    private void TraiterSansVerrou(Annonce a)
    {
        _annonceCourante = a;
        VerifierEnAttente(a);
        var cle = (a.Session, a.Index);

        // Réception en cours mais le serveur est passé à autre chose (arrêt, autre fichier) :
        // si le transfert n'a jamais commencé, on abandonne le récepteur qui attendrait indéfiniment.
        if (_recepteur != null && !_commence && cle != _dernierTraite)
        {
            Journal?.Invoke(L.T("cl.changeFichier"));
            _abandon = true;
            _recepteur.Arreter();
            return;
        }
        // Transfert commencé, mais le serveur annonce autre chose depuis un moment (envoi interrompu côté serveur :
        // fichier modifié, erreur de lecture, « Arrêter ») : sans données, udp-receiver attendrait sans fin et
        // le serveur attendrait ce poste pour le fichier suivant.
        if (_recepteur != null && _commence && cle != _dernierTraite)
        {
            _autreAnnonceDepuis ??= DateTime.UtcNow;
            if (!_abandon && (DateTime.UtcNow - _autreAnnonceDepuis.Value).TotalSeconds > DelaiFinEnvoi)
            {
                _raisonAbandon = L.T("cl.envoiInterrompu");
                _abandon = true;
                _recepteur.Arreter();
            }
            return;
        }
        _autreAnnonceDepuis = null;

        // (Filtres des pools après la surveillance du récepteur : un poste resté bloqué en réception doit pouvoir
        // abandonner même quand les annonces suivantes concernent un autre groupe.)
        // Mode pools : ce poste a déjà tout reçu
        if (a.Exclus?.Contains(NomPoste, StringComparer.OrdinalIgnoreCase) == true)
        {
            if (_recepteur == null) Statut = L.T("cl.toutRecu");
            return;
        }

        // Mode pools : une annonce destinée à d'autres postes ne nous concerne pas
        bool concerne = a.Postes is null || a.Postes.Contains(NomPoste, StringComparer.OrdinalIgnoreCase);
        if (!concerne)
        {
            if (_recepteur == null && Actif)
                Statut = L.F("cl.autrePool", a.Pool);
            return;
        }

        if (_recepteur != null || !Actif || cle == _dernierTraite) { MajStatut(); return; }

        if (a.Etat == EtatsAnnonce.Attente)
            Lancer(a);
        else if (a.Etat == EtatsAnnonce.Transfert)
            Statut = L.F("cl.dejaEnCours", a.Nom);
        else
            MajStatut();
    }

    private void MajStatut()
    {
        if (Courant != null || Bloque) return;
        Statut = !Actif ? L.T("cl.pause")
               : !ServeurTrouve ? (DateTime.UtcNow - _rechercheDepuis > DelaiAideRecherche
                                   ? L.T("cl.aucunServeur") : L.T("cl.attenteServeur"))
               : NonEntendu ? L.F("cl.nonEntendu", Constantes.PortEtats)
               : _annonceCourante?.Message is { Length: > 0 } m ? L.Choisir(m)
               : L.T("cl.pret");
    }

    // ----- Réception -----

    /// <summary>Fichiers reçus avec succès (et vérifiés), par session : le serveur s'en sert en mode pools.</summary>
    private readonly Dictionary<string, int> _reussis = new();
    /// <summary>Fichiers de la session déjà présents sur le poste (même SHA-256) : non reçus à nouveau.</summary>
    private readonly Dictionary<string, HashSet<int>> _presents = new();
    private string? _derniereSession;

    private void Lancer(Annonce a)
    {
        _dernierTraite = (a.Session, a.Index);
        _derniereSession = a.Session;
        // Le nom peut être un chemin relatif (dossier envoyé avec son arborescence) : il est recréé, en sécurité,
        // sous le dossier de réception
        string? cheminSur = OutilsReseau.CheminRelatifSur(Dossier, a.Nom);
        string chemin = cheminSur ?? Path.Combine(Path.GetFullPath(Dossier), OutilsReseau.NomFichierSur(a.Nom));
        string nom = Path.GetRelativePath(Path.GetFullPath(Dossier), chemin).Replace('\\', '/');
        var fichier = new FichierRecu(nom, a.Taille, chemin);
        if (cheminSur == null) Journal?.Invoke(L.F("cl.cheminRefuse", a.Nom, nom));
        _dernierFichier = nom;
        Ui(() =>
        {
            Historique.Insert(0, fichier);
            while (Historique.Count > TailleHistorique) Historique.RemoveAt(Historique.Count - 1);   // poste allumé des semaines
        });

        // Déjà présent ? (même taille et même SHA-256 que l'original, d'après le cache d'empreintes)
        string? attendue = a.SessionEmpreintes == a.Session ? a.Empreintes?.GetValueOrDefault(a.Index) : null;
        if (attendue != null && !a.ForcerEnvoi && File.Exists(chemin) && new FileInfo(chemin).Length == a.Taille
            && string.Equals(_cache.Lire(chemin), attendue, StringComparison.OrdinalIgnoreCase))
        {
            lock (_presents)
            {
                if (!_presents.TryGetValue(a.Session, out var ens)) _presents[a.Session] = ens = new();
                ens.Add(a.Index);
            }
            Reussite(a.Session, fichier, L.T("cl.dejaPresent"));
            Journal?.Invoke(L.F("cl.dejaPresentJournal", nom));
            ThreadPool.QueueUserWorkItem(_ => EnvoyerEtat());   // prévient le serveur tout de suite, avant le départ de l'envoi
            return;
        }

        // Réception dans « nom.udpcast-part » : le fichier existant (ancienne version) n'est remplacé
        // qu'une fois le nouveau reçu en entier et vérifié. Un échec ne le détruit donc plus.
        string partiel = chemin + ExtensionPartielle;
        FileStream sortie;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
            long existant = File.Exists(chemin) ? new FileInfo(chemin).Length : 0;
            long partielExistant = File.Exists(partiel) ? new FileInfo(partiel).Length : 0;
            long disponible = EspaceLibre(chemin);
            long libre = disponible == long.MaxValue ? long.MaxValue : disponible + partielExistant;
            if (libre < a.Taille)
            {
                if (libre + existant < a.Taille)
                {
                    Echec(fichier, L.F("cl.espace", OutilsReseau.Taille(disponible)));
                    return;
                }
                // Pas la place pour garder l'ancienne version pendant la réception : elle est supprimée d'abord
                File.Delete(chemin);
                Journal?.Invoke(L.F("cl.ancienneSupprimee", nom));
            }
            sortie = new FileStream(partiel, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
            sortie.SetLength(a.Taille);   // réserve la place d'un coup : moins de fragmentation
        }
        catch (Exception e)
        {
            Echec(fichier, e.Message);
            return;
        }

        // udp-receiver sans --file écrit les données sur sa sortie standard : c'est nous qui écrivons le fichier
        var args = new List<string> { "--portbase", a.PortBase.ToString(), "--nokbd" };
        string? itf = Interface.ArgumentUdpcast;
        // « Automatique » : sous Windows, udpcast prendrait la première carte venue (Hyper-V, VirtualBox, VPN…)
        // et ne trouverait pas le serveur. On lui donne la carte par laquelle on joint le serveur.
        if (itf == null && OperatingSystem.IsWindows() && _serveur != null && IpLocaleVers(_serveur.Address) is IPAddress locale)
            itf = locale.ToString();
        if (itf != null) args.AddRange(new[] { "--interface", itf });
        if (a.RendezVous != null) args.AddRange(new[] { "--mcast-rdv-address", a.RendezVous });

        if (_cleEssais != (a.Session, a.Index)) { _cleEssais = (a.Session, a.Index); _essais = 0; }
        _essais++;
        string exe;
        try
        {
            exe = ExecutablesUdpcast.Chemin("udp-receiver");
            int orphelins = ProcessusUdpcast.ArreterOrphelins(exe);
            if (orphelins > 0) Journal?.Invoke(L.F("cl.orphelins", orphelins));
        }
        catch (Exception e)
        {
            sortie.Dispose();
            Supprimer(partiel);
            Echec(fichier, L.F("cl.introuvable", e.Message));
            return;
        }

        var p = new ProcessusUdpcast { SortieBinaire = true };
        p.Ligne += l => Journal?.Invoke(l);
        p.Progression += _ => _commence = true;   // vrai aussi pour un fichier vide (aucune donnée)
        try
        {
            p.Demarrer(exe, args);
        }
        catch (Exception e)
        {
            sortie.Dispose();
            Supprimer(partiel);
            Echec(fichier, L.F("cl.lancementKo", e.Message));
            return;
        }
        _recepteur = p;
        _commence = false;
        _abandon = false;
        _raisonAbandon = null;
        Courant = fichier;
        Statut = L.F("cl.reception", nom, OutilsReseau.Taille(a.Taille));
        Ui(() => DerniereAnnonce = Statut);
        Journal?.Invoke("> " + p.LigneDeCommande + (a.Compression != null ? L.F("cl.donnees", a.Compression) : ""));

        _ = Task.Run(() => Recevoir(a, p, sortie, partiel, fichier));
    }

    /// <summary>Lignes gardées dans l'historique des fichiers reçus.</summary>
    public const int TailleHistorique = 500;

    /// <summary>Place libre sur le disque du chemin ; long.MaxValue si inconnue (dossier réseau \\serveur\partage).</summary>
    private static long EspaceLibre(string chemin)
    {
        string racine = Path.GetPathRoot(chemin) ?? "";
        if (racine.StartsWith(@"\\", StringComparison.Ordinal)) return long.MaxValue;   // DriveInfo refuse les chemins UNC
        try { return new DriveInfo(racine).AvailableFreeSpace; }
        catch (Exception e) when (e is ArgumentException or IOException) { return long.MaxValue; }
    }

    /// <summary>Une vérification d'empreinte est en attente (le fichier est reçu mais pas encore mis en place).</summary>
    public bool VerificationEnCours { get { lock (_enAttente) return _enAttente.Count > 0; } }

    /// <summary>Suffixe du fichier en cours de réception, renommé une fois reçu et vérifié.</summary>
    public const string ExtensionPartielle = ".udpcast-part";

    /// <summary>
    /// Remplace le fichier final par le fichier reçu et mémorise son empreinte. Renvoie le complément à afficher
    /// ("" en temps normal), ou null si le fichier n'a pas pu être mis en place.
    /// </summary>
    private string? Finaliser(string partiel, FichierRecu fichier, string empreinte)
    {
        Exception? erreur = null;
        for (int essai = 0; essai < 3; essai++)
        {
            try
            {
                File.Move(partiel, fichier.Chemin, overwrite: true);
                _cache.Ecrire(fichier.Chemin, empreinte);   // après le renommage : chemin et date définitifs
                return "";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                erreur = e;
                if (!File.Exists(partiel)) break;
                Thread.Sleep(300);   // un antivirus ou un aperçu peut tenir le fichier un court instant
            }
        }
        // L'ancienne version est ouverte (VM lancée, document affiché) : le fichier reçu et vérifié est gardé à côté,
        // sous un autre nom, au lieu d'être supprimé (des dizaines de Go à recevoir de nouveau)
        if (File.Exists(partiel))
        {
            try
            {
                string autre = NomLibre(fichier.Chemin);
                File.Move(partiel, autre);
                _cache.Ecrire(autre, empreinte);
                fichier.Chemin = autre;
                string nomAutre = Path.GetFileName(autre);
                Journal?.Invoke(L.F("cl.renommeAilleurs", fichier.Nom, nomAutre, erreur!.Message));
                return L.F("cl.enregistreSous", nomAutre);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { erreur = e; }
        }
        // Dernier recours : le fichier reçu reste dans « .udpcast-part », jamais supprimé
        Echec(fichier, L.F("cl.renommageKo", Path.GetFileName(partiel), erreur!.Message));
        return null;
    }

    /// <summary>« nom (2).ext », « nom (3).ext »… : premier nom libre à côté du fichier.</summary>
    private static string NomLibre(string chemin)
    {
        string dossier = Path.GetDirectoryName(chemin)!, nom = Path.GetFileNameWithoutExtension(chemin), ext = Path.GetExtension(chemin);
        for (int i = 2; ; i++)
        {
            string c = Path.Combine(dossier, $"{nom} ({i}){ext}");
            if (!File.Exists(c) && !File.Exists(c + ExtensionPartielle)) return c;
        }
    }

    /// <summary>Copie la sortie d'udp-receiver dans le fichier, en décompressant et en calculant le SHA-256.</summary>
    private async Task Recevoir(Annonce a, ProcessusUdpcast p, FileStream sortie, string partiel, FichierRecu fichier)
    {
        var chrono = new Chrono();
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long ecrits = 0;
        bool premiereDonnee = true;
        string? erreur = null;
        try
        {
            Stream entree = p.SortieDonnees;
            if (a.Compression == "gzip") entree = new GZipStream(entree, CompressionMode.Decompress);
            var tampon = new byte[1 << 20];
            int n;
            while ((n = await entree.ReadAsync(tampon)) > 0)
            {
                if (ecrits + n > a.Taille) { erreur = L.T("cl.tropDonnees"); break; }
                if (premiereDonnee)
                {
                    // _commence a souvent déjà été mis à vrai par la progression d'udp-receiver : l'état affiché
                    // ne dépend donc que des données réellement reçues (il restait « connexion » toute la réception)
                    premiereDonnee = false;
                    _commence = true;
                    Ui(() => fichier.Etat = EtatsClient.Reception);
                }
                await sortie.WriteAsync(tampon.AsMemory(0, n));
                sha.AppendData(tampon, 0, n);
                ecrits += n;
                long e = ecrits;
                var detail = chrono.Texte(e, a.Taille);
                Ui(() =>
                {
                    fichier.Octets = e;
                    fichier.Pourcentage = a.Taille > 0 ? 100.0 * e / a.Taille : 100;
                    if (detail != null) fichier.Detail = detail;
                });
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ObjectDisposedException)
        {
            erreur = e is InvalidDataException ? L.T("cl.gzipInvalide") : e.Message;
        }
        finally
        {
            await sortie.DisposeAsync();
        }

        // On a cessé de lire (trop de données, flux gzip invalide…) : udp-receiver, bloqué sur sa sortie,
        // ne se terminerait jamais et le poste resterait « en réception » pour la suite de la diffusion.
        if (erreur != null) p.Arreter();
        int code = await p.Fin;
        // État de CETTE réception, lu avant de libérer le récepteur : une annonce peut aussitôt lancer le fichier
        // suivant, qui remet ces champs à zéro (l'ancienne réception prenait alors le chemin « nouvel essai »)
        bool commence, abandon;
        string? raisonAbandon;
        int essais;
        string? derniereLigne = p.DerniereLigne;
        lock (_verrouTraitement)
        {
            (commence, abandon, raisonAbandon, essais) = (_commence, _abandon, _raisonAbandon, _essais);
            _recepteur = null;
        }
        p.Dispose();

        if (erreur == null && code == 0 && ecrits == a.Taille)
        {
            string empreinte = Convert.ToHexString(sha.GetHashAndReset());
            Journal?.Invoke(L.F("cl.recu", fichier.Chemin, empreinte[..16]));
            if (a.Verification)
            {
                Ui(() =>
                {
                    fichier.Etat = EtatsClient.Verification;
                    fichier.Pourcentage = 100;
                    fichier.Detail = L.T("cl.attenteEmpreinte");
                });
                lock (_enAttente) _enAttente.Add(new Verif(a.Session, a.Index, fichier, partiel, empreinte, DateTime.UtcNow));
                Notifier(nameof(TitreEtat));
                if (_annonceCourante != null) VerifierEnAttente(_annonceCourante);
            }
            else if (Finaliser(partiel, fichier, empreinte) is string remarque)
            {
                Reussite(a.Session, fichier, L.T("cl.nonVerifieDirect") + remarque);
            }
        }
        else if (!commence && !abandon && essais < 3 && code != 0)
        {
            // udp-receiver s'est arrêté avant tout transfert (port occupé, erreur réseau…) : on réessaie
            // tant que le serveur annonce encore ce fichier, au lieu de laisser le serveur attendre ce poste.
            Supprimer(partiel);
            Ui(() => Historique.Remove(fichier));
            Journal?.Invoke(L.F("cl.nouvelEssai", code, derniereLigne != null ? ", " + L.F("c.citation", derniereLigne) : "", essais + 1));
            bool relancer;
            lock (_verrouTraitement)
            {
                if (Courant == fichier) Courant = null;
                // Une autre réception a démarré entre-temps : on ne la remplace pas
                relancer = _recepteur == null;
                if (relancer) _dernierTraite = ("", -1);   // la prochaine annonce de ce fichier relancera la réception
            }
            if (relancer && _annonceCourante != null) Traiter(_annonceCourante);
            return;
        }
        else
        {
            Supprimer(partiel);
            string raison = abandon ? raisonAbandon ?? L.T("cl.annulee")
                          : code == 0 ? L.F("cl.tailleIncorrecte", ecrits, a.Taille)
                          : L.T("cl.interrompu") + " " + (derniereLigne != null ? L.F("cl.detailRecepteur", derniereLigne) : $"(code {code})");
            Echec(fichier, erreur ?? raison);
        }
        // Une annonce a pu lancer la réception du fichier suivant entre-temps : on ne l'efface pas
        lock (_verrouTraitement) if (Courant == fichier) Courant = null;
        MajStatut();
    }

    // ----- Vérification de l'empreinte -----

    private sealed record Verif(string Session, int Index, FichierRecu Fichier, string Partiel, string Empreinte, DateTime Depuis);
    private readonly List<Verif> _enAttente = new();

    /// <summary>Compare les fichiers reçus avec les empreintes publiées par le serveur dans ses annonces.</summary>
    private void VerifierEnAttente(Annonce a)
    {
        List<Verif> traitees = new();
        lock (_enAttente)
        {
            foreach (var v in _enAttente)
            {
                if (a.SessionEmpreintes == v.Session && a.Empreintes?.TryGetValue(v.Index, out var attendue) == true)
                {
                    traitees.Add(v);
                    if (string.Equals(attendue, v.Empreinte, StringComparison.OrdinalIgnoreCase))
                    {
                        if (Finaliser(v.Partiel, v.Fichier, v.Empreinte) is string remarque) Reussite(v.Session, v.Fichier, L.T("cl.shaOk") + remarque);
                    }
                    else
                    {
                        Supprimer(v.Partiel);   // l'ancienne version éventuelle est conservée
                        Echec(v.Fichier, L.T("cl.shaKo"));
                    }
                }
                else if ((DateTime.UtcNow - v.Depuis).TotalMinutes > 2)
                {
                    // Le serveur a disparu sans publier l'empreinte : le fichier reste, non vérifié. Il ne remplace pas
                    // une version existante (vérifiée, elle) : il est gardé à côté
                    traitees.Add(v);
                    string ailleurs = "";
                    if (File.Exists(v.Fichier.Chemin))
                    {
                        v.Fichier.Chemin = NomLibre(v.Fichier.Chemin);
                        ailleurs = L.F("cl.nonVerifieSous", Path.GetFileName(v.Fichier.Chemin));
                    }
                    if (Finaliser(v.Partiel, v.Fichier, v.Empreinte) is string remarque) Reussite(v.Session, v.Fichier, L.T("cl.shaAbsent") + ailleurs + remarque);
                }
            }
            if (_enAttente.RemoveAll(traitees.Contains) > 0) Notifier(nameof(TitreEtat));
        }
    }

    private void Reussite(string session, FichierRecu f, string detail)
    {
        lock (_reussis) _reussis[session] = _reussis.GetValueOrDefault(session) + 1;
        _dernierReussi = f.Nom;
        Ui(() => DerniereAnnonce = L.F("cl.annonceRecu", f.Nom, detail));
        Ui(() =>
        {
            f.Octets = f.Taille;
            f.Pourcentage = 100;
            f.Etat = EtatsClient.Termine;
            f.Detail = detail;
            f.Reussi = true;
        });
    }

    private static void Supprimer(string chemin)
    {
        try { File.Delete(chemin); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private void Echec(FichierRecu f, string message)
    {
        Ui(() =>
        {
            DerniereAnnonce = L.F("cl.annonceEchec", f.Nom, message);
            f.Etat = EtatsClient.Erreur;
            f.Detail = message;
        });
        Journal?.Invoke(L.F("cl.erreurSur", f.Nom, message));
        _dernierMessageErreur = message;
        _dateErreur = DateTime.UtcNow;
    }

    private string? _dernierMessageErreur;
    private DateTime _dateErreur;

    /// <summary>Secondes pendant lesquelles le serveur peut annoncer autre chose avant qu'une réception commencée soit abandonnée.</summary>
    public int DelaiFinEnvoi { get; set; } = 10;
    private DateTime? _autreAnnonceDepuis;

    /// <summary>Délai sans serveur avant d'afficher des pistes de dépannage.</summary>
    public static readonly TimeSpan DelaiAideRecherche = TimeSpan.FromSeconds(12);
    private DateTime _rechercheDepuis = DateTime.UtcNow;
    private bool _aideRechercheDonnee;

    /// <summary>Secondes sans annonce du serveur avant d'abandonner une réception en cours.</summary>
    public int DelaiServeurMuet { get; set; } = 30;
    private volatile string? _raisonAbandon;

    /// <summary>Envoie l'état du client au serveur toutes les secondes.</summary>
    private void BoucleEtat()
    {
        while (!_fermeture.IsCancellationRequested)
        {
            try
            {
                if (ServeurTrouve && (DateTime.UtcNow - _derniereAnnonce).TotalSeconds > 5)
                {
                    ServeurTrouve = false;
                    _rechercheDepuis = DateTime.UtcNow;
                    ServeurTexte = L.T("cl.serveurPerdu");
                }
                // Serveur éteint, débranché ou planté pendant un transfert : udp-receiver attendrait sans fin
                // (son option --receive-timeout est sans effet sous Windows). On l'arrête, avec un message clair.
                if (_recepteur is ProcessusUdpcast r && !_abandon
                    && (DateTime.UtcNow - _derniereAnnonce).TotalSeconds > DelaiServeurMuet)
                {
                    _raisonAbandon = L.F("cl.serveurMuet", DelaiServeurMuet);
                    _abandon = true;
                    r.Arreter();
                }
                if (_annonceCourante != null) VerifierEnAttente(_annonceCourante);   // délai d'attente des empreintes
                // Réception ou vérification en cours : le poste ne doit pas se mettre en veille (diffusion de nuit,
                // personne ne touche les postes) ; chaque appel repousse la mise en veille automatique
                bool verification;
                lock (_enAttente) verification = _enAttente.Count > 0;
                if (Courant != null || verification) OutilsReseau.EmpecherVeille();
                // Aucun serveur depuis un moment : l'état propose des pistes au lieu de « Recherche… » sans fin
                if (!ServeurTrouve && !Bloque)
                {
                    bool longue = DateTime.UtcNow - _rechercheDepuis > DelaiAideRecherche;
                    if (longue && !_aideRechercheDonnee) Journal?.Invoke(L.T("cl.aucunServeur"));
                    _aideRechercheDonnee = longue;
                    MajStatut();
                }
                EnvoyerEtat();
            }
            catch (Exception e)
            {
                Journal?.Invoke(L.F("cl.erreurInterne", e.Message));   // la boucle continue
            }
            _fermeture.Token.WaitHandle.WaitOne(1000);
        }
    }

    // Noms à envoyer au serveur, mis à jour au fil de l'eau (l'historique appartient à l'interface)
    private volatile string? _dernierFichier;
    private volatile string? _dernierReussi;

    private void EnvoyerEtat()
    {
        if (_serveur is not IPEndPoint serveur) return;
        var c = Courant;
        Verif? verif;
        lock (_enAttente) verif = _enAttente.FirstOrDefault();
        bool erreurRecente = (DateTime.UtcNow - _dateErreur).TotalSeconds < 10;
        var etat = c != null
            ? new EtatClient(NomPoste, c.Etat, c.Nom, c.Octets, c.Taille, null)
            : verif != null
                ? new EtatClient(NomPoste, EtatsClient.Verification, verif.Fichier.Nom, 0, 0, null)
            : erreurRecente
                ? new EtatClient(NomPoste, EtatsClient.Erreur, _dernierFichier, 0, 0, _dernierMessageErreur)
                : new EtatClient(NomPoste, Actif ? EtatsClient.Pret : EtatsClient.Desactive, _dernierReussi, 0, 0, null);
        int reussis;
        int[]? presents = null;
        lock (_reussis) reussis = _derniereSession is null ? 0 : _reussis.GetValueOrDefault(_derniereSession);
        lock (_presents)
            if (_derniereSession != null && _presents.TryGetValue(_derniereSession, out var ens)) presents = ens.ToArray();
        etat = etat with { Session = _derniereSession, Reussis = reussis, Presents = presents };
        try
        {
            var paquet = Json.Encoder('E', etat, _cle);
            lock (_envoiEtats) _envoiEtats.Send(paquet, paquet.Length, serveur);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
    }

    /// <summary>Abandonne la réception en cours.</summary>
    /// <summary>Annule la réception de ce fichier, s'il est toujours celui en cours (null = celle en cours, quelle qu'elle soit).</summary>
    public void Annuler(FichierRecu? fichier = null)
    {
        lock (_verrouTraitement)
        {
            // La confirmation a pu rester ouverte pendant que le fichier se terminait et que le suivant démarrait :
            // « Oui » n'annule pas le suivant
            if (fichier != null && Courant != fichier) return;
            _abandon = true;
            _recepteur?.Arreter();
        }
    }

    private void Ui(Action a)
    {
        if (_ui == null) a();
        else _ui.Post(_ => a(), null);
    }

    public void Dispose()
    {
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= CartesChangees;
        _fermeture.Cancel();
        _recepteur?.Arreter();
        _ecoute?.Dispose();
        _envoiEtats.Dispose();
    }
}
