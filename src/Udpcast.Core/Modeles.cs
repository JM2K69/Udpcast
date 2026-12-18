namespace Udpcast.Core;

/// <summary>Un fichier de la liste de diffusion (côté serveur).</summary>
public sealed class FichierDiffusion : Observable
{
    /// <param name="chemin">Fichier sur le disque du serveur.</param>
    /// <param name="relatif">
    /// Chemin relatif transmis aux clients, avec « / » comme séparateur (ex. « MaVM/Virtual Hard Disks/disque.vhdx ») :
    /// le client recrée cette arborescence. Par défaut, le nom du fichier seul.
    /// </param>
    public FichierDiffusion(string chemin, string? relatif = null)
    {
        Chemin = Path.GetFullPath(chemin);
        Nom = string.IsNullOrEmpty(relatif) ? Path.GetFileName(Chemin) : relatif.Replace('\\', '/');
        var fi = new FileInfo(Chemin);
        Taille = fi.Length;
        _dateModification = fi.LastWriteTimeUtc;
    }

    private DateTime _dateModification;

    /// <summary>
    /// Relit la taille et la date du fichier sur le disque (il a pu changer depuis son ajout : VM redémarrée,
    /// image régénérée). Renvoie vrai s'il a changé. La taille annoncée aux clients doit être la taille réelle,
    /// sinon tous les postes rejettent le fichier.
    /// </summary>
    public bool Actualiser()
    {
        try
        {
            var fi = new FileInfo(Chemin);
            if (!fi.Exists || (fi.Length == Taille && fi.LastWriteTimeUtc == _dateModification)) return false;
            _dateModification = fi.LastWriteTimeUtc;
            if (fi.Length != Taille)
            {
                Taille = fi.Length;
                Notifier(nameof(Taille));
                Notifier(nameof(TailleTexte));
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public string Chemin { get; }
    /// <summary>Nom transmis aux clients : nom du fichier, ou chemin relatif s'il vient d'un dossier.</summary>
    public string Nom { get; }
    /// <summary>Nom du bouton ✕ de la ligne pour les lecteurs d'écran : il dit quel fichier il retire.</summary>
    public string NomRetirer => L.F("s.retirerNom", Nom);
    public long Taille { get; private set; }
    public string TailleTexte => OutilsReseau.Taille(Taille);

    private string _etat = L.T("sv.enFile");
    public string Etat { get => _etat; set => Changer(ref _etat, value); }

    private bool _termine;
    /// <summary>Fichier transmis (ou déjà présent partout) lors de la dernière diffusion : coche verte, ligne grisée.</summary>
    public bool Termine { get => _termine; set => Changer(ref _termine, value); }

    private double _pourcentage;
    public double Pourcentage { get => _pourcentage; set => Changer(ref _pourcentage, value); }

    private double _renvois;
    /// <summary>Pourcentage de paquets renvoyés pendant l'envoi.</summary>
    public double Renvois { get => _renvois; set => Changer(ref _renvois, value); }

    private string _detail = "";
    /// <summary>Débit et temps restant, pendant l'envoi.</summary>
    public string Detail { get => _detail; set => Changer(ref _detail, value); }

    // Résultats du dernier envoi (pour le rapport)
    public DateTime? Debut { get; set; }
    public DateTime? Fin { get; set; }
    public bool Reussi { get; set; }
    public string? Empreinte { get; set; }
    public long OctetsReseau { get; set; }
    /// <summary>Non envoyé : tous les postes visés l'avaient déjà.</summary>
    public bool DejaPresent { get; set; }

    public void Reinitialiser()
    {
        Debut = Fin = null;
        Reussi = false;
        DejaPresent = false;
        Renvois = 0;
        Termine = false;
        OctetsReseau = 0;
        Etat = L.T("sv.enFile");
        Pourcentage = 0;
        Detail = "";
    }
}

/// <summary>Un poste client vu par le serveur.</summary>
public sealed class ClientConnu : Observable
{
    public ClientConnu(string poste, string ip)
    {
        Poste = poste;
        Ip = ip;
    }

    public string Poste { get; }
    public string Ip { get; }

    private string _etat = "";
    public string Etat { get => _etat; set { if (Changer(ref _etat, value)) MajResume(); } }

    private string _fichier = "";
    public string Fichier { get => _fichier; set { if (Changer(ref _fichier, value)) MajResume(); } }

    /// <summary>
    /// Couleur de la pastille dans la liste : « pret » (vert), « actif » (bleu, connexion/réception/vérification),
    /// « lent » (orange), « erreur » (rouge), « horsligne » (gris), « pause » (gris clair).
    /// </summary>
    public string Categorie =>
        !EnLigne ? "horsligne"
        : Abandonne || Manque != null || Etat.StartsWith(EtatsClient.Erreur, StringComparison.Ordinal) ? "erreur"
        : Retards >= SeuilLent ? "lent"
        : Etat == EtatsClient.Connexion || Etat == EtatsClient.Reception || Etat == EtatsClient.Verification ? "actif"
        : Etat == EtatsClient.Desactive ? "pause"
        : "pret";

    /// <summary>Texte de l'infobulle : état, fichier et alerte éventuelle.</summary>
    public string Resume =>
        (PoolTexte.Length > 0 ? PoolTexte + " — " : "") + (EnLigne ? L.EtatClient(Etat) : L.T("sv.horsLigne")) + (Fichier.Length > 0 ? $" — {Fichier}" : "") + (Alerte.Length > 0 ? $"\n⚠ {Alerte}" : "");

    /// <summary>Pourcentage affiché à droite pendant une réception, sinon vide.</summary>
    public string PourcentageTexte => Etat == EtatsClient.Reception ? $"{Pourcentage:0} %" : "";

    /// <summary>
    /// État en un ou deux mots, affiché dans la ligne : l'information ne passe pas que par la couleur de la pastille
    /// (daltonisme, lecteur d'écran). Pendant une réception : le pourcentage.
    /// </summary>
    public string EtatCourt => Categorie switch
    {
        "horsligne" => L.T("s.legHors"),
        "erreur" => L.T("s.legErreur"),
        "lent" => PourcentageTexte.Length > 0 ? $"{L.T("s.legLent")} · {PourcentageTexte}" : L.T("s.legLent"),
        "actif" => PourcentageTexte.Length > 0 ? PourcentageTexte : L.T("s.legCours"),
        "pause" => L.T("s.legPause"),
        _ => L.T("s.legPret"),
    };

    /// <summary>Nom lu par les lecteurs d'écran pour la ligne : poste, état, fichier et alerte.</summary>
    public string NomAccessible => $"{Poste}, {Resume.Replace('\n', ' ')}";

    private void MajResume()
    {
        Notifier(nameof(Categorie));
        Notifier(nameof(Resume));
        Notifier(nameof(PourcentageTexte));
        Notifier(nameof(EtatCourt));
        Notifier(nameof(NomAccessible));
    }

    private double _pourcentage;
    public double Pourcentage { get => _pourcentage; set { if (Changer(ref _pourcentage, value)) { Notifier(nameof(PourcentageTexte)); Notifier(nameof(EtatCourt)); } } }

    private bool _enLigne = true;
    public bool EnLigne { get => _enLigne; set { if (Changer(ref _enLigne, value)) MajResume(); } }

    public DateTime DernierContact { get; set; } = DateTime.UtcNow;

    // ----- Mode pools -----

    /// <summary>Depuis quand le poste est prêt (ordre d'arrivée dans la salle d'attente).</summary>
    public DateTime? EnAttenteDepuis { get; set; }
    public string? Session { get; set; }
    public int Reussis { get; set; }
    public int[]? Presents { get; set; }

    private int _pool;
    /// <summary>Numéro du pool dans lequel le poste a été placé (0 = aucun).</summary>
    public int Pool { get => _pool; set { if (Changer(ref _pool, value)) { Notifier(nameof(PoolTexte)); MajResume(); } } }

    /// <summary>Mode pools : groupes ratés par ce poste dans la diffusion en cours.</summary>
    public int Tentatives { get; set; }
    /// <summary>Mode pools : écarté après trop d'échecs (disque plein, fichier manquant…), il ne revient plus en salle d'attente.</summary>
    public bool Ecarte { get; set; }

    private bool _servi;
    /// <summary>Le poste a reçu tous les fichiers de la diffusion en cours.</summary>
    public bool Servi { get => _servi; set { if (Changer(ref _servi, value)) { Notifier(nameof(PoolTexte)); MajResume(); } } }

    public string PoolTexte => Pool == 0 ? "" : Servi ? L.F("s.groupe", Pool) + " ✓" : L.F("s.groupe", Pool);

    // ----- Retards signalés par udp-sender -----

    private int _retards;
    /// <summary>Nombre de fois où udp-sender a dû attendre ce poste (il ralentit toute la salle).</summary>
    public int Retards { get => _retards; set { if (Changer(ref _retards, value)) { Notifier(nameof(Alerte)); MajResume(); } } }

    private bool _abandonne;
    /// <summary>udp-sender a retiré ce poste du transfert en cours (trop lent ou muet).</summary>
    public bool Abandonne { get => _abandonne; set { if (Changer(ref _abandonne, value)) { Notifier(nameof(Alerte)); MajResume(); } } }

    public string Alerte => Manque is (int recus, int total) ? L.F("sv.alerteIncomplet", recus, total)
                          : Abandonne ? L.T("sv.alerteRetire") : Retards >= SeuilLent ? L.F("sv.alerteLent", Retards) : "";

    private (int Recus, int Total)? _manque;
    /// <summary>
    /// Fin de diffusion : le poste n'a pas tout reçu (fichiers reçus et vérifiés / total). Gardé jusqu'à la diffusion
    /// suivante : sinon le poste repassait au vert « prêt » 10 s après son échec, et tout paraissait réussi.
    /// </summary>
    public (int Recus, int Total)? Manque { get => _manque; set { if (Changer(ref _manque, value)) { Notifier(nameof(Alerte)); MajResume(); } } }

    /// <summary>
    /// Nombre d'attentes de l'émetteur à partir duquel un poste est signalé « lent » : une attente isolée arrive
    /// à tout poste sain (perte ponctuelle) et ne justifie pas d'aller vérifier câble et disque.
    /// </summary>
    public const int SeuilLent = 3;
}

/// <summary>Un fichier reçu ou en cours de réception (côté client).</summary>
public sealed class FichierRecu : Observable
{
    public FichierRecu(string nom, long taille, string chemin)
    {
        Nom = nom;
        Taille = taille;
        Chemin = chemin;
    }

    public string Nom { get; }
    public long Taille { get; }
    public string TailleTexte => OutilsReseau.Taille(Taille);
    /// <summary>Chemin du fichier sur ce poste (un autre nom si l'ancienne version était ouverte).</summary>
    public string Chemin { get; set; }
    public DateTime Debut { get; } = DateTime.Now;
    public string Heure => Debut.ToString("HH:mm");

    private string _etat = EtatsClient.Connexion;
    public string Etat { get => _etat; set { if (Changer(ref _etat, value)) { Notifier(nameof(EtatTexte)); MajInfos(); } } }
    /// <summary>État traduit pour l'affichage (Etat reste la valeur du protocole).</summary>
    public string EtatTexte => L.EtatClient(Etat);

    /// <summary>État et détail complets (la ligne les tronque) : infobulle et description pour les lecteurs d'écran.</summary>
    public string Resume => Detail.Length > 0 ? $"{EtatTexte} — {Detail}" : EtatTexte;
    /// <summary>Infobulle de la ligne : le conseil « double-clic » seulement si le fichier est là.</summary>
    public string InfoBulle => Reussi ? Resume + "\n" + L.T("k.dblClic") : Resume;

    private void MajInfos()
    {
        Notifier(nameof(Resume));
        Notifier(nameof(InfoBulle));
    }

    private long _octets;
    public long Octets { get => _octets; set => Changer(ref _octets, value); }

    private double _pourcentage;
    public double Pourcentage { get => _pourcentage; set => Changer(ref _pourcentage, value); }

    private string _detail = "";
    public string Detail { get => _detail; set { if (Changer(ref _detail, value)) MajInfos(); } }

    private bool _reussi;
    public bool Reussi { get => _reussi; set { if (Changer(ref _reussi, value)) MajInfos(); } }
}

/// <summary>Calcule débit et temps restant à partir des octets transférés.</summary>
internal sealed class Chrono
{
    private DateTime? _debut;
    private DateTime _dernierAffichage;

    /// <summary>Renvoie un texte « 85,3 Mo/s — reste 2 min 10 s », ou null s'il est trop tôt pour réafficher.</summary>
    public string? Texte(long octets, long total)
    {
        var maintenant = DateTime.UtcNow;
        _debut ??= maintenant;
        if ((maintenant - _dernierAffichage).TotalMilliseconds < 250 && octets < total) return null;
        _dernierAffichage = maintenant;
        double secondes = (maintenant - _debut.Value).TotalSeconds;
        if (secondes < 0.5 || octets == 0) return "";
        double debit = octets / secondes;
        string texte = L.F("u.mos", debit / (1 << 20));
        if (octets < total && debit > 0)
            texte += "  —  " + L.F("u.reste", OutilsReseau.Duree(TimeSpan.FromSeconds((total - octets) / debit)));
        return texte;
    }
}
