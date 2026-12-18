using System.Globalization;

namespace Udpcast.Core;

/// <summary>
/// Traductions : chaque texte affiché existe en français et en anglais, côte à côte dans la table ci-dessous.
/// Code C# : L.T("clé") ou L.F("clé", arguments). XAML : {DynamicResource T.clé} (voir Commun.Wpf/Traduction.cs).
/// Pour corriger une traduction, il suffit de modifier cette table.
/// </summary>
public static class L
{
    public static string Langue { get; private set; } = "fr";
    public static bool Anglais => Langue == "en";
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(Anglais ? "en-GB" : "fr-FR");

    /// <summary>Déclenché après un changement de langue (l'interface se met à jour).</summary>
    public static event Action? Changee;

    public static void Definir(string? langue)
    {
        var l = langue == "en" ? "en" : "fr";
        if (l == Langue) return;
        Langue = l;
        Changee?.Invoke();
    }

    public static string T(string cle) =>
        Textes.TryGetValue(cle, out var t) ? (Anglais ? t.En : t.Fr) : cle;

    public static string F(string cle, params object?[] args) => string.Format(Culture, T(cle), args);

    /// <summary>Texte dans une langue donnée, sans changer la langue de l'application.</summary>
    public static string FDans(string langue, string cle, params object?[] args)
    {
        bool en = langue == "en";
        string modele = Textes.TryGetValue(cle, out var t) ? (en ? t.En : t.Fr) : cle;
        return string.Format(CultureInfo.GetCultureInfo(en ? "en-GB" : "fr-FR"), modele, args);
    }

    /// <summary>Texte envoyé à un autre poste dans les deux langues (« fr|en ») ; voir <see cref="Choisir"/>.</summary>
    public static string Bilingue(string cle, params object?[] args) => FDans("fr", cle, args) + "|" + FDans("en", cle, args);

    /// <summary>Partie « fr » ou « en » d'un texte bilingue (un texte simple est renvoyé tel quel).</summary>
    public static string Choisir(string texte)
    {
        int i = texte.IndexOf('|');
        return i < 0 ? texte : Anglais ? texte[(i + 1)..] : texte[..i];
    }

    public static IEnumerable<string> Cles => Textes.Keys;

    private static readonly Dictionary<string, (System.Text.RegularExpressions.Regex Motif, int[] Ordre)> Motifs = new();
    private static readonly System.Text.RegularExpressions.Regex Emplacement = new(@"\{(\d+)(:[^}]*)?\}");

    /// <summary>
    /// Retraduit un texte déjà affiché (écrit dans l'une ou l'autre langue) dans la langue actuelle.
    /// Les valeurs insérées ({0}, {1}…) sont reprises telles quelles. Un texte inconnu est renvoyé inchangé.
    /// </summary>
    public static string Retraduire(string? texte) => Retraduire(texte, 0);

    private static string Retraduire(string? texte, int profondeur)
    {
        if (string.IsNullOrEmpty(texte)) return texte ?? "";
        foreach (var (cle, modele) in ModelesParPrecision)
        {
            if (!modele.Contains('{'))
            {
                if (texte == modele) return T(cle);
                continue;
            }
            var (motif, ordre) = Motif(modele);
            var m = motif.Match(texte);
            if (!m.Success) continue;
            var valeurs = new Dictionary<int, string>();
            for (int i = 0; i < ordre.Length; i++)
            {
                string v = m.Groups[i + 1].Value;
                // Une valeur insérée peut elle-même être un texte traduit (« demain », « Pool 2 — »…)
                valeurs[ordre[i]] = profondeur < 2 ? Retraduire(v, profondeur + 1) : v;
            }
            return Emplacement.Replace(T(cle), e => valeurs.GetValueOrDefault(int.Parse(e.Groups[1].Value), e.Value));
        }
        return texte;
    }

    /// <summary>
    /// Tous les modèles (français et anglais), du plus précis au moins précis : le plus de texte fixe d'abord,
    /// pour qu'un modèle court et vague (« {0} : {1} ») ne l'emporte pas sur un modèle plus complet.
    /// </summary>
    private static List<(string Cle, string Modele)> ModelesParPrecision => _modeles ??=
        Textes.SelectMany(t => new[] { (t.Key, t.Value.Fr), (t.Key, t.Value.En) })
              .OrderByDescending(t => Emplacement.Replace(t.Item2, "").Length)
              .ToList();
    private static List<(string Cle, string Modele)>? _modeles;   // construite au premier usage (après Textes)

    private static (System.Text.RegularExpressions.Regex, int[]) Motif(string modele)
    {
        lock (Motifs)
        {
            if (Motifs.TryGetValue(modele, out var r)) return r;
            var ordre = new List<int>();
            string echappe = System.Text.RegularExpressions.Regex.Escape(modele);
            // Regex.Escape transforme « { » en « \{ » : chaque emplacement devient un groupe de capture
            string motif = System.Text.RegularExpressions.Regex.Replace(echappe, @"\\\{(\d+)(:[^}]*)?}", e =>
            {
                ordre.Add(int.Parse(e.Groups[1].Value));
                return "(.*?)";
            });
            r = (new System.Text.RegularExpressions.Regex("^" + motif + "$", System.Text.RegularExpressions.RegexOptions.Singleline), ordre.ToArray());
            Motifs[modele] = r;
            return r;
        }
    }

    /// <summary>État d'un client (valeur du protocole, toujours en français) → texte affiché.</summary>
    public static string EtatClient(string etat)
    {
        if (!Anglais) return etat;
        foreach (var (fr, en) in EtatsEn)
            if (etat.StartsWith(fr, StringComparison.Ordinal))
            {
                // « erreur : message » → « error: message » (pas d'espace avant les deux-points en anglais)
                string reste = etat[fr.Length..];
                return en + (reste.StartsWith(" : ", StringComparison.Ordinal) ? ": " + reste[3..] : reste);
            }
        return etat;
    }

    private static readonly (string Fr, string En)[] EtatsEn =
    {
        (EtatsClient.Pret, "ready"), (EtatsClient.Desactive, "paused"), (EtatsClient.Connexion, "connecting"),
        (EtatsClient.Reception, "receiving"), (EtatsClient.Verification, "verifying"), (EtatsClient.Termine, "done"),
        (EtatsClient.Erreur, "error"),
    };

