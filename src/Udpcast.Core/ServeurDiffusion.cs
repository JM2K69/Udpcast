using System.Collections.ObjectModel;
using System.IO.Compression;
using System.IO.Pipes;
using System.Net;
using System.Security.Cryptography;
using System.Net.Sockets;

namespace Udpcast.Core;

/// <summary>
/// Logique du serveur : annonce les fichiers, lance udp-sender pour chacun, suit les clients.
/// Aucune dépendance à WPF : l'interface se contente de se lier à ces propriétés.
/// </summary>
public sealed class ServeurDiffusion : Observable, IDisposable
{
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly CancellationTokenSource _fermeture = new();
    private UdpClient? _envoi;
    private UdpClient? _ecouteAnnonces;
    /// <summary>Identifiant de cette instance, publié dans les annonces (le serveur peut émettre sous plusieurs IP).</summary>
    private readonly string _idServeur = Guid.NewGuid().ToString("N")[..12];
    /// <summary>Cartes sur lesquelles partent les annonces en « Automatique » (null = à relire).</summary>
    private volatile List<IPAddress>? _cartesAnnonces;
    private readonly object _verrouEnvoi = new();
    private UdpClient? _ecouteEtats;
    private Annonce _annonce = AnnonceInactive();
    private ProcessusUdpcast? _processus;
    private CancellationTokenSource? _diffusion;

    public ObservableCollection<FichierDiffusion> Fichiers { get; } = new();

    private int _introuvables;
    /// <summary>Fichiers enregistrés mais introuvables au démarrage (tenus par la fenêtre) : signalés, et retirables.</summary>
    public int Introuvables
    {
        get => _introuvables;
        set { if (Changer(ref _introuvables, value)) { Notifier(nameof(PeutVider)); Notifier(nameof(IntrouvablesTexte)); } }
    }
    public string IntrouvablesTexte => L.F("s.introuvablesListe", Introuvables);
    /// <summary>« Tout retirer » : aussi quand il ne reste que des fichiers introuvables.</summary>
    public bool PeutVider => Fichiers.Count + Introuvables > 0;

    public ServeurDiffusion()
    {
        Fichiers.CollectionChanged += (_, _) => Notifier(nameof(PeutVider));
    }
    public ObservableCollection<ClientConnu> Clients { get; } = new();

    /// <summary>Messages pour le journal de l'interface.</summary>
    public event Action<string>? Journal;

    // ----- Réglages -----

    private InterfaceReseau _interface = InterfaceReseau.Auto;
    public InterfaceReseau Interface
    {
        get => _interface;
        set
        {
            if (!Changer(ref _interface, value)) return;
            OuvrirSocketEnvoi();
            if (_ecouteAnnonces != null) OuvrirEcouteAnnonces();
        }
    }

    private int _portBase = Constantes.PortBaseDefaut;
    public int PortBase { get => _portBase; set => Changer(ref _portBase, value); }

    /// <summary>Débit maximum en Mbit/s (0 = pas de limite). 1 Gbit/s ≈ 900 en pratique.</summary>
    private int _debitMbits = 500;
    public int DebitMbits { get => _debitMbits; set => Changer(ref _debitMbits, value); }

    /// <summary>Si vrai : attendre que tous les clients en ligne soient connectés avant d'envoyer.</summary>
    private bool _attendreTousLesClients = true;
    public bool AttendreTousLesClients { get => _attendreTousLesClients; set => Changer(ref _attendreTousLesClients, value); }

    /// <summary>Sinon : nombre minimum de récepteurs (0 = départ manuel uniquement).</summary>
    private int _minRecepteurs = 1;
    public int MinRecepteurs { get => _minRecepteurs; set => Changer(ref _minRecepteurs, value); }

    /// <summary>Démarrer de toute façon après ce délai, en secondes (0 = jamais).</summary>
    private int _attenteMax = 60;
    public int AttenteMax { get => _attenteMax; set => Changer(ref _attenteMax, value); }

    /// <summary>Réseau commuté (switch) : à laisser coché sauf vieux hub.</summary>
    private bool _fullDuplex = true;
    public bool FullDuplex { get => _fullDuplex; set => Changer(ref _fullDuplex, value); }

    /// <summary>Mode pools : salle d'attente, une session est lancée dès que X postes sont prêts.</summary>
    private bool _modePools;
    public bool ModePools { get => _modePools; set => Changer(ref _modePools, value); }

    /// <summary>Mode pools : nombre de postes par session (X).</summary>
    private int _taillePool = 10;
    public int TaillePool { get => _taillePool; set => Changer(ref _taillePool, Math.Max(1, value)); }

    /// <summary>Mode pools : lancer un pool incomplet si le premier poste attend depuis ce délai, en secondes (0 = jamais).</summary>
    private int _attentePool = 0;
    public int AttentePool { get => _attentePool; set => Changer(ref _attentePool, Math.Max(0, value)); }

    /// <summary>Profil de compression gzip pendant l'envoi (gain sur les VHDX/ISO peu remplis).</summary>
    private ProfilCompression _profil;
    public ProfilCompression Profil
    {
        get => _profil;
        set { if (Changer(ref _profil, value)) Notifier(nameof(Compression)); }
    }

    /// <summary>Compression active (raccourci : true = profil Rapide).</summary>
    public bool Compression
    {
        get => Profil != ProfilCompression.Aucune;
        set => Profil = value ? (Profil == ProfilCompression.Aucune ? ProfilCompression.Rapide : Profil) : ProfilCompression.Aucune;
    }

    /// <summary>Nombre de cœurs pour la compression (0 = automatique : tous sauf un).</summary>
    private int _coeurs;
    public int Coeurs { get => _coeurs; set => Changer(ref _coeurs, Math.Clamp(value, 0, 256)); }
    public int CoeursEffectifs => Coeurs > 0 ? Coeurs : CompresseurParallele.CoeursAuto;
    public static int CoeursDisponibles => Environment.ProcessorCount;
    public static string CoeursDisponiblesTexte => Environment.ProcessorCount.ToString();

    /// <summary>Profils proposés dans l'interface.</summary>
    public static IReadOnlyList<KeyValuePair<ProfilCompression, string>> Profils => new[]
    {
        new KeyValuePair<ProfilCompression, string>(ProfilCompression.Aucune, L.T("s.profilAucune")),
        new KeyValuePair<ProfilCompression, string>(ProfilCompression.Rapide, L.T("s.profilRapide")),
        new KeyValuePair<ProfilCompression, string>(ProfilCompression.Equilibre, L.T("s.profilEquilibre")),
        new KeyValuePair<ProfilCompression, string>(ProfilCompression.Maximal, L.T("s.profilMaximal")),
    };

    public static string NomProfil(ProfilCompression p) => p switch
    {
        ProfilCompression.Rapide => L.T("sv.profil.rapide"),
        ProfilCompression.Equilibre => L.T("sv.profil.equilibre"),
        ProfilCompression.Maximal => L.T("sv.profil.maximal"),
        _ => L.T("sv.profil.aucune"),
    };

    /// <summary>
    /// Mode direct : udp-sender lit lui-même le fichier (comme udpcast en ligne de commande).
    /// Pas de compression, pas de vérification SHA-256, débit limité par udpcast seul.
    /// </summary>
    private bool _modeDirect;
    public bool ModeDirect { get => _modeDirect; set => Changer(ref _modeDirect, value); }

    private string _codeSalle = "";
    private byte[] _cle = Json.DeriverCle("");
    /// <summary>Code partagé avec les clients : sans le bon code, annonces et états sont ignorés.</summary>
    public string CodeSalle { get => _codeSalle; set { if (Changer(ref _codeSalle, value ?? "")) _cle = Json.DeriverCle(_codeSalle); } }

    /// <summary>
    /// Les récepteurs cherchent l'émetteur en multicast (adresse de rendez-vous) plutôt qu'en broadcast,
    /// souvent bloqué sur les réseaux d'établissement.
    /// </summary>
    private bool _rendezVousMulticast = true;
    public bool RendezVousMulticast { get => _rendezVousMulticast; set => Changer(ref _rendezVousMulticast, value); }