    private static readonly Dictionary<string, (string Fr, string En)> Textes = new()
    {
        // ----- Unités -----
        ["u.o"] = ("o", "B"), ["u.ko"] = ("Ko", "KB"), ["u.mo"] = ("Mo", "MB"), ["u.go"] = ("Go", "GB"),
        ["u.mos"] = ("{0:0.0} Mo/s", "{0:0.0} MB/s"),
        ["u.reste"] = ("reste {0}", "{0} left"),

        // ----- Commun -----
        ["c.langue"] = ("Langue", "Language"),
        ["c.carte"] = ("Carte réseau", "Network adapter"),
        ["c.auto"] = ("Automatique", "Automatic"),
        ["c.codeSalle"] = ("Code de salle", "Room code"),
        ["c.journal"] = ("Journal", "Log"),
        ["c.parefeu"] = ("Autoriser dans le pare-feu", "Allow through firewall"),
        ["c.parefeuOk"] = ("Règle « Udpcast GUI » ajoutée au pare-feu Windows.", "“Udpcast GUI” rule added to Windows Firewall."),
        ["c.parefeuKo"] = ("La règle n'a pas pu être ajoutée : Windows n'a pas accordé les droits administrateur. Cliquez de nouveau et acceptez la demande de Windows, ou recommencez avec un compte administrateur.", "The rule could not be added: Windows did not grant administrator rights. Click again and accept the Windows prompt, or try again with an administrator account."),
        ["c.erreurInattendue"] = ("Erreur inattendue", "Unexpected error"),
        ["c.ouvrirDossier"] = ("Ouvrir le dossier", "Open folder"),
        ["c.annuler"] = ("Annuler", "Cancel"),

        // ----- Serveur : fenêtre -----
        ["s.titreFenetre"] = ("Udpcast Serveur — Diffusion", "Udpcast Server — Broadcast"),
        ["s.titre"] = ("Serveur de diffusion", "Broadcast server"),
        ["s.sousTitre"] = ("Envoie ISO, VHDX et autres fichiers à toute la salle en une seule fois", "Sends ISO, VHDX and other files to the whole room in one go"),
        ["s.fichiers"] = ("Fichiers à diffuser", "Files to broadcast"),
        ["s.ajouter"] = ("Ajouter", "Add"),
        ["s.ajouterInfo"] = ("Ajouter des fichiers (Ctrl+O)", "Add files (Ctrl+O)"),
        ["s.ajouterDossier"] = ("Dossier", "Folder"),
        ["s.ajouterDossierInfo"] = ("Ajouter un dossier entier avec ses sous-dossiers (VM exportée…) : l'arborescence est recréée sur les postes (Ctrl+Maj+O)",
                                    "Add a whole folder with its subfolders (exported VM…): the folder tree is recreated on the computers (Ctrl+Shift+O)"),
        ["s.titreDossier"] = ("Ajouter un dossier", "Add a folder"),
        ["s.introuvablesListe"] = ("{0} fichier(s) enregistré(s) introuvable(s) : voir le journal. « Tout retirer » les oublie.", "{0} saved file(s) not found: see the log. “Remove all” forgets them."),
        ["s.dossierAjoute"] = ("{0} : {1} fichier(s) ajouté(s) avec leur arborescence", "{0}: {1} file(s) added with their folder tree"),
        ["s.retirerInfo"] = ("Retirer ce fichier de la liste (touche Suppr)", "Remove this file from the list (Delete key)"),
        ["s.viderInfo"] = ("Retirer tous les fichiers de la liste", "Remove all files from the list"),
        ["s.toutRetirer"] = ("Tout retirer", "Remove all"),
        ["s.deposer"] = ("Glissez-déposez vos fichiers ou dossiers ici", "Drag and drop your files or folders here"),
        ["s.deposerInfo"] = ("ISO, VHDX, VMDK, OVA, ZIP… tous les types de fichiers sont acceptés", "ISO, VHDX, VMDK, OVA, ZIP… any file type is accepted"),
        ["s.progression"] = ("Progression globale", "Overall progress"),
        ["s.diffuser"] = ("Diffuser", "Broadcast"),
        ["s.diffuserInfo"] = ("Lancer la diffusion (F5)", "Start the broadcast (F5)"),
        ["s.demarrer"] = ("Démarrer maintenant", "Start now"),
        ["s.demarrerInfo"] = ("Envoyer tout de suite, sans attendre les postes qui manquent : vaut aussi pour les fichiers suivants de cette diffusion (disponible pendant l'attente des postes)", "Send right away, without waiting for missing computers: also applies to the next files of this broadcast (available while waiting for computers)"),
        ["s.arreter"] = ("Arrêter", "Stop"),
        ["s.arreterInfo"] = ("Arrêter la diffusion (disponible pendant une diffusion)", "Stop the broadcast (available during a broadcast)"),
        ["s.rapportInfo"] = ("Ouvrir le rapport de la dernière diffusion", "Open the last broadcast report"),
        ["s.reglages"] = ("Réglages", "Settings"),
        ["s.codeInfo"] = ("Le même code doit être saisi dans Udpcast Client sur les postes. Sans code, aucune protection.", "The same code must be entered in Udpcast Client on the computers. Without a code, there is no protection."),
        ["s.codeAide"] = ("Seuls les postes ayant le même code voient ce serveur (et inversement).", "Only computers with the same code see this server (and vice versa)."),
        ["s.debit"] = ("Débit maximum :", "Maximum rate:"),
        ["s.debitAide"] = ("Réseau 1 Gbit/s : 500 à 800 conseillé. Trop haut = pertes et ralentissements.", "1 Gbit/s network: 500 to 800 recommended. Too high = losses and slowdowns."),
        ["s.presents"] = ("Ne pas renvoyer les fichiers déjà présents sur un poste", "Do not resend files already on a computer"),
        ["s.presentsInfo"] = ("Chaque fichier est comparé par son empreinte (SHA-256). Si tous les postes l'ont déjà, il est sauté.", "Each file is compared by its fingerprint (SHA-256). If every computer already has it, it is skipped."),
        ["s.compression"] = ("Compression pendant l'envoi", "Compression while sending"),
        ["s.compressionInfo"] = ("Gain important sur les VHDX/ISO peu remplis ; inutile sur des fichiers déjà compressés (ZIP, vidéos). Niveaux gzip : Rapide 1, Équilibré 6, Maximal 9.", "Big gain on sparsely filled VHDX/ISO; useless on already compressed files (ZIP, videos). gzip levels: Fast 1, Balanced 6, Maximum 9."),
        ["s.compressionAide"] = ("Compression sur plusieurs cœurs. « Rapide » suffit sur un réseau 1 Gbit/s ; « Équilibré » et « Maximal » gagnent peu et demandent beaucoup plus de calcul.",
                                 "Multi-core compression. “Fast” is enough on a 1 Gbit/s network; “Balanced” and “Maximum” gain little and need much more CPU."),
        ["s.profilAucune"] = ("Aucune", "None"),
        ["s.profilRapide"] = ("Rapide — conseillé", "Fast — recommended"),
        ["s.profilEquilibre"] = ("Équilibré", "Balanced"),
        ["s.profilMaximal"] = ("Maximal — réseau lent", "Maximum — slow network"),
        ["s.destinataires"] = ("Destinataires", "Recipients"),
        ["s.tousPostes"] = ("Tous les postes en une seule fois", "All computers at once"),
        ["s.parPools"] = ("Par groupes de", "In groups of"),
        ["s.postes"] = ("postes", "computers"),
        ["s.nomTaillePool"] = ("Nombre de postes par groupe", "Computers per group"),
        ["s.poolsAide"] = ("Les postes attendent en salle d'attente : dès que le nombre est atteint, l'envoi démarre pour ce groupe, puis le serveur attend les suivants.", "Computers wait in a waiting room: as soon as the number is reached, sending starts for that group, then the server waits for the next ones."),
        ["s.poolIncomplet"] = ("Groupe incomplet lancé après", "Start an incomplete group after"),
        ["s.secondesJamais"] = ("s (0 = jamais)", "s (0 = never)"),
        ["s.demarrerEnvoi"] = ("Démarrer l'envoi", "Start sending"),
        ["s.quandTous"] = ("quand tous les postes en ligne sont prêts", "when all online computers are ready"),
        ["s.des"] = ("dès", "as soon as"),
        ["s.recepteurs"] = ("poste(s) prêt(s)", "computer(s) ready"),
        ["s.nomMinRecepteurs"] = ("Nombre de postes prêts pour démarrer l'envoi", "Ready computers needed to start sending"),
        ["s.auPlusTard"] = ("Chaque fichier part au plus tard après", "Each file starts at the latest after"),
        ["s.programmer"] = ("Programmer la diffusion", "Schedule the broadcast"),
        ["s.programmerBouton"] = ("Programmer", "Schedule"),
        ["s.heureInfo"] = ("Heure, par exemple 22:00", "Time, e.g. 22:00"),
        ["s.nomDate"] = ("Date de la diffusion programmée", "Date of the scheduled broadcast"),
        ["s.programmerAide"] = ("L'application doit rester ouverte ; le PC ne se mettra pas en veille.", "The application must stay open; the PC will not go to sleep."),
        ["s.avance"] = ("Avancé", "Advanced"),
        ["s.coeurs"] = ("Cœurs pour la compression", "Cores for compression"),
        ["s.coeursInfo"] = ("0 = automatique (tous les cœurs sauf un)", "0 = automatic (all cores but one)"),
        ["s.coeursAide1"] = ("0 = auto, sur", "0 = auto, out of"),
        ["s.coeursAide2"] = ("disponibles", "available"),
        ["s.rdv"] = ("Recherche fiable du serveur (conseillé)", "Reliable server discovery (recommended)"),
        ["s.rdvInfo"] = ("Les postes cherchent l'émetteur en multicast sur 239.255.42.43 au lieu du broadcast, souvent bloqué sur les réseaux d'établissement.", "Computers look for the sender via multicast on 239.255.42.43 instead of broadcast, which is often blocked on school networks."),
        ["s.direct"] = ("Mode de secours (sans compression ni vérification)", "Fallback mode (no compression, no verification)"),
        ["s.directInfo"] = ("udp-sender lit lui-même le fichier, comme udpcast en ligne de commande : pas de compression ni de contrôle SHA-256. À n'utiliser qu'en cas de problème.", "udp-sender reads the file itself, like command-line udpcast: no compression, no SHA-256 check. Use only if something goes wrong."),
        ["s.duplex"] = ("Réseau avec commutateurs (conseillé)", "Network with switches (recommended)"),
        ["s.duplexInfo"] = ("Mode full-duplex. À décocher uniquement sur un vieux réseau à concentrateur (hub).", "Full-duplex mode. Uncheck only on an old hub-based network."),
        ["s.portBase"] = ("Premier port réseau utilisé", "First network port used"),
        ["s.ouvrirParefeu"] = ("Autoriser dans le pare-feu", "Allow through firewall"),
        ["s.parefeuInfo"] = ("Autorise les messages des postes dans le pare-feu de ce PC (droits administrateur). Utile si des postes voient ce serveur sans apparaître dans la liste.", "Lets the computers' messages through this PC's firewall (administrator rights). Useful if computers see this server but don't appear in the list."),
        ["s.dossierRapports"] = ("Dossier des rapports…", "Reports folder…"),
        ["s.clients"] = ("Postes", "Computers"),
        ["s.enLigne"] = ("en ligne", "online"),
        ["s.legPret"] = ("prêt", "ready"), ["s.legCours"] = ("en cours", "in progress"), ["s.legLent"] = ("lent", "slow"),
        ["s.legErreur"] = ("erreur", "error"), ["s.legHors"] = ("hors ligne", "offline"), ["s.legPause"] = ("en pause", "paused"),
        ["s.salleAttente"] = ("Salle d'attente :", "Waiting room:"),
        ["s.poolEnCours"] = ("  —  groupe en cours :", "  —  current group:"),
        ["s.groupe"] = ("Groupe {0}", "Group {0}"),
        ["s.aucunClient"] = ("Aucun poste détecté. Lancez « Udpcast Client » sur les postes de la salle. S'ils voient ce serveur mais n'apparaissent pas ici, cliquez sur « Autoriser dans le pare-feu » : c'est le pare-feu de ce PC qui bloque leurs messages.", "No computer detected. Start “Udpcast Client” on the room's computers. If they see this server but don't appear here, click “Allow through firewall”: this PC's firewall is blocking their messages."),

        // ----- Serveur : boîtes de dialogue -----
        ["s.dlgFichiers"] = ("Fichiers à diffuser", "Files to broadcast"),
        ["s.dlgFiltre"] = ("Tous les fichiers|*.*|Images disque (ISO, VHDX, VHD, VMDK, IMG)|*.iso;*.vhdx;*.vhd;*.vmdk;*.img|Machines virtuelles (OVA, OVF)|*.ova;*.ovf",
                           "All files|*.*|Disk images (ISO, VHDX, VHD, VMDK, IMG)|*.iso;*.vhdx;*.vhd;*.vmdk;*.img|Virtual machines (OVA, OVF)|*.ova;*.ovf"),
        ["s.msgPortOccupe"] = ("Impossible d'ouvrir le port {0} : {1}\n\nUn autre serveur Udpcast est peut-être déjà ouvert sur ce poste.",
                               "Cannot open port {0}: {1}\n\nAnother Udpcast server may already be running on this computer."),
        ["s.msgAjouterAvant"] = ("Ajoutez d'abord des fichiers à diffuser.", "Add files to broadcast first."),
        ["s.msgAucunClient"] = ("Aucun poste n'est en ligne. Démarrer quand même ?\n\n(Utilisez « Démarrer maintenant » une fois les postes prêts.)", "No computer is online. Start anyway?\n\n(Use “Start now” once the computers are ready.)"),
        ["s.msgAutreServeur"] = ("Un autre serveur, {0}, utilise le même code de salle sur ce réseau. Des postes de cette salle risquent de recevoir ses fichiers, ou ceux de l'autre salle les vôtres.\n\nDiffuser quand même ?", "Another server, {0}, uses the same room code on this network. Computers in this room may receive its files, or the other room's computers yours.\n\nBroadcast anyway?"),
        ["s.fichierIntrouvable"] = ("Fichier enregistré introuvable, ignoré pour l'instant : {0}", "Saved file not found, skipped for now: {0}"),
        ["s.carteAbsente"] = ("La carte réseau enregistrée ({0}) est absente : « Automatique » est utilisé. Elle sera reprise au prochain lancement si elle est branchée, sauf si vous en choisissez une autre.", "The saved network adapter ({0}) is missing: “Automatic” is used. It will be used again at next launch if it is plugged in, unless you choose another one."),
        ["s.finAuto"] = ("Lancement automatique terminé (code de sortie {0}) : fermeture de l'application", "Automatic run finished (exit code {0}): closing the application"),
        ["c.citation"] = ("« {0} »", "“{0}”"),
        ["c.dejaOuvertAilleurs"] = ("{0} est déjà ouvert sur ce poste, dans une autre session Windows ou lancé par une tâche planifiée.", "{0} is already open on this computer, in another Windows session or started by a scheduled task."),
        ["s.annulerProg"] = ("Annuler la programmation", "Cancel the scheduled broadcast"),
        ["s.retirerNom"] = ("Retirer {0} de la liste", "Remove {0} from the list"),
        ["s.nomDebit"] = ("Débit maximum, en mégabits par seconde", "Maximum bitrate, in megabits per second"),
        ["s.progSuspendue"] = ("Diffusion programmée {0:dddd d MMMM} à {0:HH:mm} suspendue : le serveur est bloqué (elle sera reprise au prochain lancement)", "Broadcast scheduled {0:dddd d MMMM} at {0:HH:mm} on hold: the server is blocked (it will resume at next start)"),
        ["s.introuvablesAuto"] = ("{0} fichier(s) de la liste introuvable(s) : diffusion incomplète", "{0} file(s) of the list not found: incomplete broadcast"),
        ["s.msgVider"] = ("Retirer les {0} fichier(s) de la liste ?", "Remove the {0} file(s) from the list?"),
        ["s.msgViderProgramme"] = ("Une diffusion est programmée : elle n'enverra rien si la liste est vide.", "A broadcast is scheduled: it will send nothing if the list is empty."),
        ["s.msgSansCode"] = ("Aucun code de salle n'est défini : n'importe quel poste du réseau pourra recevoir ces fichiers, et un autre serveur pourrait envoyer des fichiers à vos postes.\n\nDiffuser quand même ?", "No room code is set: any computer on the network can receive these files, and another server could send files to your computers.\n\nBroadcast anyway?"),
        ["s.msgQuitter"] = ("Une diffusion est en cours. L'arrêter et quitter ?\n\nLe rapport de ce qui a déjà été envoyé sera enregistré.", "A broadcast is in progress. Stop it and quit?\n\nThe report of what has already been sent will be saved."),
        ["s.msgQuitterProgramme"] = ("Une diffusion est programmée le {0:dddd d MMMM} à {0:HH:mm}. Elle n'aura lieu que si l'application reste ouverte.\n\nFermer quand même ? La diffusion programmée n'aura pas lieu.", "A broadcast is scheduled for {0:dddd d MMMM} at {0:HH:mm}. It only takes place if the application stays open.\n\nClose anyway? The scheduled broadcast will not take place."),
        ["s.serveurBloque"] = ("Serveur arrêté : port occupé", "Server stopped: port in use"),
        ["s.dejaOuvert"] = ("Udpcast Serveur est déjà ouvert sur ce poste : lancement automatique annulé (code de sortie 2).", "Udpcast Server is already open on this computer: automatic run cancelled (exit code 2)."),
        ["s.arretFermeture"] = ("Arrêt de la diffusion et enregistrement du rapport avant la fermeture…", "Stopping the broadcast and saving the report before closing…"),
        ["s.msgHeure"] = ("Indiquez une date et une heure (par exemple 22:00).", "Enter a date and a time (e.g. 22:00)."),
        ["s.msgPassee"] = ("Cette heure est déjà passée.", "This time has already passed."),
        ["s.msgProgramme"] = ("{0}.\n\nLaissez l'application ouverte : le PC ne se mettra pas en veille d'ici là (l'écran peut s'éteindre). Les postes élèves doivent être allumés avec Udpcast Client lancé.",
                              "{0}.\n\nLeave the application open: the PC will not go to sleep until then (the screen may turn off). Student computers must be on with Udpcast Client running."),
        ["s.msgManquee"] = ("Une diffusion était programmée le {0:dddd d MMMM} à {0:HH:mm} mais l'application était fermée : elle n'a pas eu lieu.",
                            "A broadcast was scheduled on {0:dddd d MMMM} at {0:HH:mm} but the application was closed: it did not take place."),
        ["s.lancementAuto"] = ("Lancement automatique (--diffuser)", "Automatic start (--diffuser)"),
        ["s.rapportEnregistre"] = ("Rapport enregistré : {0}", "Report saved: {0}"),

        // ----- Serveur : logique -----
        ["sv.pret"] = ("Prêt", "Ready"),
        ["sv.aucuneProg"] = ("Aucune diffusion programmée", "No broadcast scheduled"),
        ["sv.dateFuture"] = ("La date doit être dans le futur.", "The date must be in the future."),
        ["sv.programmeeLe"] = ("Diffusion programmée le {0:dddd d MMMM} à {0:HH:mm}", "Broadcast scheduled on {0:dddd d MMMM} at {0:HH:mm}"),
        ["sv.progAnnulee"] = ("Programmation annulée", "Schedule cancelled"),
        ["sv.aujourdhui"] = ("aujourd'hui", "today"), ["sv.demain"] = ("demain", "tomorrow"),
        ["sv.progTexte"] = ("Diffusion programmée {0} à {1:HH:mm} (dans {2})", "Broadcast scheduled {0} at {1:HH:mm} (in {2})"),
        ["sv.progStatut"] = ("Diffusion programmée {0} à {1:HH:mm}", "Broadcast scheduled {0} at {1:HH:mm}"),
        ["sv.leJour"] = ("le {0:dddd d MMMM}", "on {0:dddd d MMMM}"),
        ["sv.heureAtteinte"] = ("Heure programmée atteinte : lancement de la diffusion", "Scheduled time reached: starting the broadcast"),
        ["sv.annonceGrande"] = ("Annonce de {0} octets : fragmentée sur le réseau, elle risque de se perdre (trop de postes ?)", "{0}-byte announcement: fragmented on the network, it may get lost (too many computers?)"),
        ["sv.annonceKo"] = ("Impossible d'envoyer l'annonce aux postes : {0}", "Cannot send the announcement to the computers: {0}"),
        ["sv.modifie"] = ("{0} a changé depuis son ajout ({1} → {2}) : la nouvelle version sera envoyée", "{0} changed since it was added ({1} → {2}): the new version will be sent"),
        ["sv.tailleLue"] = ("fichier modifié pendant l'envoi ({0} octets lus au lieu de {1})", "file changed during sending ({0} bytes read instead of {1})"),
        ["sv.autreServeur"] = ("Un autre serveur, {0}, utilise le même code de salle sur ce réseau : des postes risquent de le suivre. Choisissez un code de salle propre à cette salle.", "Another server, {0}, uses the same room code on this network: some computers may follow it. Choose a room code specific to this room."),
        ["sv.listeVide"] = ("Aucun fichier à diffuser : la liste est vide", "Nothing to broadcast: the list is empty"),
        ["sv.finSalleVide"] = ("Plus aucun poste n'attend depuis {0} : fin de la diffusion", "No computer has been waiting for {0}: broadcast finished"),
        ["sv.posteEcarte"] = ("{0} écarté de la diffusion après {1} groupes ratés : voir son journal", "{0} dropped from the broadcast after {1} failed groups: see its log"),
        ["sv.aucunRecepteur"] = ("Aucun poste ne s'est connecté en {0} : diffusion abandonnée (postes éteints, ou pare-feu des postes)", "No computer connected within {0}: broadcast abandoned (computers off, or blocked by their firewall)"),
        ["sv.erreurInattendue"] = ("Erreur imprévue, diffusion arrêtée : {0}", "Unexpected error, broadcast stopped: {0}"),
        ["sv.mauvaisCode"] = ("Poste {0} ignoré : code de salle différent", "Computer {0} ignored: different room code"),
        ["sv.nouveauClient"] = ("Nouveau poste : {0} ({1})", "New computer: {0} ({1})"),
        ["sv.shaConnu"] = ("prêt à envoyer", "ready to send"),
        ["sv.shaCalcul"] = ("préparation : {0} %", "preparing: {0} %"),
        ["sv.descCompression"] = ("compression gzip {0} sur {1} cœur(s)", "{0} gzip compression on {1} core(s)"),
        ["sv.profil.rapide"] = ("rapide", "fast"), ["sv.profil.equilibre"] = ("équilibrée", "balanced"),
        ["sv.profil.maximal"] = ("maximale", "maximum"), ["sv.profil.aucune"] = ("aucune", "none"),
        ["sv.debut"] = ("Début de la diffusion ({0} fichier(s), {1})", "Broadcast started ({0} file(s), {1})"),
        ["sv.debutPools"] = (", groupes de {0} postes", ", groups of {0} computers"),
        ["sv.debutDirect"] = (", mode direct", ", direct mode"),
        ["sv.pool"] = ("Groupe {0} : {1}", "Group {0}: {1}"),
        ["sv.poolTermine"] = ("Groupe {0} terminé : {1}/{2} poste(s) servi(s)", "Group {0} finished: {1}/{2} computer(s) served"),
        ["sv.arretee"] = ("Diffusion arrêtée", "Broadcast stopped"),
        ["sv.terminee"] = ("Diffusion terminée", "Broadcast finished"),
        ["sv.termineeEchecs"] = ("Diffusion terminée : {0} poste(s) en échec — voir le rapport", "Broadcast finished: {0} computer(s) failed — see the report"),
        ["sv.termineeIncomplete"] = ("Diffusion terminée, incomplète : voir le journal", "Broadcast finished, incomplete: see the log"),
        ["sv.rapport"] = ("Rapport : {0}", "Report: {0}"),
        ["sv.rapportKo"] = ("Rapport non enregistré : {0}", "Report not saved: {0}"),
        ["sv.attenteFin"] = ("Attente de la fin de l'écriture et de la vérification sur les postes", "Waiting for the computers to finish writing and verifying"),
        ["sv.salleMsg"] = ("Salle d'attente : le groupe {0} démarre dès {1} poste(s) prêt(s) ({2} actuellement)", "Waiting room: group {0} starts as soon as {1} computer(s) are ready ({2} now)"),
        ["sv.salleStatut"] = ("Groupe {0} — salle d'attente : {1}/{2} poste(s) prêt(s), {3} servi(s)", "Group {0} — waiting room: {1}/{2} computer(s) ready, {3} served"),
        ["sv.delaiPool"] = ("Délai écoulé : groupe {0} lancé avec {1} poste(s)", "Timeout: group {0} started with {1} computer(s)"),
        ["sv.echecSuivant"] = ("Échec de l'envoi de {0}, passage au suivant", "Failed to send {0}, moving on to the next one"),
        ["sv.enFile"] = ("En file", "Queued"),
        ["sv.introuvable"] = ("Introuvable", "Not found"),
        ["sv.attenteRecepteurs"] = ("Attente des postes", "Waiting for computers"),
        ["sv.prefixePool"] = ("Groupe {0} — ", "Group {0} — "),
        ["sv.statutAttente"] = ("{0}fichier {1}/{2} : {3} — attente des postes", "{0}file {1}/{2}: {3} — waiting for computers"),
        ["sv.statutEnvoi"] = ("{0}fichier {1}/{2} : {3} — envoi", "{0}file {1}/{2}: {3} — sending"),
        ["sv.presentTous"] = ("{0} : déjà présent sur les {1} poste(s), fichier sauté", "{0}: already on all {1} computer(s), file skipped"),
        ["sv.presentTousEtat"] = ("Déjà présent sur tous les postes", "Already on all computers"),
        ["sv.presentCertains"] = ("{0} : déjà présent sur {1} poste(s), envoyé aux {2} autre(s)", "{0}: already on {1} computer(s), sent to the {2} other(s)"),
        ["sv.renvois"] = ("  —  renvois {0:0.0} %", "  —  retransmissions {0:0.0} %"),
        ["sv.envoi"] = ("Envoi", "Sending"),
        ["sv.lancementKo"] = ("Impossible de lancer udp-sender : {0}", "Cannot start udp-sender: {0}"),
        ["sv.erreurLancement"] = ("Erreur de lancement", "Start error"),
        ["sv.apresCompression"] = ("{0} : {1} envoyés après compression ({2:0} %)", "{0}: {1} sent after compression ({2:0} %)"),
        ["sv.erreurLecture"] = ("Erreur de lecture/transmission de {0} : {1}", "Read/transmission error on {0}: {1}"),
        ["sv.arrete"] = ("Arrêté", "Stopped"),
        ["sv.envoye"] = ("Envoyé", "Sent"),
        ["sv.echecCode"] = ("Échec de l'envoi (code {0}) : voir le journal", "Sending failed (code {0}): see the log"),
        ["sv.aucunPoste"] = ("Aucun poste connecté", "No computer connected"),
        ["sv.erreurLectureEtat"] = ("Fichier illisible : voir le journal", "File could not be read: see the log"),
        ["sv.etatMessage"] = ("{0} : {1}", "{0}: {1}"),
        ["sv.tubeNonOuvert"] = ("udp-sender n'a pas ouvert le tube de données", "udp-sender did not open the data pipe"),
        ["sv.modifiePendant"] = ("{0} a été modifié pendant son envoi : envoi annulé", "{0} was modified while being sent: sending cancelled"),
        ["sv.progDepassee"] = ("Diffusion programmée à {0:HH:mm} non lancée : l'heure est passée pendant une autre diffusion", "Broadcast scheduled at {0:HH:mm} not started: the time passed during another broadcast"),
        ["sv.moyenne"] = ("{0:0.0} Mo/s en moyenne, {1}", "{0:0.0} MB/s average, {1}"),
        ["sv.moyenneSha"] = ("{0:0.0} Mo/s en moyenne, {1}  —  contrôle d'intégrité envoyé aux postes", "{0:0.0} MB/s average, {1}  —  integrity check sent to computers"),
        ["sv.retire"] = ("{0} ({1}) a été retiré du transfert par l'émetteur : trop lent ou injoignable", "{0} ({1}) was removed from the transfer by the sender: too slow or unreachable"),
        ["sv.ralentit"] = ("{0} ({1}) ralentit le transfert (l'émetteur l'attend)", "{0} ({1}) is slowing the transfer down (the sender is waiting for it)"),
        ["sv.departForce"] = ("Départ forcé", "Forced start"),
        ["sv.horsLigne"] = ("hors ligne", "offline"),
        ["sv.alerteRetire"] = ("retiré du transfert (trop lent)", "removed from transfer (too slow)"),
        ["sv.alerteLent"] = ("lent : {0} attente(s) de l'émetteur", "slow: the sender waited {0} time(s)"),
        ["sv.alerteIncomplet"] = ("incomplet : {0}/{1} fichier(s) reçu(s) — voir le rapport", "incomplete: {0}/{1} file(s) received — see the report"),

        // ----- Client : fenêtre -----
        ["k.titreFenetre"] = ("Udpcast Client — Réception", "Udpcast Client — Receiver"),
        ["k.titre"] = ("Réception de fichiers", "File reception"),
        ["k.cePoste"] = ("Ce poste :", "This computer:"),
        ["k.enAttente"] = ("En attente", "Waiting"),
        ["k.titreBloque"] = ("Réception impossible", "Cannot receive"),
        ["k.titrePause"] = ("En pause", "Paused"),
        ["k.titreVerification"] = ("Vérification en cours", "Checking"),
        ["k.annulerInfo"] = ("Annuler cette réception", "Cancel this reception"),
        ["k.dossier"] = ("Dossier de réception", "Download folder"),
        ["k.choisirDossier"] = ("Choisir le dossier", "Choose the folder"),
        ["k.codeInfo"] = ("Le même code que sur le serveur de la salle", "The same code as on the room's server"),
        ["k.codeAide"] = ("Le même code que sur le serveur de la salle : sans lui, ce poste ne voit pas le serveur.", "The same code as on the room's server: without it, this computer does not see the server."),
        ["k.accepter"] = ("Accepter les fichiers envoyés par le serveur", "Accept files sent by the server"),
        ["k.parefeuInfo"] = ("Ouvre les ports UDP nécessaires (droits administrateur)", "Opens the required UDP ports (administrator rights)"),
        ["k.recus"] = ("Fichiers reçus", "Received files"),
        ["k.aucunRecu"] = ("Aucun fichier reçu pour l'instant", "No file received yet"),
        ["k.dblClic"] = ("Double-clic ou Entrée : afficher dans l'Explorateur", "Double-click or Enter: show in Explorer"),
        ["k.afficher"] = ("Afficher dans l'Explorateur", "Show in Explorer"),
        ["k.msgPort"] = ("Impossible d'écouter le port {0} : {1}\n\nUn autre logiciel utilise ce port sur ce poste. Fermez-le, puis relancez Udpcast Client ; si le problème persiste, redémarrez le poste.", "Cannot listen on port {0}: {1}\n\nAnother program is using this port on this computer. Close it, then restart Udpcast Client; if the problem persists, restart the computer."),
        ["k.msgAnnuler"] = ("Annuler la réception en cours ?", "Cancel the current reception?"),
        ["k.msgQuitter"] = ("Une réception est en cours. L'interrompre et quitter ?", "A reception is in progress. Interrupt it and quit?"),

        // ----- Client : logique -----
        ["cl.recherche"] = ("Recherche d'un serveur…", "Looking for a server…"),
        ["cl.portOccupe"] = ("Le port {0} est déjà utilisé par un autre logiciel : ce poste ne recevra rien. Fermez ce logiciel, puis relancez Udpcast Client.", "Port {0} is already used by another program: this computer will receive nothing. Close that program, then restart Udpcast Client."),
        ["cl.bloque"] = ("Réception impossible", "Cannot receive"),
        ["cl.attenteServeur"] = ("Vérifiez qu'Udpcast Serveur est ouvert sur le poste enseignant, avec le même code de salle que ce poste.", "Check that Udpcast Server is open on the teacher's computer, with the same room code as this computer."),
        ["cl.aucunServeur"] = ("Aucun serveur trouvé. Vérifiez qu'Udpcast Serveur est ouvert sur le poste enseignant avec le même code de salle, que la carte réseau choisie ici est celle de la salle, puis cliquez sur « Autoriser dans le pare-feu » sur ce poste.", "No server found. Check that Udpcast Server is open on the teacher's computer with the same room code, that the network adapter chosen here is the room's one, then click “Allow through firewall” on this computer."),
        ["cl.nonEntenduJournal"] = ("Le serveur ne reçoit pas les messages de ce poste : sur le SERVEUR, cliquez sur « Autoriser dans le pare-feu » (carte Postes, droits administrateur), ou ouvrez le port UDP {0} en entrée", "The server does not receive this computer's messages: on the SERVER, click “Allow through firewall” (Computers card, administrator rights), or open inbound UDP port {0}"),
        ["cl.inventaire"] = ("Empreinte calculée pour {0} fichier(s) déjà présent(s) dans {1}", "Fingerprint computed for {0} file(s) already in {1}"),
        ["cl.serveurNonEntendu"] = ("{0} ({1}) — ne reçoit pas ce poste", "{0} ({1}) — does not hear this computer"),
        ["cl.serveurIgnore"] = ("Serveur {0} ignoré : code de salle différent", "Server {0} ignored: different room code"),
        ["cl.annoncesIgnorees"] = ("Annonces de {0} ignorées : code de salle différent", "Announcements from {0} ignored: different room code"),
        ["cl.annonceInvalide"] = ("Annonce incomplète reçue de {0} : ignorée", "Incomplete announcement from {0}: ignored"),
        ["cl.annonceErreur"] = ("Erreur en traitant une annonce : {0}", "Error while handling an announcement: {0}"),
        ["cl.annonceRejouee"] = ("Annonces anciennes reçues de {0} (rejeu ?) : ignorées", "Old announcements received from {0} (replay?): ignored"),
        ["cl.dossierRefuse"] = ("Dossier de réception refusé : « {0} » n'est pas un chemin complet (par exemple C:\\Udpcast). L'ancien dossier est gardé.", "Download folder rejected: “{0}” is not a full path (for example C:\\Udpcast). The previous folder is kept."),
        ["cl.toutRecu"] = ("Tous les fichiers de cette diffusion ont été reçus", "All files of this broadcast have been received"),
        ["cl.autrePool"] = ("Salle d'attente : le groupe {0} est en cours pour d'autres postes", "Waiting room: group {0} is running for other computers"),
        ["cl.changeFichier"] = ("Le serveur a changé de fichier : abandon de l'attente", "The server moved to another file: giving up waiting"),
        ["cl.dejaEnCours"] = ("« {0} » est déjà en cours d'envoi : en attente du fichier suivant", "“{0}” is already being sent: waiting for the next file"),
        ["cl.pause"] = ("En pause : les fichiers annoncés sont ignorés", "Paused: announced files are ignored"),
        ["cl.nonEntendu"] = ("Le serveur ne reçoit pas ce poste : son pare-feu bloque sans doute le port UDP {0}. Sur le serveur, cliquez sur « Autoriser dans le pare-feu » (carte Postes).", "The server does not hear this computer: its firewall is probably blocking UDP port {0}. On the server, click “Allow through firewall” (Computers card)."),
        ["cl.pret"] = ("Prêt à recevoir", "Ready to receive"),
        ["cl.dejaPresent"] = ("déjà présent et identique : non reçu à nouveau", "already present and identical: not received again"),
        ["cl.dejaPresentJournal"] = ("{0} est déjà présent et identique : pas de nouvelle réception", "{0} is already present and identical: not received again"),
        ["cl.ancienneSupprimee"] = ("{0} : pas assez de place pour garder l'ancienne version pendant la réception, elle est supprimée", "{0}: not enough space to keep the old version during reception, it was deleted"),
        ["cl.renommageKo"] = ("fichier reçu, gardé sous « {0} » : impossible de le mettre en place ({1})", "file received, kept as “{0}”: it could not be put in place ({1})"),
        ["cl.renommeAilleurs"] = ("{0} : l'ancienne version est ouverte ({2}), le fichier reçu est enregistré sous « {1} »", "{0}: the old version is open ({2}), the received file is saved as “{1}”"),
        ["cl.partielsSupprimes"] = ("{0} fichier(s) de réception interrompue supprimé(s) ({1} libérés)", "{0} file(s) from interrupted receptions deleted ({1} freed)"),
        ["cl.abonnementKo"] = ("Écoute du serveur pas encore possible ({0}) : nouvel essai au prochain changement de réseau", "Cannot listen for the server yet ({0}): will retry at the next network change"),
        ["cl.detailRecepteur"] = ("(udp-receiver : {0})", "(udp-receiver: {0})"),
        ["cl.enregistreSous"] = (" — enregistré sous « {0} » (ancienne version ouverte)", " — saved as “{0}” (old version open)"),
        ["cl.nonVerifieSous"] = (" — enregistré sous « {0} » pour ne pas remplacer la version existante", " — saved as “{0}” so as not to replace the existing version"),
        ["cl.annonceRecu"] = ("{0} reçu — {1}", "{0} received — {1}"),
        ["cl.annonceEchec"] = ("Échec sur {0} : {1}", "Failed on {0}: {1}"),
        ["cl.autreServeur"] = ("Autre serveur avec le même code de salle ignoré : {0} ({1})", "Another server with the same room code ignored: {0} ({1})"),
        ["cl.changeServeur"] = ("Diffusion lancée par {0} ({1}) : ce poste suit désormais ce serveur", "Broadcast started by {0} ({1}): this computer now follows that server"),
        ["cl.serveurMuet"] = ("le serveur ne répond plus depuis {0} s : réception interrompue", "the server has not responded for {0} s: reception stopped"),
        ["cl.envoiInterrompu"] = ("le serveur a interrompu l'envoi de ce fichier", "the server stopped sending this file"),
        ["cl.espace"] = ("espace disque insuffisant ({0} libres)", "not enough disk space ({0} free)"),
        ["cl.orphelins"] = ("{0} ancien(s) udp-receiver resté(s) ouvert(s) arrêté(s) (ils bloquaient les ports)", "{0} leftover udp-receiver process(es) stopped (they were blocking the ports)"),
        ["cl.introuvable"] = ("udp-receiver introuvable : {0}", "udp-receiver not found: {0}"),
        ["cl.lancementKo"] = ("impossible de lancer udp-receiver : {0}", "cannot start udp-receiver: {0}"),
        ["cl.reception"] = ("Réception de « {0} » ({1})", "Receiving “{0}” ({1})"),
        ["cl.donnees"] = ("  (données {0})", "  ({0} data)"),
        ["cl.cheminRefuse"] = ("Chemin « {0} » refusé (il sortirait du dossier de réception) : enregistré sous « {1} »",
                               "Path “{0}” refused (it would leave the download folder): saved as “{1}”"),
        ["cl.tropDonnees"] = ("plus de données que prévu", "more data than expected"),
        ["cl.gzipInvalide"] = ("données compressées invalides", "invalid compressed data"),
        ["cl.recu"] = ("Reçu : {0}  (SHA-256 {1}…)", "Received: {0}  (SHA-256 {1}…)"),
        ["cl.attenteEmpreinte"] = ("en attente de l'empreinte du serveur", "waiting for the server's fingerprint"),
        ["cl.nonVerifieDirect"] = ("non vérifié (envoi direct)", "not verified (direct mode)"),
        ["cl.nouvelEssai"] = ("udp-receiver s'est arrêté avant le début du transfert (code {0}{1}) : nouvel essai ({2}/3)", "udp-receiver stopped before the transfer started (code {0}{1}): retrying ({2}/3)"),
        ["cl.annulee"] = ("réception annulée", "reception cancelled"),
        ["cl.tailleIncorrecte"] = ("taille incorrecte ({0} au lieu de {1} octets)", "wrong size ({0} instead of {1} bytes)"),
        ["cl.interrompu"] = ("transfert interrompu", "transfer interrupted"),
        ["cl.shaOk"] = ("intégrité vérifiée", "integrity verified"),
        ["cl.shaKo"] = ("fichier différent de l'original (contrôle d'intégrité) : supprimé", "file differs from the original (integrity check): deleted"),
        ["cl.shaAbsent"] = ("non vérifié (empreinte non reçue)", "not verified (fingerprint not received)"),
        ["cl.erreurSur"] = ("Erreur sur {0} : {1}", "Error on {0}: {1}"),
        ["cl.serveurPerdu"] = ("Serveur perdu, recherche…", "Server lost, searching…"),
        ["cl.erreurInterne"] = ("Erreur interne (envoi de l'état) : {0}", "Internal error (sending status): {0}"),

        // ----- Rapport -----
        ["r.titre"] = ("Rapport de diffusion", "Broadcast report"),
        ["r.arretee"] = ("diffusion arrêtée manuellement", "broadcast stopped manually"),
        ["r.terminee"] = ("diffusion terminée", "broadcast finished"),
        ["r.pools"] = (" — mode groupes", " — group mode"),
        ["r.verif"] = (" — vérification SHA-256", " — SHA-256 verification"),
        ["r.direct"] = (" — mode direct (sans vérification)", " — direct mode (no verification)"),
        ["r.debitMax"] = (" — débit max {0} Mbit/s", " — max rate {0} Mbit/s"),
        ["r.debut"] = ("début", "start"), ["r.fin"] = ("fin", "end"), ["r.duree"] = ("durée totale", "total duration"),
        ["r.servis"] = ("postes servis", "computers served"),
        ["r.envoyesReseau"] = ("envoyés sur le réseau", "sent over the network"),
        ["r.pourReel"] = ("pour {0} de données réelles", "for {0} of actual data"),
        ["r.gain"] = (" — gain {0:0} %", " — {0:0} % saved"),
        ["r.postes"] = ("Postes", "Computers"),
        ["r.pool"] = ("Groupe", "Group"), ["r.poste"] = ("Poste", "Computer"),
        ["r.resultat"] = ("Résultat", "Result"), ["r.dernierEtat"] = ("Dernier état", "Last status"),
        ["r.ralentissements"] = ("Ralentissements", "Slowdowns"), ["r.aucun"] = ("aucun", "none"),
        ["r.aucunPoste"] = ("Aucun poste", "No computer"),
        ["r.fichiers"] = ("Fichiers", "Files"), ["r.fichier"] = ("Fichier", "File"),
        ["r.tailleReelle"] = ("Taille réelle", "Actual size"), ["r.envoyeReseau"] = ("Envoyé sur le réseau", "Sent over the network"),
        ["r.gainCol"] = ("Gain", "Saved"), ["r.debutCol"] = ("Début", "Start"), ["r.finCol"] = ("Fin", "End"),
        ["r.dureeCol"] = ("Durée", "Duration"), ["r.debitCol"] = ("Débit moyen", "Average rate"),
        ["r.dejaPresent"] = ("Déjà présent", "Already present"), ["r.envoye"] = ("Envoyé", "Sent"), ["r.echec"] = ("Échec", "Failed"),
        ["r.dejaPresentNote"] = ("(déjà présent)", "(already present)"),
        ["r.ok"] = ("OK", "OK"), ["r.nonConcerne"] = ("Non concerné", "Not involved"), ["r.incomplet"] = ("Incomplet ({0}/{1})", "Incomplete ({0}/{1})"),
        ["r.piedPage"] = ("Débit moyen calculé sur la taille réelle des fichiers. Généré par Udpcast GUI", "Average rate computed on the actual file size. Generated by Udpcast GUI"),
        ["r.csvEntete"] = ("Type;Groupe;Nom;IP;Taille réelle (octets);Envoyé sur le réseau (octets);Gain compression (%);Résultat;Détail;Début;Fin;Durée (s);Débit moyen (Mo/s);SHA-256",
                           "Type;Group;Name;IP;Actual size (bytes);Sent over network (bytes);Compression saving (%);Result;Detail;Start;End;Duration (s);Average rate (MB/s);SHA-256"),
        ["r.csvDiffusion"] = ("Diffusion", "Broadcast"), ["r.csvFichier"] = ("Fichier", "File"), ["r.csvPoste"] = ("Poste", "Computer"),
        ["r.csvArretee"] = ("Arrêtée", "Stopped"), ["r.csvTerminee"] = ("Terminée", "Finished"),
    };
}