    /// <summary>Ne pas renvoyer un fichier aux postes qui l'ont déjà (même SHA-256).</summary>
    private bool _ignorerPresents = true;
    public bool IgnorerPresents { get => _ignorerPresents; set => Changer(ref _ignorerPresents, value); }

    // ----- Programmation -----

    private DateTime? _programmation;
    /// <summary>Date et heure de la prochaine diffusion programmée (null = aucune).</summary>
    public DateTime? Programmation
    {
        get => _programmation;
        private set { if (Changer(ref _programmation, value)) { Notifier(nameof(EstProgramme)); MajProgrammationTexte(); } }
    }
    public bool EstProgramme => Programmation != null;

    private string _programmationTexte = L.T("sv.aucuneProg");
    public string ProgrammationTexte { get => _programmationTexte; private set => Changer(ref _programmationTexte, value); }

    /// <summary>Programme la diffusion de la liste actuelle à la date indiquée (l'application doit rester ouverte).</summary>
    public void Programmer(DateTime quand)
    {
        if (quand <= DateTime.Now) throw new ArgumentException(L.T("sv.dateFuture"));
        Programmation = quand;
        Journal?.Invoke(L.F("sv.programmeeLe", quand));
        if (!EnCours && !Bloque) Statut = L.F("sv.progStatut", JourTexte(quand), quand);
    }

    public void AnnulerProgrammation()
    {
        if (Programmation == null) return;
        Programmation = null;
        Statut = L.T("sv.progAnnulee");
        Journal?.Invoke(Statut);
    }

    private void MajProgrammationTexte()
    {
        if (Programmation is not DateTime p) { ProgrammationTexte = L.T("sv.aucuneProg"); return; }
        var reste = p - DateTime.Now;
        ProgrammationTexte = L.F("sv.progTexte", JourTexte(p), p, OutilsReseau.Duree(reste < TimeSpan.Zero ? TimeSpan.Zero : reste));
    }

    private static string JourTexte(DateTime p) =>
        p.Date == DateTime.Today ? L.T("sv.aujourdhui") : p.Date == DateTime.Today.AddDays(1) ? L.T("sv.demain")
        : L.F("sv.leJour", p);

    private void VerifierProgrammation()
    {
        if (Programmation is not DateTime p) return;
        OutilsReseau.EmpecherVeille();
        MajProgrammationTexte();
        if (EnCours) return;
        if (DateTime.Now >= p)
        {
            Programmation = null;
            // Heure passée pendant une diffusion manuelle : celle-ci a déjà envoyé la liste, on ne recommence pas
            if (DateTime.Now - p > TimeSpan.FromMinutes(2))
            {
                Journal?.Invoke(L.F("sv.progDepassee", p));
                return;
            }
            Journal?.Invoke(L.T("sv.heureAtteinte"));
            Ui(() => _ = DiffuserAsync());
        }
        // Le compte à rebours est dans le bandeau de programmation, pas dans le statut : recopié chaque seconde, il
        // effaçait le résultat de la diffusion précédente et faisait parler le lecteur d'écran sans arrêt
    }

    private string? _dernierRapport;
    /// <summary>Chemin du dernier rapport HTML généré.</summary>
    public string? DernierRapport { get => _dernierRapport; private set { if (Changer(ref _dernierRapport, value)) Notifier(nameof(RapportDisponible)); } }
    public bool RapportDisponible => DernierRapport != null;

    /// <summary>Dossier des rapports de fin de diffusion.</summary>
    public string DossierRapports { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Udpcast", "Rapports");

    // ----- État affiché -----

    private bool _enCours;
    public bool EnCours { get => _enCours; private set { if (Changer(ref _enCours, value)) Notifier(nameof(Inactif)); } }
    public bool Inactif => !EnCours;

    private bool _enAttenteDeDepart;
    /// <summary>udp-sender attend des récepteurs : le bouton « Démarrer maintenant » est utile.</summary>
    public bool EnAttenteDeDepart { get => _enAttenteDeDepart; private set => Changer(ref _enAttenteDeDepart, value); }

    private string _statut = L.T("sv.pret");
    public string Statut { get => _statut; private set => Changer(ref _statut, value); }

    private bool _bloque;
    /// <summary>Le serveur n'a pas pu démarrer (port des états occupé) : il n'entend aucun poste et ne diffuse rien.</summary>
    public bool Bloque { get => _bloque; private set => Changer(ref _bloque, value); }

    /// <summary>Affiche l'échec du démarrage à la place de l'état normal ; la diffusion est alors refusée.</summary>
    public void Bloquer(string texte)
    {
        Bloque = true;
        Statut = texte;
    }

    private double _pourcentageGlobal;
    public double PourcentageGlobal { get => _pourcentageGlobal; private set => Changer(ref _pourcentageGlobal, value); }

    public int NombreClientsEnLigne => Instantane().Count(c => c.EnLigne);

    private int _nombreEnAttente;
    /// <summary>Mode pools : postes prêts qui attendent leur session.</summary>
    public int NombreEnAttente { get => _nombreEnAttente; private set => Changer(ref _nombreEnAttente, value); }

    private int _poolCourant;
    public int PoolCourant { get => _poolCourant; private set => Changer(ref _poolCourant, value); }

    private readonly object _verrouClients = new();
    private readonly HashSet<string> _mauvaisCodes = new();
    private Rapport? _rapport;

    /// <summary>Copie de la liste des clients, lisible depuis n'importe quel thread.</summary>
    private List<ClientConnu> Instantane() { lock (_verrouClients) return Clients.ToList(); }

    private static bool EstEnAttente(ClientConnu c) => c.EnLigne && !c.Servi && !c.Ecarte && c.Etat == EtatsClient.Pret;

    // ----- Cycle de vie -----

    /// <summary>Changement de langue : les textes déjà affichés sont retraduits.</summary>
    private void Retraduire()
    {
        Statut = L.Retraduire(Statut);
        MajProgrammationTexte();
        foreach (var f in Fichiers)
        {
            f.Etat = L.Retraduire(f.Etat);
            f.Detail = L.Retraduire(f.Detail);
            f.RafraichirTextes();
        }
        foreach (var c in Instantane()) c.RafraichirTextes();
        Notifier(nameof(IntrouvablesTexte));
    }

    /// <summary>Démarre la balise (annonce toutes les secondes) et l'écoute des états clients.</summary>
    public void Ouvrir()
    {
        L.Changee += Retraduire;
        OuvrirSocketEnvoi();
        // Port exclusif : si un autre serveur est déjà ouvert sur ce PC (même caché), on le signale
        // au lieu de partager le port avec lui (il recevrait une partie des états des clients).
        _ecouteEtats = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = true };
        _ecouteEtats.Client.Bind(new IPEndPoint(IPAddress.Any, Constantes.PortEtats));
        DemarrerThread("Udpcast - états clients", BoucleEtats);
        DemarrerThread("Udpcast - balise", BoucleBalise);
        OuvrirEcouteAnnonces();
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += CartesChangees;
    }

    /// <summary>Une carte réseau apparaît ou disparaît (câble, VPN, Wi-Fi) : la liste des cartes est relue.</summary>
    private void CartesChangees(object? sender, EventArgs e)
    {
        _cartesAnnonces = null;
        if (Interface.EstAuto && !_fermeture.IsCancellationRequested) OuvrirEcouteAnnonces();
    }

    // ----- Autres serveurs sur le réseau -----

    private string? _autreServeur;
    /// <summary>
    /// Autre serveur entendu avec le même code de salle (« NOM (IP) »), ou null. Les postes ne peuvent pas
    /// distinguer deux serveurs qui ont le même code : ils risquent de suivre l'autre.
    /// </summary>
    public string? AutreServeur { get => _autreServeur; private set => Changer(ref _autreServeur, value); }
    private DateTime _autreServeurVu;
    private DateTime _autreServeurSignale = DateTime.MinValue;

    /// <summary>Écoute les annonces du groupe de contrôle pour repérer un autre serveur qui a le même code.</summary>
    private void OuvrirEcouteAnnonces()
    {
        try
        {
            var s = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = false };
            s.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            s.Client.Bind(new IPEndPoint(IPAddress.Any, Constantes.PortAnnonces));
            OutilsReseau.RejoindreGroupe(s, IPAddress.Parse(Constantes.GroupeControle), Interface);
            var ancien = Interlocked.Exchange(ref _ecouteAnnonces, s);
            ancien?.Dispose();
            DemarrerThread("Udpcast - autres serveurs", () => BoucleAutresServeurs(s));
        }
        catch (SocketException) { }   // détection seulement : le serveur fonctionne sans
    }

    private void BoucleAutresServeurs(UdpClient s)
    {
        while (!_fermeture.IsCancellationRequested)
        {
            byte[] donnees;
            IPEndPoint de = new(IPAddress.Any, 0);
            try { donnees = s.Receive(ref de); }
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { return; }
            if (Json.Decoder<Annonce>(donnees, 'A', _cle, out var a) != Decodage.Valide || a == null || a.IdServeur == _idServeur)
                continue;
            _autreServeurVu = DateTime.UtcNow;
            string nom = $"{a.NomServeur} ({de.Address})";
            if (AutreServeur != nom) AutreServeur = nom;
            if ((DateTime.UtcNow - _autreServeurSignale).TotalMinutes >= 5)
            {
                _autreServeurSignale = DateTime.UtcNow;
                Journal?.Invoke(L.F("sv.autreServeur", nom));
            }
        }
    }

    private void OuvrirSocketEnvoi()
    {
        var ancien = _envoi;
        var s = new UdpClient(AddressFamily.InterNetwork);
        s.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
        s.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastLoopback, true);
        if (!Interface.EstAuto)
            s.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, Interface.Ip.GetAddressBytes());
        lock (_verrouEnvoi)
        {
            _envoi = s;
            ancien?.Dispose();
        }
    }

    /// <summary>
    /// Les boucles réseau tournent sur leurs propres threads, en priorité haute : même quand la compression
    /// occupe tous les cœurs, les états des clients sont lus et la balise part à l'heure.
    /// </summary>
    private static void DemarrerThread(string nom, Action action) =>
        new Thread(() => action()) { Name = nom, IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();

    private static Annonce AnnonceInactive() =>
        new("", -1, 0, "", 0, Constantes.PortBaseDefaut, EtatsAnnonce.Inactif, Environment.MachineName);

    private void Annoncer(Annonce a)
    {
        lock (_verrouEnvoi) _annonce = a;
        EnvoyerAnnonce();
    }

    /// <summary>Dernier numéro d'annonce : croissant, et proche de l'heure (ms) pour qu'une instance relancée reparte plus haut.</summary>
    private long _sequence;

    // Empreintes SHA-256 de la session en cours, publiées dans chaque annonce pour la vérification côté clients
    private readonly object _verrouEmpreintes = new();
    private string? _sessionEmpreintes;
    private Dictionary<int, string> _empreintes = new();
    // Cache persistant : une empreinte calculée (à l'ajout ou lors d'un envoi) resservira ensuite
    private readonly CacheEmpreintes _cacheEmpreintes = CacheEmpreintes.Ouvrir("empreintes-serveur");
    private readonly SemaphoreSlim _calculsEmpreintes = new(1);

    private void PublierEmpreinte(string session, int index, string empreinte)
    {
        lock (_verrouEmpreintes)
        {
            if (_sessionEmpreintes != session) { _sessionEmpreintes = session; _empreintes = new(); }
            _empreintes[index] = empreinte;
        }
        EnvoyerAnnonce();
    }

    /// <summary>
    /// Nombre d'empreintes publiées dans une annonce : celle du fichier annoncé et des précédents.
    /// Les clients n'ont besoin que de l'empreinte du fichier en cours (fichier déjà présent ?) et de celles
    /// des fichiers qu'ils viennent de recevoir (vérification). Publier toute la liste ferait dépasser
    /// la taille maximale d'un datagramme UDP (≈ 64 Ko, soit ≈ 850 empreintes) : plus aucune annonce ne partirait.
    /// </summary>
    internal const int FenetreEmpreintes = 8;

    /// <summary>Au-delà, le datagramme serait fragmenté en IP (perdu dès qu'un fragment manque) : on réduit.</summary>
    private const int TailleAnnonceConfortable = 8 * 1024;
    private bool _annonceTropGrandeSignalee, _annonceKoSignalee;

    /// <summary>Empreintes à publier : la fenêtre qui se termine au fichier annoncé (ou les dernières si aucun).</summary>
    internal static Dictionary<int, string>? ChoisirEmpreintes(Dictionary<int, string> toutes, int index, int fenetre)
    {
        if (toutes.Count == 0 || fenetre <= 0) return null;
        IEnumerable<KeyValuePair<int, string>> choix = index >= 0
            ? toutes.Where(e => e.Key <= index && e.Key > index - fenetre)
            : toutes.OrderByDescending(e => e.Key).Take(fenetre);
        var d = choix.ToDictionary(e => e.Key, e => e.Value);
        return d.Count > 0 ? d : null;
    }

    private void EnvoyerAnnonce()
    {
        try
        {
            Dictionary<int, string> toutes;
            string? session;
            lock (_verrouEmpreintes) { toutes = new(_empreintes); session = _sessionEmpreintes; }
            var vus = Instantane().Where(c => c.EnLigne).Select(c => c.Poste).ToArray();
            // Lecture de l'annonce, numérotation et envoi sous le même verrou : la balise ne peut plus envoyer une
            // annonce périmée après une plus récente (un poste qui la recevait abandonnait sa réception)
            lock (_verrouEnvoi)
            {
                _sequence = Math.Max(_sequence + 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                var a = _annonce with { SessionEmpreintes = session, IdServeur = _idServeur, Vus = vus, Sequence = _sequence };

                // Fenêtre d'empreintes réduite de moitié tant que le paquet est trop gros
                byte[] paquet;
                int fenetre = FenetreEmpreintes;
                while (true)
                {
                    paquet = Json.Encoder('A', a with { Empreintes = ChoisirEmpreintes(toutes, a.Index, fenetre) }, _cle);
                    if (paquet.Length <= TailleAnnonceConfortable || fenetre <= 1) break;
                    fenetre /= 2;
                }
                if (paquet.Length > TailleAnnonceConfortable && !_annonceTropGrandeSignalee)
                {
                    _annonceTropGrandeSignalee = true;
                    Journal?.Invoke(L.F("sv.annonceGrande", paquet.Length));
                }
                var groupe = new IPEndPoint(IPAddress.Parse(Constantes.GroupeControle), Constantes.PortAnnonces);
                lock (_verrouEnvoi)
                {
                    if (_envoi is not UdpClient envoi) return;
                    if (!Interface.EstAuto) { envoi.Send(paquet, paquet.Length, groupe); return; }
                    // « Automatique » : l'annonce part sur chaque carte, sinon seuls les postes du côté de la route
                    // par défaut de Windows l'entendraient
                    var cartes = _cartesAnnonces ??= OutilsReseau.AdressesMulticast();
                    int envoyes = 0;
                    foreach (var ip in cartes)
                    {
                        try
                        {
                            envoi.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, ip.GetAddressBytes());
                            envoi.Send(paquet, paquet.Length, groupe);
                            envoyes++;
                        }
                        catch (SocketException) { }   // carte qui vient de disparaître, réseau injoignable…
                    }
                    if (envoyes == 0)
                    {
                        // Aucune carte utilisable : on laisse Windows choisir
                        envoi.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, IPAddress.Any.GetAddressBytes());
                        envoi.Send(paquet, paquet.Length, groupe);
                    }
                }
            }
        }
        catch (ObjectDisposedException) { }
        catch (SocketException e)
        {
            // Une annonce qui ne part pas doit se voir : sans elle, les clients ne reçoivent rien
            if (!_annonceKoSignalee)
            {
                _annonceKoSignalee = true;
                Journal?.Invoke(L.F("sv.annonceKo", e.Message));
            }
        }
    }

    private void BoucleBalise()
    {
        while (!_fermeture.IsCancellationRequested)
        {
            EnvoyerAnnonce();
            VerifierProgrammation();
            if (AutreServeur != null && (DateTime.UtcNow - _autreServeurVu).TotalSeconds > 15)
                Ui(() => AutreServeur = null);
            if (EnCours) OutilsReseau.EmpecherVeille();
            // Un client silencieux depuis 10 s est considéré hors ligne
            Ui(() =>
            {
                foreach (var c in Instantane())
                {
                    c.EnLigne = (DateTime.UtcNow - c.DernierContact).TotalSeconds < 10;
                    if (!c.EnLigne) c.EnAttenteDepuis = null;
                }
                Notifier(nameof(NombreClientsEnLigne));
                NombreEnAttente = Instantane().Count(EstEnAttente);
            });
            _fermeture.Token.WaitHandle.WaitOne(1000);
        }
    }

    private void BoucleEtats()
    {
        while (!_fermeture.IsCancellationRequested)
        {
            UdpReceiveResult r;
            try
            {
                var de = new IPEndPoint(IPAddress.Any, 0);
                var donnees = _ecouteEtats!.Receive(ref de);   // bloquant, sur ce thread dédié
                r = new UdpReceiveResult(donnees, de);
            }
            catch (SocketException) when (_fermeture.IsCancellationRequested) { return; }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { continue; }

            string ip = r.RemoteEndPoint.Address.ToString();
            var recuA = DateTime.UtcNow;
            var resultat = Json.Decoder<EtatClient>(r.Buffer, 'E', _cle, out var etat);
            if (resultat == Decodage.MauvaisCode)
            {
                if (_mauvaisCodes.Add(ip)) Journal?.Invoke(L.F("sv.mauvaisCode", ip));
                continue;
            }
            if (resultat != Decodage.Valide || etat == null) continue;
            Ui(() =>
            {
                lock (_verrouClients)
                {
                    var c = Clients.FirstOrDefault(x => x.Ip == ip && x.Poste == etat.Poste);
                    if (c == null)
                    {
                        c = new ClientConnu(etat.Poste, ip);
                        Clients.Add(c);
                        Journal?.Invoke(L.F("sv.nouveauClient", etat.Poste, ip));
                    }
                    c.DernierContact = recuA;
                    c.EnLigne = true;
                    c.Etat = etat.Message is { Length: > 0 } ? $"{etat.Etat} : {etat.Message}" : etat.Etat;
                    c.Fichier = etat.Fichier ?? "";
                    c.Pourcentage = etat.Taille > 0 ? 100.0 * etat.Octets / etat.Taille : 0;
                    c.Session = etat.Session;
                    c.Reussis = etat.Reussis;
                    c.Presents = etat.Presents;
                    if (etat.Etat == EtatsClient.Pret) c.EnAttenteDepuis ??= DateTime.UtcNow;
                    else c.EnAttenteDepuis = null;
                }
                Notifier(nameof(NombreClientsEnLigne));
            });
        }
    }

    // ----- Diffusion -----

    /// <summary>
    /// Ajoute tout un dossier (sous-dossiers compris) en conservant l'arborescence :
    /// « D:\Exports\MaVM\Virtual Hard Disks\disque.vhdx » est transmis comme « MaVM/Virtual Hard Disks/disque.vhdx ».
    /// Pratique pour une VM exportée de Hyper-V ou de VirtualBox.
    /// </summary>
    public int AjouterDossier(string dossier)
    {
        if (EnCours || !Directory.Exists(dossier)) return 0;
        string racine = Path.GetFullPath(dossier).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string parent = Path.GetDirectoryName(racine) ?? racine;
        int n = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };
        foreach (var f in Directory.EnumerateFiles(racine, "*", options).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            if (AjouterFichier(f, Path.GetRelativePath(parent, f))) n++;
        return n;
    }

    /// <summary>Ajoute un fichier ; <paramref name="relatif"/> = chemin à recréer chez les clients (sinon le nom seul).</summary>
    public bool AjouterFichier(string chemin, string? relatif = null)
    {
        if (EnCours || !File.Exists(chemin)) return false;
        if (Fichiers.Any(f => string.Equals(f.Chemin, Path.GetFullPath(chemin), StringComparison.OrdinalIgnoreCase))) return false;
        var f = new FichierDiffusion(chemin, relatif);
        Fichiers.Add(f);
        if (!ModeDirect) _ = CalculerEmpreinte(f);
        return true;
    }

    /// <summary>
    /// Calcule l'empreinte d'un fichier ajouté, en tâche de fond et un fichier à la fois.
    /// Elle permet de reconnaître dès le premier envoi les postes qui ont déjà le fichier.
    /// </summary>
    private async Task CalculerEmpreinte(FichierDiffusion f)
    {
        if (_cacheEmpreintes.Lire(f.Chemin) != null) { Ui(() => f.Detail = L.T("sv.shaConnu")); return; }
        bool relancer = false;
        try { await _calculsEmpreintes.WaitAsync(_fermeture.Token); }
        catch (OperationCanceledException) { return; }
        try
        {
            // Pas pendant une diffusion : relire d'autres gros fichiers sur le même disque ferait chuter le débit
            // (et l'envoi calcule de toute façon l'empreinte du fichier envoyé)
            while (EnCours) await Task.Delay(1000, _fermeture.Token);
            if (!Fichiers.Contains(f) || _cacheEmpreintes.Lire(f.Chemin) != null) return;
            using var annulation = CancellationTokenSource.CreateLinkedTokenSource(_fermeture.Token);
            _calculAnnulation = annulation;
            int dernier = -1;
            var e = await _cacheEmpreintes.Calculer(f.Chemin, x =>
            {
                int pct = (int)(x * 100);
                if (pct != dernier && !EnCours) { dernier = pct; Ui(() => f.Detail = L.F("sv.shaCalcul", pct)); }
            }, annulation.Token);
            Ui(() => { if (!EnCours) f.Detail = e != null ? L.T("sv.shaConnu") : ""; });
        }
        catch (OperationCanceledException) { relancer = !_fermeture.IsCancellationRequested; }   // diffusion lancée : reprise après
        finally { _calculAnnulation = null; _calculsEmpreintes.Release(); }
        if (relancer) _ = CalculerEmpreinte(f);
    }

    /// <summary>
    /// Lance la diffusion.
    /// Mode normal : envoie tous les fichiers à tous les postes, puis s'arrête.
    /// Mode pools : salle d'attente ; dès que X postes sont prêts, ils reçoivent tous les fichiers
    /// (une « session »), puis le serveur attend les X suivants, jusqu'au clic sur « Arrêter ».
    /// À la fin, un rapport HTML + CSV est enregistré dans <see cref="DossierRapports"/>.
    /// </summary>
    public Task DiffuserAsync()
    {
        if (EnCours) return DiffusionEnCours ?? Task.CompletedTask;
        if (Bloque) return Task.CompletedTask;
        return DiffusionEnCours = DiffuserInterneAsync();
    }

    /// <summary>
    /// La diffusion en cours (ou la dernière) : à attendre après <see cref="Arreter"/> avant de fermer l'application,
    /// pour que le rapport de ce qui a déjà été envoyé soit écrit.
    /// </summary>
    public Task? DiffusionEnCours { get; private set; }

    private async Task DiffuserInterneAsync()
    {
        if (EnCours) return;
        DerniereDiffusionReussie = false;
        if (Fichiers.Count == 0)
        {
            // Diffusion programmée ou « --diffuser » sur une liste vide : on le dit, au lieu de ne rien faire
            Statut = L.T("sv.listeVide");
            Journal?.Invoke(Statut);
            return;
        }
        EnCours = true;
        _calculAnnulation?.Cancel();   // calcul d'empreinte en tâche de fond : repris après la diffusion
        bool toutReussi = true;
        bool erreur = false;
        _postesForces = null;
        _aucunRecepteur = false;
        // Mode pools : membres du pool en cours d'envoi (null en salle d'attente). Un arrêt en salle d'attente est la
        // fin normale d'une diffusion par pools ; un arrêt pendant un envoi, une vraie interruption.
        List<ClientConnu>? poolEnCours = null;
        string sessionPool = "";
        int numeroPool = 0;
        var postesPools = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // postes passés par au moins un groupe
        _diffusion = new CancellationTokenSource();
        var jeton = _diffusion.Token;
        var liste = Fichiers.ToList();
        foreach (var c in Instantane()) { c.Retards = 0; c.Abandonne = false; c.Manque = null; }   // alertes comptées sur toute la diffusion
        string? descCompression = Compression && !ModeDirect ? L.F("sv.descCompression", NomProfil(Profil), CoeursEffectifs) : null;
        var rapport = new Rapport(DateTime.Now, liste, ModePools, descCompression, !ModeDirect, DebitMbits);
        _rapport = rapport;
        string? sessionNormale = null;
        Journal?.Invoke(L.F("sv.debut", liste.Count, OutilsReseau.Taille(liste.Sum(f => f.Taille)))
                        + (ModePools ? L.F("sv.debutPools", TaillePool) : "")
                        + (ModeDirect ? L.T("sv.debutDirect") : Compression ? $", {descCompression}" : ""));

        try
        {
            if (!ModePools)
            {
                sessionNormale = NouvelleSession();
                await DiffuserListe(sessionNormale, liste, null, 0, jeton);
                if (!_aucunRecepteur) await AttendreFinClients(null, jeton);
                // Réussie si udp-sender a tout envoyé ET si chaque poste de la diffusion a tout reçu et vérifié
                // (le code d'udp-sender seul ignorait les échecs de vérification ou d'écriture côté postes)
                var participants = Instantane().Where(c => c.Session == sessionNormale).ToList();
                toutReussi = liste.All(f => f.Reussi) && participants.Count > 0
                             && participants.All(c => c.Reussis >= liste.Count);
            }
            else
            {
                foreach (var c in Instantane()) { c.Servi = false; c.Pool = 0; c.Tentatives = 0; c.Ecarte = false; }
                for (int numero = 1; !jeton.IsCancellationRequested; numero++)
                {
                    var membres = await SalleAttente(numero, jeton);
                    if (membres == null) break;   // fin automatique : salle d'attente vide (lancement programmé)
                    PoolCourant = numero;
                    _postesForces = null;   // un départ forcé ne vaut que pour son pool
                    _aucunRecepteur = false;
                    foreach (var m in membres) { m.Pool = numero; postesPools.Add(m.Poste); }
                    var noms = membres.Select(m => m.Poste).ToArray();
                    Journal?.Invoke(L.F("sv.pool", numero, string.Join(", ", noms)));

                    string session = NouvelleSession();
                    (poolEnCours, sessionPool, numeroPool) = (membres, session, numero);
                    await DiffuserListe(session, liste, noms, numero, jeton);
                    await AttendreFinClients(membres, jeton);   // réception et vérification SHA-256 terminées

                    int servis = 0;
                    foreach (var m in membres)
                    {
                        m.Servi = m.Session == session && m.Reussis >= liste.Count;
                        if (m.Servi) servis++;
                        else
                        {
                            // Échec : le poste retourne en salle d'attente, mais pas sans fin (disque plein, fichier
                            // manquant : il échouerait à chaque groupe, et --diffuser ne se terminerait jamais)
                            m.Pool = 0;
                            if (++m.Tentatives >= TentativesPool)
                            {
                                m.Ecarte = true;
                                Journal?.Invoke(L.F("sv.posteEcarte", m.Poste, m.Tentatives));
                            }
                        }
                        rapport.AjouterPoste(m.Poste, m.Ip, numero, m.Session == session ? m.Reussis : 0, m.Etat, alerte: m.Alerte);
                    }
                    poolEnCours = null;
                    Journal?.Invoke(L.F("sv.poolTermine", numero, servis, membres.Count));
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            // Erreur imprévue : la diffusion s'arrête, mais comme une interruption (rapport « arrêtée », échec),
            // jamais comme une réussite ; et sans boîte de dialogue qui bloquerait un lancement automatique
            erreur = true;
            Journal?.Invoke(L.F("sv.erreurInattendue", e.Message));
        }
        finally
        {
            Annoncer(AnnonceInactive());
            EnAttenteDeDepart = false;
            PoolCourant = 0;
            // Pools arrêtés en salle d'attente : fin normale, pas une interruption
            bool interrompu = erreur || jeton.IsCancellationRequested && (!ModePools || poolEnCours != null);
            if (poolEnCours != null)
            {
                // Pool interrompu : ses postes figurent au rapport avec ce qu'ils ont reçu
                toutReussi = false;
                foreach (var m in poolEnCours)
                    rapport.AjouterPoste(m.Poste, m.Ip, numeroPool, m.Session == sessionPool ? m.Reussis : 0, m.Etat, alerte: m.Alerte);
            }
            // Mode pools : réussie si chaque poste passé par un groupe a fini par tout recevoir (un échec rattrapé
            // au groupe suivant n'en est pas un), et si au moins un poste a été servi
            if (ModePools)
                toutReussi &= postesPools.Count > 0
                              && Instantane().Where(c => postesPools.Contains(c.Poste)).All(c => c.Servi);
            DerniereDiffusionReussie = toutReussi && !interrompu && !_aucunRecepteur;
            // Postes qui n'ont pas tout reçu : signalés (rouge, « incomplet ») jusqu'à la diffusion suivante
            var incomplets = sessionNormale != null
                ? Instantane().Where(c => c.Session == sessionNormale && c.Reussis < liste.Count).ToList()
                : Instantane().Where(c => postesPools.Contains(c.Poste) && !c.Servi).ToList();
            foreach (var c in incomplets)
            {
                int recus = c.Session == sessionNormale || c.Session == sessionPool ? c.Reussis : 0;
                Ui(() => c.Manque = (recus, liste.Count));
            }
            Statut = interrompu ? L.T("sv.arretee")
                   : incomplets.Count > 0 ? L.F("sv.termineeEchecs", incomplets.Count)
                   : !DerniereDiffusionReussie ? L.T("sv.termineeIncomplete")
                   : L.T("sv.terminee");
            Journal?.Invoke(Statut);

            if (sessionNormale != null)
                foreach (var c in Instantane())
                    rapport.AjouterPoste(c.Poste, c.Ip, 0, c.Session == sessionNormale ? c.Reussis : 0, c.Etat,
                                         participe: c.Session == sessionNormale, alerte: c.Alerte);
            try
            {
                DernierRapport = rapport.Enregistrer(DossierRapports, arrete: interrompu);
                Journal?.Invoke(L.F("sv.rapport", DernierRapport));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                DernierRapport = null;   // le bouton n'ouvre pas l'ancien rapport comme s'il était celui-ci
                Journal?.Invoke(L.F("sv.rapportKo", e.Message));
            }
            EnCours = false;
        }
    }

    private static string NouvelleSession() => Guid.NewGuid().ToString("N")[..8];

    /// <summary>
    /// Après le dernier fichier, attend que les clients aient fini d'écrire et de vérifier
    /// (au plus 2 minutes), pour que leur résultat final soit connu.
    /// </summary>
    private async Task AttendreFinClients(List<ClientConnu>? membres, CancellationToken jeton)
    {
        var limite = DateTime.UtcNow.AddMinutes(2);
        await Task.Delay(2500, jeton);
        while (DateTime.UtcNow < limite)
        {
            var concernes = membres ?? Instantane();
            if (!concernes.Any(c => c.EnLigne && (c.Etat == EtatsClient.Reception || c.Etat == EtatsClient.Verification
                                                  || c.Etat == EtatsClient.Connexion)))
                return;
            Statut = L.T("sv.attenteFin");
            await Task.Delay(1000, jeton);
        }
    }

    /// <summary>
    /// Mode pools : fin de la diffusion quand plus aucun poste n'attend depuis ce délai (null = jamais, l'enseignant
    /// clique sur « Arrêter »). Sert au lancement par le Planificateur de tâches, où personne n'est là pour arrêter.
    /// Un pool incomplet part aussi après ce délai.
    /// </summary>
    public TimeSpan? FinSalleVide { get; set; }

    /// <summary>
    /// Abandon de la diffusion si udp-sender n'a pu démarrer aucun transfert pendant ce délai (null = attendre sans
    /// fin) : postes éteints, ou pare-feu des postes bloquant udpcast. udp-sender, lui, attend indéfiniment tant
    /// qu'aucun récepteur ne se connecte. Sert au lancement par le Planificateur de tâches.
    /// </summary>
    public TimeSpan? DelaiSansRecepteur { get; set; }

    /// <summary>Mode pools : nombre de groupes ratés après lequel un poste est écarté de la diffusion.</summary>
    public const int TentativesPool = 2;

    private volatile bool _aucunRecepteur;

    /// <summary>Résultat de la dernière diffusion : tous les fichiers envoyés (et, en mode pools, tous les postes servis).</summary>
    public bool DerniereDiffusionReussie { get; private set; }

    /// <summary>
    /// Attend que X postes soient prêts (ou le délai écoulé) et renvoie les membres du pool,
    /// ou null si la diffusion doit se terminer (<see cref="FinSalleVide"/>).
    /// </summary>
    private async Task<List<ClientConnu>?> SalleAttente(int numero, CancellationToken jeton)
    {
        var videDepuis = DateTime.UtcNow;
        while (true)
        {
            var clients = Instantane();
            var enAttente = clients.Where(EstEnAttente).OrderBy(c => c.EnAttenteDepuis).ToList();
            var servis = clients.Where(c => c.Servi).Select(c => c.Poste).ToArray();
            // Message destiné aux clients : envoyé dans les deux langues, séparé par « | » (le client affiche le sien)
            string message = L.Bilingue("sv.salleMsg", numero, TaillePool, enAttente.Count);
            Statut = L.F("sv.salleStatut", numero, enAttente.Count, TaillePool, servis.Length);
            Annoncer(new Annonce("", -1, 0, "", 0, PortBase, EtatsAnnonce.SalleAttente, Environment.MachineName,
                                 Pool: numero, Message: message, Exclus: servis));

            if (enAttente.Count >= TaillePool)
                return enAttente.Take(TaillePool).ToList();
            if (enAttente.Count > 0 && AttentePool > 0 &&
                (DateTime.UtcNow - enAttente[0].EnAttenteDepuis!.Value).TotalSeconds >= AttentePool)
            {
                Journal?.Invoke(L.F("sv.delaiPool", numero, enAttente.Count));
                return enAttente;
            }
            if (FinSalleVide is TimeSpan fin)
            {
                if (enAttente.Count > 0 && DateTime.UtcNow - enAttente[0].EnAttenteDepuis!.Value >= fin)
                {
                    Journal?.Invoke(L.F("sv.delaiPool", numero, enAttente.Count));
                    return enAttente;
                }
                if (enAttente.Count > 0) videDepuis = DateTime.UtcNow;
                else if (DateTime.UtcNow - videDepuis >= fin)
                {
                    Journal?.Invoke(L.F("sv.finSalleVide", OutilsReseau.Duree(fin)));
                    return null;
                }
            }
            await Task.Delay(1000, jeton);
        }
    }

    /// <summary>Envoie la liste de fichiers, l'un après l'autre, aux postes indiqués (null = tous).</summary>
    private async Task DiffuserListe(string session, List<FichierDiffusion> liste, string[]? postes, int pool, CancellationToken jeton)
    {
        foreach (var f in liste) ActualiserFichier(f);
        long total = liste.Sum(f => f.Taille), dejaEnvoye = 0;
        Ui(() => { foreach (var f in liste) f.Reinitialiser(); PourcentageGlobal = 0; });

        // Empreintes déjà connues (envoi précédent, pool précédent) : publiées tout de suite
        lock (_verrouEmpreintes)
        {
            _sessionEmpreintes = session;
            _empreintes = new();
            for (int i = 0; i < liste.Count; i++)
                if (_cacheEmpreintes.Lire(liste[i].Chemin) is string e)
                    _empreintes[i] = e;
        }

        int suivant = 0;   // premier fichier pas encore inscrit au rapport
        try
        {
        for (int i = 0; i < liste.Count && !jeton.IsCancellationRequested; i++)
        {
            var f = liste[i];
            var annonce = new Annonce(session, i, liste.Count, f.Nom, f.Taille, PortBase, EtatsAnnonce.Attente,
                                      Environment.MachineName, postes, pool,
                                      Compression: ModeDirect || !Compression ? null : "gzip",
                                      Verification: !ModeDirect,
                                      RendezVous: RendezVousMulticast ? Constantes.GroupeRendezVous : null,
                                      ForcerEnvoi: !IgnorerPresents);
            long avant = dejaEnvoye;
            bool ok = await EnvoyerFichier(f, annonce,
                                           octets => Ui(() => PourcentageGlobal = total > 0 ? 100.0 * (avant + octets) / total : 100),
                                           jeton);
            dejaEnvoye += f.Taille;
            _rapport?.AjouterEnvoi(pool, f);
            suivant = i + 1;
            Ui(() => PourcentageGlobal = total > 0 ? 100.0 * dejaEnvoye / total : 100);
            if (_aucunRecepteur) break;   // inutile d'attendre encore les mêmes postes pour chaque fichier
            if (!ok && !jeton.IsCancellationRequested)
                Journal?.Invoke(L.F("sv.echecSuivant", f.Nom));
            if (i < liste.Count - 1) await Task.Delay(1500, jeton);   // laisse les clients se préparer
        }
        }
        catch (OperationCanceledException)
        {
            // Arrêt pendant l'attente des postes : la ligne ne reste pas « En attente… », et les fichiers non envoyés
            // figurent au rapport (« arrêtée »)
            for (int k = suivant; k < liste.Count; k++)
            {
                var g = liste[k];
                if (k == suivant) Ui(() => { if (!g.Termine) g.Etat = L.T("sv.arrete"); });
                _rapport?.AjouterEnvoi(pool, g);
            }
            throw;
        }
    }

    private async Task<bool> EnvoyerFichier(FichierDiffusion f, Annonce annonce, Action<long> progression, CancellationToken jeton)
    {
        if (!File.Exists(f.Chemin))
        {
            Ui(() => f.Etat = L.T("sv.introuvable"));
            return false;
        }

        // 1. Annonce : les clients lancent udp-receiver. Le fichier a pu changer depuis le début de la diffusion
        //    (mode pools : des heures plus tard) : l'annonce porte sa taille actuelle.
        if (ActualiserFichier(f))
        {
            annonce = annonce with { Taille = f.Taille };
            // Empreinte publiée au début de la liste : périmée, elle ferait garder l'ancienne version aux postes
            lock (_verrouEmpreintes) if (_sessionEmpreintes == annonce.Session) _empreintes.Remove(annonce.Index);
        }
        Ui(() => f.Etat = L.T("sv.attenteRecepteurs"));
        string prefixe = annonce.Pool > 0 ? L.F("sv.prefixePool", annonce.Pool) : "";
        Statut = L.F("sv.statutAttente", prefixe, annonce.Index + 1, annonce.Nombre, f.Nom);
        Annoncer(annonce);
        await Task.Delay(2000, jeton);

        // 2. Lancement d'udp-sender (sauf si tous les postes visés ont déjà le fichier).
        //    Mode normal : udp-sender lit un tube nommé que l'application remplit (lecture, SHA-256,
        //    compression éventuelle, limitation de débit). Mode direct : udp-sender lit le fichier.
        using var tube = ModeDirect ? null : new TubeEmission();
        string source = tube?.Chemin ?? OutilsReseau.CheminPourUdpcast(f.Chemin);
        var args = new List<string> { "--file", source, "--portbase", PortBase.ToString() };
        string? itf = Interface.ArgumentUdpcast;
        if (itf == null && OperatingSystem.IsWindows())
        {
            // « Automatique » : on prend la carte par laquelle répondent les clients connus
            var ipClient = Instantane().Where(c => c.EnLigne).Select(c => IPAddress.TryParse(c.Ip, out var a) ? a : null).FirstOrDefault(a => a != null);
            if (ipClient != null && OutilsReseau.IpLocaleVers(ipClient) is IPAddress locale && !IPAddress.IsLoopback(locale))
                itf = locale.ToString();
        }
        if (itf != null) args.AddRange(new[] { "--interface", itf });
        if (annonce.RendezVous != null) args.AddRange(new[] { "--mcast-rdv-address", annonce.RendezVous });
        if (DebitMbits > 0) args.AddRange(new[] { "--max-bitrate", $"{DebitMbits}m" });
        if (FullDuplex) args.Add("--full-duplex");
        // Postes visés, et parmi eux ceux qui ont déjà le fichier (ils l'ont signalé depuis l'annonce)
        var cibles = Instantane().Where(c => annonce.Postes != null
                ? annonce.Postes.Contains(c.Poste)
                : c.EnLigne && c.Etat != EtatsClient.Desactive
                  && !c.Etat.StartsWith(EtatsClient.Erreur, StringComparison.Ordinal)).ToList();   // un poste en erreur ne bloque pas les autres
        int dejaLa = IgnorerPresents
            ? cibles.Count(c => c.Session == annonce.Session && c.Presents?.Contains(annonce.Index) == true) : 0;
        // Tous les postes visés l'ont déjà : udp-sender attendrait sans fin des récepteurs qui ne viendront pas
        // (quel que soit le mode de départ)
        if (dejaLa > 0 && dejaLa == cibles.Count)
        {
            Journal?.Invoke(L.F("sv.presentTous", f.Nom, dejaLa));
            f.Reussi = true;
            f.DejaPresent = true;
            f.Empreinte = _cacheEmpreintes.Lire(f.Chemin);
            Ui(() => { f.Etat = L.T("sv.presentTousEtat"); f.Pourcentage = 100; f.Detail = ""; f.Termine = true; });
            return true;
        }
        if (dejaLa > 0) Journal?.Invoke(L.F("sv.presentCertains", f.Nom, dejaLa, cibles.Count - dejaLa));
        int min = annonce.Postes != null ? Math.Max(1, cibles.Count(c => c.EnLigne) - dejaLa)    // pool : ses membres encore en ligne qui n'ont pas le fichier
                : AttendreTousLesClients ? cibles.Count - dejaLa
                : MinRecepteurs;
        // « Démarrer maintenant » vaut pour la suite de la diffusion : les fichiers suivants partent dès que les
        // postes du départ forcé sont de nouveau là, au lieu d'attendre encore ceux qui manquaient
        if (_postesForces is HashSet<string> forces)
        {
            // Postes du départ forcé encore en ligne et qui n'ont pas ce fichier
            int force = Math.Max(1, cibles.Count(c => c.EnLigne && forces.Contains(c.Ip)
                                                       && !(c.Session == annonce.Session && c.Presents?.Contains(annonce.Index) == true)));
            min = Math.Min(min, force);
        }
        if (min > 0) args.AddRange(new[] { "--min-receivers", min.ToString() });
        if (AttenteMax > 0) args.AddRange(new[] { "--max-wait", AttenteMax.ToString() });

        using var p = new ProcessusUdpcast();
        _processus = p;
        var chrono = new Chrono();
        void Avancer(long octets)
        {
            progression(octets);
            var detail = chrono.Texte(octets, f.Taille);
            if (detail is { Length: > 0 } && f.Renvois >= 0.1) detail += L.F("sv.renvois", f.Renvois);
            Ui(() =>
            {
                f.Pourcentage = f.Taille > 0 ? 100.0 * octets / f.Taille : 100;
                if (detail != null) f.Detail = detail;
            });
        }
        var participants = new Dictionary<int, string>();   // n° udpcast -> IP du récepteur
        _participants = participants;
        p.Renvois += pct => Ui(() => f.Renvois = pct);
        p.Ligne += ligne =>
        {
            Journal?.Invoke(ligne);
            SuivreRecepteurs(ligne, participants, f.Debut);
            if (ligne.StartsWith("Starting transfer", StringComparison.Ordinal))
            {
                EnAttenteDeDepart = false;
                f.Debut = DateTime.Now;
                Annoncer(annonce with { Etat = EtatsAnnonce.Transfert });
                Ui(() => f.Etat = L.T("sv.envoi"));
                Statut = L.F("sv.statutEnvoi", prefixe, annonce.Index + 1, annonce.Nombre, f.Nom);
            }
        };
        if (tube == null) p.Progression += Avancer;   // mode direct : progression lue dans udpcast

        EnAttenteDeDepart = true;   // avant le lancement : « Starting transfer » peut être lu tout de suite
        try
        {
            p.Demarrer(ExecutablesUdpcast.Chemin("udp-sender"), args);
        }
        catch (Exception e)
        {
            EnAttenteDeDepart = false;
            Journal?.Invoke(L.F("sv.lancementKo", e.Message));
            Ui(() => f.Etat = L.T("sv.erreurLancement"));
            return false;
        }
        Journal?.Invoke("> " + p.LigneDeCommande);
        bool sansRecepteur = false;
        using var garde = DelaiSansRecepteur is TimeSpan delai
            ? new Timer(_ =>
              {
                  if (f.Debut != null) return;
                  sansRecepteur = true;
                  _aucunRecepteur = true;
                  Journal?.Invoke(L.F("sv.aucunRecepteur", OutilsReseau.Duree(delai)));
                  p.Arreter();
              }, null, delai, Timeout.InfiniteTimeSpan)
            : null;

        Task<(string? Empreinte, long Compresses)>? pompe = tube == null ? null
            : Task.Run(() => Pomper(f, annonce.Taille, tube, p, Avancer, jeton));

        int code;
        string? empreinte = null;
        long compresses = 0;
        string? erreurPompe = null;
        using (jeton.Register(p.Arreter))
        {
            if (pompe != null)
            {
                try { (empreinte, compresses) = await pompe; }
                catch (Exception e)
                {
                    // Toute erreur de lecture (droits insuffisants, fichier chiffré ou verrouillé…) fait échouer ce
                    // fichier seulement : la diffusion passe au suivant au lieu de s'arrêter
                    erreurPompe = e.Message;
                    p.Arreter();
                }
            }
            code = await p.Fin;
        }
        _processus = null;
        EnAttenteDeDepart = false;
        f.Fin = DateTime.Now;

        // « Starting transfer » vu : sans lui, udp-sender est sorti (code 0) faute de récepteur, rien n'est parti
        bool ok = code == 0 && erreurPompe == null && !jeton.IsCancellationRequested && f.Debut != null;
        if (ok && empreinte != null)
        {
            f.Empreinte = empreinte;
            _cacheEmpreintes.Ecrire(f.Chemin, empreinte);
            PublierEmpreinte(annonce.Session, annonce.Index, empreinte);
            if (compresses > 0 && f.Taille > 0)
                Journal?.Invoke(L.F("sv.apresCompression", f.Nom, OutilsReseau.Taille(compresses), 100.0 * compresses / f.Taille));
        }
        if (erreurPompe != null && !jeton.IsCancellationRequested)
            Journal?.Invoke(L.F("sv.erreurLecture", f.Nom, erreurPompe));
        f.Reussi = ok;
        f.OctetsReseau = compresses > 0 ? compresses : f.Taille;
        Ui(() =>
        {
            f.Etat = jeton.IsCancellationRequested ? L.T("sv.arrete") : ok ? L.T("sv.envoye")
                   : sansRecepteur ? L.T("sv.aucunPoste") : erreurPompe != null ? L.T("sv.erreurLectureEtat") : L.F("sv.echecCode", code);
            if (ok) { f.Pourcentage = 100; f.Termine = true; }
            if (ok && f.Debut != null)
            {
                double s = (f.Fin!.Value - f.Debut.Value).TotalSeconds;
                if (s > 0) f.Detail = L.F(empreinte != null ? "sv.moyenneSha" : "sv.moyenne",
                                          f.Taille / s / (1 << 20), OutilsReseau.Duree(TimeSpan.FromSeconds(s)));
            }
        });
        return ok;
    }

    private static readonly System.Text.RegularExpressions.Regex ReConnexion = new(@"New connection from (\S+)\s+\(#(\d+)\)");
    private static readonly System.Text.RegularExpressions.Regex ReAttente = new(@"Timeout notAnswered=\[([\d,]*)\] notReady=\[([\d,]*)\]");
    private static readonly System.Text.RegularExpressions.Regex ReAbandon = new(@"Dropping client #(\d+)");

    /// <summary>
    /// Les premières secondes de chaque fichier, udp-sender attend presque toujours les récepteurs (ouverture du
    /// fichier, mise en route) : ces attentes-là ne disent rien de la santé du poste et ne sont pas comptées.
    /// </summary>
    private static readonly TimeSpan AttentesIgnorees = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Repère dans les messages d'udp-sender les récepteurs qui le font attendre (pertes, disque ou
    /// processeur saturé, carte réseau lente) : ce sont eux qui font baisser le débit de toute la salle.
    /// </summary>
    private void SuivreRecepteurs(string ligne, Dictionary<int, string> participants, DateTime? debutTransfert)
    {
        var m = ReConnexion.Match(ligne);
        if (m.Success) { lock (participants) participants[int.Parse(m.Groups[2].Value)] = m.Groups[1].Value; return; }

        IEnumerable<int> numeros;
        bool abandon = false;
        if ((m = ReAttente.Match(ligne)).Success)
        {
            if (debutTransfert is not DateTime debut || DateTime.Now - debut < AttentesIgnorees) return;
            numeros = (m.Groups[1].Value + "," + m.Groups[2].Value).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).Distinct();
        }
        else if ((m = ReAbandon.Match(ligne)).Success) { numeros = new[] { int.Parse(m.Groups[1].Value) }; abandon = true; }
        else return;

        foreach (var n in numeros)
        {
            string? ip;
            lock (participants) participants.TryGetValue(n, out ip);
            if (ip == null) continue;
            // Même IP qu'une ancienne entrée (bail DHCP, poste renommé) : le poste en ligne, contacté le plus récemment
            var c = Instantane().Where(x => x.Ip == ip).OrderByDescending(x => x.EnLigne).ThenByDescending(x => x.DernierContact).FirstOrDefault();
            if (c == null) continue;
            if (abandon) Journal?.Invoke(L.F("sv.retire", c.Poste, ip));
            else if (c.Retards == ClientConnu.SeuilLent - 1) Journal?.Invoke(L.F("sv.ralentit", c.Poste, ip));
            Ui(() => { if (abandon) c.Abandonne = true; else c.Retards++; });
        }
    }

    /// <summary>
    /// Lit le fichier, calcule son SHA-256, le compresse éventuellement, et l'écrit dans le tube
    /// d'udp-sender en respectant le débit maximum. Renvoie l'empreinte et le nombre d'octets envoyés.
    /// </summary>
    private async Task<(string?, long)> Pomper(FichierDiffusion f, long tailleAnnoncee, TubeEmission tube, ProcessusUdpcast p,
                                                Action<long> avancer, CancellationToken jeton)
    {
        long lusTotal = 0;
        void Compter(long octets)
        {
            lusTotal = octets;
            // Le fichier grossit pendant l'envoi : inutile d'envoyer des données que les clients refuseront
            if (octets > tailleAnnoncee) throw new IOException(L.F("sv.tailleLue", octets, tailleAnnoncee));
            avancer(octets);
        }
        var flux = await tube.AttendreConnexion(p.Fin, jeton);
        var dateAvant = File.GetLastWriteTimeUtc(f.Chemin);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        double debit = DebitMbits > 0 ? DebitMbits * 1_000_000 / 8.0 : 0;
        var limite = new FluxLimite(flux, debit);
        await using (var source = new FileStream(f.Chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                                                 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous))
        {
            if (Compression)
            {
                // Compression sur plusieurs cœurs (morceaux de 4 Mo compressés en parallèle)
                await CompresseurParallele.Copier(source, sha, limite, Profil, CoeursEffectifs, Compter, jeton);
            }
            else
            {
                var tampon = new byte[1 << 20];
                long lus = 0;
                int n;
                while ((n = await source.ReadAsync(tampon, jeton)) > 0)
                {
                    sha.AppendData(tampon, 0, n);
                    await limite.WriteAsync(tampon.AsMemory(0, n), jeton);
                    lus += n;
                    Compter(lus);
                }
            }
        }
        // Fichier modifié pendant l'envoi : les clients le rejetteront. L'envoi échoue (udp-sender est arrêté)
        // au lieu d'être déclaré réussi.
        if (lusTotal != tailleAnnoncee)
            throw new IOException(L.F("sv.tailleLue", lusTotal, tailleAnnoncee));
        // Modifié sur place sans changer de taille (VHDX de taille fixe) : l'empreinte d'un contenu mélangé ne doit
        // ni être publiée ni entrer dans le cache
        if (File.GetLastWriteTimeUtc(f.Chemin) != dateAvant)
            throw new IOException(L.F("sv.modifiePendant", f.Nom));
        await limite.FlushAsync(jeton);
        if (flux is NamedPipeServerStream np && OperatingSystem.IsWindows())
            np.WaitForPipeDrain();                        // udp-sender a tout lu avant la fermeture
        await flux.DisposeAsync();                        // fin de fichier pour udp-sender
        return (Convert.ToHexString(sha.GetHashAndReset()), Compression ? limite.Ecrits : 0);
    }

    /// <summary>Relit le fichier sur le disque ; s'il a changé depuis son ajout, le signale.</summary>
    private bool ActualiserFichier(FichierDiffusion f)
    {
        long avant = f.Taille;
        if (!f.Actualiser()) return false;
        Journal?.Invoke(L.F("sv.modifie", f.Nom, OutilsReseau.Taille(avant), OutilsReseau.Taille(f.Taille)));
        return true;
    }

    /// <summary>Récepteurs connectés à l'udp-sender en cours (n° udpcast → IP), pour mémoriser un départ forcé.</summary>
    private volatile Dictionary<int, string>? _participants;

    /// <summary>
    /// Après « Démarrer maintenant » : IP des postes connectés à ce moment. Les fichiers suivants de la même diffusion
    /// (ou du même pool) partent dès que ceux d'entre eux encore en ligne, et qui n'ont pas le fichier, sont là.
    /// Null tant que personne n'a forcé le départ.
    /// </summary>
    private HashSet<string>? _postesForces;
    private CancellationTokenSource? _calculAnnulation;

    /// <summary>Lance l'envoi sans attendre d'autres récepteurs, pour ce fichier et les suivants de la diffusion.</summary>
    public void DemarrerMaintenant()
    {
        // Les IP (et non le nombre de connexions : un poste reconnecté reçoit un nouveau numéro et comptait deux fois)
        if (_participants is Dictionary<int, string> p)
            lock (p) _postesForces = p.Values.ToHashSet();
        else _postesForces = new();
        _processus?.ForcerDepart();
        Journal?.Invoke(L.T("sv.departForce"));
    }

    public void Arreter() => _diffusion?.Cancel();

    private void Ui(Action a)
    {
        if (_ui == null) a();
        else _ui.Post(_ => a(), null);
    }

    public void Dispose()
    {
        Arreter();
        _fermeture.Cancel();
        Annoncer(AnnonceInactive());
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= CartesChangees;
        lock (_verrouEnvoi) _envoi?.Dispose();
        _ecouteEtats?.Dispose();
        _ecouteAnnonces?.Dispose();
    }
}
