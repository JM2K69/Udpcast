// Banc de test sans interface : un serveur et deux clients dans le même processus,
// sur la boucle locale. Usage : UDPCAST_BIN=<dossier des binaires udpcast> dotnet run
using System.Security.Cryptography;
using Udpcast.Core;

if (args.Contains("en")) L.Definir("en");
if (args.Contains("retraduire"))
{
    foreach (var t in new[] { "Prêt", "En file", "SHA-256 connu", "Déjà présent sur tous les postes",
                              L.FDans("fr", "sv.moyenneSha", 176.8, "17 s"), L.FDans("fr", "sv.statutEnvoi", "Pool 2 — ", 3, 10, "win11.vhdx"),
                              L.FDans("fr", "sv.progTexte", "demain", DateTime.Today.AddDays(1).AddHours(22), "5 h 12 min"), "texte inconnu" })
    {
        L.Definir("en"); var en = L.Retraduire(t);
        L.Definir("fr"); var retour = L.Retraduire(en);
        Console.WriteLine($"{t}  →  {en}  →  {retour}");
    }
    return 0;
}
if (args.Contains("chemins"))
{
    // Chemins reçus du réseau : ils doivent toujours rester dans le dossier de réception
    string d = Path.Combine(Path.GetTempPath(), "reception");
    foreach (var n in new[] { "MaVM/Virtual Hard Disks/disque.vhdx", "../../etc/passwd", "a/../../b.txt", "/etc/shadow",
                              "C:/Windows/System32/x.dll", "MaVM\\Snapshots\\é ü.avhdx", "./x", "a/ /b", "", "....//x" })
        Console.WriteLine($"{n,-40} → {OutilsReseau.CheminRelatifSur(d, n) ?? "(refusé)"}");
    return 0;
}
if (args.Contains("annonce"))
{
    // Une diffusion de 2000 fichiers : l'annonce doit rester petite (fenêtre d'empreintes)
    var toutes = Enumerable.Range(0, 2000).ToDictionary(i => i, i => Convert.ToHexString(SHA256.HashData(BitConverter.GetBytes(i))));
    var vus = Enumerable.Range(1, 40).Select(i => $"POSTE-SALLE-B12-{i:00}").ToArray();
    bool ok = true;
    foreach (int index in new[] { 0, 5, 1500, 1999, -1 })
    {
        var choix = ServeurDiffusion.ChoisirEmpreintes(toutes, index, ServeurDiffusion.FenetreEmpreintes)!;
        var a = new Annonce("abcd1234", index, 2000, new string('x', 200), 1L << 40, 9000, EtatsAnnonce.Attente, "SERVEUR",
                            SessionEmpreintes: "abcd1234", Empreintes: choix, Vus: vus, RendezVous: Constantes.GroupeRendezVous);
        int taille = Json.Encoder('A', a, Json.DeriverCle("salle")).Length;
        bool attendu = index < 0 ? choix.ContainsKey(1999) : choix.ContainsKey(index);
        ok &= taille < 8192 && attendu;
        Console.WriteLine($"index {index,5} : {choix.Count} empreintes [{string.Join(",", choix.Keys.Order())}], {taille} octets {(attendu ? "" : "— FICHIER EN COURS ABSENT")}");
    }
    Console.WriteLine(ok ? "ANNONCE OK" : "ANNONCE KO");
    return ok ? 0 : 1;
}
if (args.Length > 0 && args[0] == "demo")
{
    // Salle de démonstration pour les captures de la documentation. Des postes PC-02…PC-12 suivent les annonces
    // du serveur (fenêtre ouverte sur ce PC, carte « Automatique ») et lui envoient des états signés depuis
    // 127.0.0.12…, comme de vrais postes, sans recevoir de données : connexion, réception, terminé.
    // PC-06 est en pause, PC-09 a un disque plein, PC-12 s'éteint. Un vrai client (PC-01) peut s'y ajouter.
    // demo <code de salle> <secondes> [en]
    string code = args[1];
    int secondes = int.Parse(args[2]);
    string disquePlein = L.Anglais ? "not enough disk space" : "espace disque insuffisant";
    var cleDemo = Json.DeriverCle(code);
    var adresseServeur = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, Constantes.PortEtats);
    var postes = Enumerable.Range(2, 11).Select(i => (Nom: $"PC-{i:00}",
        Envoi: new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Parse($"127.0.0.{10 + i}"), 0)))).ToList();

    using var ecoute = new System.Net.Sockets.UdpClient(System.Net.Sockets.AddressFamily.InterNetwork) { ExclusiveAddressUse = false };
    ecoute.Client.SetSocketOption(System.Net.Sockets.SocketOptionLevel.Socket, System.Net.Sockets.SocketOptionName.ReuseAddress, true);
    ecoute.Client.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Any, Constantes.PortAnnonces));
    OutilsReseau.RejoindreGroupe(ecoute, System.Net.IPAddress.Parse(Constantes.GroupeControle), InterfaceReseau.Auto);
    ecoute.Client.ReceiveTimeout = 300;

    Annonce? derniere = null;
    string? session = null;            // dernière session suivie
    int reussis = 0, indexCourant = -1, nombre = 0;
    DateTime debutFichier = DateTime.UtcNow;
    var debut = DateTime.UtcNow;
    var prochainEnvoi = DateTime.UtcNow;
    for (int tour = 0; (DateTime.UtcNow - debut).TotalSeconds < secondes;)
    {
        try
        {
            var de = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0);
            var donnees = ecoute.Receive(ref de);
            if (Json.Decoder<Annonce>(donnees, 'A', cleDemo, out var a) == Decodage.Valide && a != null)
            {
                if (derniere == null || a.Sequence >= derniere.Sequence) derniere = a;
            }
        }
        catch (System.Net.Sockets.SocketException) { }
        if (DateTime.UtcNow < prochainEnvoi) continue;
        prochainEnvoi = DateTime.UtcNow.AddSeconds(1);

        var an = derniere;
        bool enDiffusion = an != null && an.Session.Length > 0 && an.Etat is EtatsAnnonce.Attente or EtatsAnnonce.Transfert;
        if (enDiffusion)
        {
            if (an!.Session != session) { session = an.Session; reussis = 0; indexCourant = -1; }
            nombre = an.Nombre;
            if (an.Index != indexCourant)
            {
                if (indexCourant >= 0) reussis = Math.Max(reussis, an.Index);
                indexCourant = an.Index;
                debutFichier = DateTime.UtcNow;
            }
        }
        else if (session != null && indexCourant >= 0) { reussis = Math.Max(reussis, nombre); indexCourant = -1; }

        foreach (var (nom, envoi, k) in postes.Select((p, k) => (p.Nom, p.Envoi, k)))
        {
            if (nom == "PC-12" && tour > 0) continue;   // éteint : passe « hors ligne »
            double vitesse = 120e6 * (1 - 0.01 * k);   // octets par seconde, un peu différente pour chaque poste
            double t = (DateTime.UtcNow - debutFichier).TotalSeconds;
            EtatClient etat = nom switch
            {
                "PC-06" => new(nom, EtatsClient.Desactive, null, 0, 0, null),
                "PC-09" => new(nom, EtatsClient.Erreur, null, 0, 0, disquePlein),
                _ when enDiffusion && an!.Etat == EtatsAnnonce.Attente =>
                    new(nom, EtatsClient.Connexion, an.Nom, 0, an.Taille, null, session, reussis),
                // Dernier fichier reçu en entier : terminé, avant que le serveur fasse le bilan
                _ when enDiffusion && an!.Index == an.Nombre - 1 && t * vitesse >= an.Taille =>
                    new(nom, EtatsClient.Termine, null, 0, 0, null, session, an.Nombre),
                _ when enDiffusion =>
                    new(nom, EtatsClient.Reception, an!.Nom, (long)Math.Min(an.Taille * 0.995, t * vitesse), an.Taille, null, session, reussis),
                _ when session != null => new(nom, EtatsClient.Termine, null, 0, 0, null, session, reussis),
                _ => new(nom, EtatsClient.Pret, null, 0, 0, null),
            };
            var paquet = Json.Encoder('E', etat, cleDemo);
            try { envoi.Send(paquet, paquet.Length, adresseServeur); } catch (System.Net.Sockets.SocketException) { }
        }
        tour++;
    }
    return 0;
}
if (args.Contains("rejeu"))
{
    // Annonces signées envoyées à un client : copie (même numéro), annonce plus ancienne de la même instance,
    // annonce d'une autre instance datant de 20 min (rejeu) : une seule doit être traitée, et le rejeu signalé
    var lo0 = OutilsReseau.Interfaces(avecBoucleLocale: true).First(i => System.Net.IPAddress.IsLoopback(i.Ip));
    string dossier = Path.Combine(Path.GetTempPath(), "banc-rejeu");
    using var client = new ClientReception { Interface = lo0, NomPoste = "poste1", Dossier = dossier, CodeSalle = "salle" };
    var journal = new List<string>();
    client.Journal += m => { lock (journal) journal.Add(m); Console.WriteLine($"[client] {m}"); };
    client.Ouvrir();
    var cle = Json.DeriverCle("salle");
    using var envoi = new System.Net.Sockets.UdpClient();
    envoi.Client.SetSocketOption(System.Net.Sockets.SocketOptionLevel.IP, System.Net.Sockets.SocketOptionName.MulticastInterface, System.Net.IPAddress.Loopback.GetAddressBytes());
    var groupe = new System.Net.IPEndPoint(System.Net.IPAddress.Parse(Constantes.GroupeControle), Constantes.PortAnnonces);
    long maintenant = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    void Envoyer(string id, long seq, string message)
    {
        var a = new Annonce("", -1, 0, "", 0, 9000, EtatsAnnonce.SalleAttente, "SERVEUR", Pool: 1,
                            Message: message + "|" + message, IdServeur: id, Sequence: seq);
        var paquet = Json.Encoder('A', a, cle);
        envoi.Send(paquet, paquet.Length, groupe);
        Thread.Sleep(300);
    }
    await Task.Delay(1000);
    Envoyer("A", maintenant, "premiere");
    Envoyer("A", maintenant, "copie");                 // même numéro : ignorée
    Envoyer("A", maintenant - 5, "ancienne");          // plus ancienne : ignorée
    Envoyer("B", maintenant - 20 * 60_000, "rejeu");   // autre instance, 20 min plus tôt : rejeu
    string intermediaire = client.Statut;               // doit être resté « premiere »
    Envoyer("A", maintenant + 1000, "suivante");       // plus récente : traitée
    await Task.Delay(500);
    string statut = client.Statut;
    bool rejeuSignale;
    lock (journal) rejeuSignale = journal.Any(l => l.Contains("rejeu") || l.Contains("replay"));
    bool ok = intermediaire.Contains("premiere") && statut.Contains("suivante") && rejeuSignale;
    Console.WriteLine($"Statut après copie, ancienne et rejeu : « {intermediaire} » ; final : « {statut} » ; rejeu signalé : {rejeuSignale}");
    Console.WriteLine(ok ? "REJEU OK" : "REJEU KO");
    return ok ? 0 : 1;
}
if (args.Contains("fuite"))
{
    // L'écriture échoue en cours de route (tube cassé) : Copier doit rendre la main, et la lecture et les
    // threads de compression doivent s'arrêter. Sinon chaque échec garde ≈ 50 Mo de morceaux en mémoire.
    var donnees = new byte[64 << 20];
    Random.Shared.NextBytes(donnees);
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    long memoireAvant = GC.GetTotalMemory(true);
    bool fini = true;
    for (int essai = 0; essai < 10; essai++)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var copie = CompresseurParallele.Copier(new MemoryStream(donnees), sha, new SortieCassee(), ProfilCompression.Rapide, 2, _ => { }, default);
        fini &= await Task.WhenAny(copie, Task.Delay(10000)) == copie && copie.IsFaulted;
    }
    await Task.Delay(1000);
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    long retenu = (GC.GetTotalMemory(true) - memoireAvant) >> 20;
    Console.WriteLine($"10 échecs d'écriture : Copier {(fini ? "rend la main" : "BLOQUÉ")}, mémoire retenue {retenu} Mo");
    bool ok = fini && retenu < 50;
    Console.WriteLine(ok ? "FUITE OK" : "FUITE KO");
    return ok ? 0 : 1;
}
if (args.Contains("mesure"))
{
    // Mesure du débit de compression : utile pour choisir un profil
    string f = args[Array.IndexOf(args, "mesure") + 1];
    long taille = new FileInfo(f).Length;
    foreach (var profil in new[] { ProfilCompression.Rapide, ProfilCompression.Equilibre, ProfilCompression.Maximal })
        foreach (var c in new[] { 1, Environment.ProcessorCount })
        {
            using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            await using var src = File.OpenRead(f);
            var compte = new MemoryStream();
            var chrono = System.Diagnostics.Stopwatch.StartNew();
            var sortie = new Udpcast.Core.FluxLimite(Stream.Null, 0);
            await Udpcast.Core.CompresseurParallele.Copier(src, sha, sortie, profil, c, _ => { }, default);
            double s = chrono.Elapsed.TotalSeconds;
            Console.WriteLine($"{profil,-10} {c} cœur(s) : {taille / s / 1048576,7:0} Mo/s en entrée, sortie {100.0 * sortie.Ecrits / taille,5:0.0} % de la taille");
        }
    // Vérifie que la concaténation de membres gzip se décompresse en un seul flux identique
    {
        await using var src = File.OpenRead(f);
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        var ms = new MemoryStream();
        await Udpcast.Core.CompresseurParallele.Copier(src, sha, ms, ProfilCompression.Rapide, 2, _ => { }, default);
        ms.Position = 0;
        var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Decompress);
        var ch = System.Diagnostics.Stopwatch.StartNew();
        var h2 = System.Security.Cryptography.SHA256.HashData(gz);
        Console.WriteLine($"Client (décompression + SHA-256, 1 cœur) : {new FileInfo(f).Length / ch.Elapsed.TotalSeconds / 1048576:0} Mo/s");
        var ch2 = System.Diagnostics.Stopwatch.StartNew();
        System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f));
        Console.WriteLine($"SHA-256 seul : {new FileInfo(f).Length / ch2.Elapsed.TotalSeconds / 1048576:0} Mo/s");
        Console.WriteLine("Décompression du flux parallèle : " + (Convert.ToHexString(h2) == Convert.ToHexString(sha.GetHashAndReset()) ? "IDENTIQUE" : "DIFFÉRENT"));
    }
    return 0;
}

var lo = OutilsReseau.Interfaces(avecBoucleLocale: true).First(i => System.Net.IPAddress.IsLoopback(i.Ip));
string racine = Path.Combine(Path.GetTempPath(), "banc-udpcast");
if (Directory.Exists(racine)) Directory.Delete(racine, true);
string source = Directory.CreateDirectory(Path.Combine(racine, "source")).FullName;

var tailles = new (string Nom, int Taille)[] { ("petit.iso", 5_000_000), ("été ü disque.vhdx", 20_000_000), ("vide.txt", 0), ("creux.vhdx", 40_000_000) };
foreach (var (nom, taille) in tailles)
{
    var d = new byte[taille];
    if (nom.StartsWith("creux")) Random.Shared.NextBytes(d.AsSpan(0, taille / 10));   // 90 % de zéros : très compressible
    else Random.Shared.NextBytes(d);
    File.WriteAllBytes(Path.Combine(source, nom), d);
}

using var serveur = new ServeurDiffusion { Interface = lo, AttenteMax = 20, DebitMbits = 150,
    Compression = args.Contains("gzip"), ModeDirect = args.Contains("direct"), CodeSalle = "salle-B12", DossierRapports = Path.Combine(racine, "rapports") };
serveur.Journal += m => Console.WriteLine($"[serveur] {m}");
foreach (var a in args)
{
    if (a.StartsWith("profil=")) serveur.Profil = Enum.Parse<ProfilCompression>(a[7..]);
    if (a.StartsWith("coeurs=")) serveur.Coeurs = int.Parse(a[7..]);
    if (a.StartsWith("debit=")) serveur.DebitMbits = int.Parse(a[6..]);
}
serveur.Ouvrir();

var clients = new List<ClientReception>();
// Une ancienne version différente est déjà sur le poste 1 : elle doit être remplacée après vérification
Directory.CreateDirectory(Path.Combine(racine, "client1"));
File.WriteAllText(Path.Combine(racine, "client1", "petit.iso"), "ancienne version");
bool pools = args.Contains("pools");
int nbClients = int.Parse(args.FirstOrDefault(a => a.All(char.IsDigit)) ?? "2");
if (pools) { serveur.ModePools = true; serveur.TaillePool = 1; }
// Scénarios d'erreur : résultat attendu de la diffusion, et fichiers qui ne doivent pas arriver
bool reussiteAttendue = true;
var absentsAttendus = new HashSet<string>();
if (args.Contains("personne"))
{
    // Aucun poste ne se connecte : la diffusion doit s'arrêter d'elle-même, en échec (udp-sender attendrait sans fin)
    serveur.DelaiSansRecepteur = TimeSpan.FromSeconds(15);
    reussiteAttendue = false;
}
for (int i = 1; i <= nbClients; i++)
{
    var c = new ClientReception { Interface = lo, NomPoste = $"poste{i}", Dossier = Path.Combine(racine, $"client{i}"), CodeSalle = "salle-B12" };
    int n = i;
    c.Journal += m => Console.WriteLine($"[client{n}] {m}");
    c.Ouvrir();
    clients.Add(c);
}

ClientReception? intrus = null;
if (args.Contains("intrus"))
{
    intrus = new ClientReception { Interface = lo, NomPoste = "intrus", Dossier = Path.Combine(racine, "intrus"), CodeSalle = "autre-code" };
    intrus.Journal += m => Console.WriteLine($"[intrus] {m}");
    intrus.Ouvrir();
}
await Task.Delay(3000);
if (intrus != null) Console.WriteLine($"Intrus : serveur = « {intrus.ServeurTexte} », trouvé = {intrus.ServeurTrouve}");
Console.WriteLine($"Clients vus par le serveur : {string.Join(", ", serveur.Clients.Select(c => $"{c.Poste}={c.Etat}"))}");
if (args.Contains("arbo"))
{
    // Fausse VM exportée de Hyper-V : arborescence, même nom dans deux dossiers, nom accentué
    var vm = Path.Combine(racine, "export", "MaVM été");
    var arbo = new (string Rel, int Taille)[] {
        ("Virtual Hard Disks/disque.vhdx", 8_000_000), ("Virtual Machines/ABCD-1234.vmcx", 50_000),
        ("Virtual Machines/ABCD-1234.vmgs", 30_000), ("Snapshots/disque.vhdx", 1_000_000), ("Snapshots/Sous dossier/notes é.txt", 1234) };
    foreach (var (rel, t) in arbo)
    {
        var f = Path.Combine(vm, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        var d = new byte[t]; Random.Shared.NextBytes(d); File.WriteAllBytes(f, d);
    }
    Console.WriteLine($"Dossier ajouté : {serveur.AjouterDossier(vm)} fichier(s) : {string.Join(", ", serveur.Fichiers.Select(f => f.Nom))}");
    tailles = arbo.Select(a => ("MaVM été/" + a.Rel, a.Taille)).ToArray();
    source = Path.Combine(racine, "export");
}
else
    foreach (var (nom, _) in tailles) serveur.AjouterFichier(Path.Combine(source, nom));

// Ancienne version ouverte sur le poste 1 (VM lancée) : le fichier vérifié doit être gardé sous « petit (2).iso »
FileStream? verrou = args.Contains("verrou")
    ? new FileStream(Path.Combine(racine, "client1", "petit.iso"), FileMode.Open, FileAccess.Read, FileShare.Read) : null;
if (args.Contains("illisible"))
{
    // Fichier source illisible (droits) : seul ce fichier échoue, les suivants partent, et la diffusion est un échec
    Process("icacls", $"\"{Path.Combine(source, "été ü disque.vhdx")}\" /deny \"{Environment.UserName}\":(R)");
    absentsAttendus.Add("été ü disque.vhdx");
    reussiteAttendue = false;
}
if (args.Contains("manquant"))
{
    // Mode pools, fichier disparu du serveur : chaque groupe échoue ; les postes doivent être écartés après
    // 2 groupes ratés et la diffusion se terminer seule (salle vide)
    serveur.FinSalleVide = TimeSpan.FromSeconds(15);
    File.Delete(Path.Combine(source, "vide.txt"));
    absentsAttendus.Add("vide.txt");
    reussiteAttendue = false;
}

var diff = serveur.DiffuserAsync();
var limite = DateTime.UtcNow.AddSeconds(150);
bool depasse = false;
while (!diff.IsCompleted)
{
    if (pools && serveur.Clients.Count(c => c.Servi) == nbClients) { Console.WriteLine("Tous les postes servis : arrêt"); serveur.Arreter(); }
    if (DateTime.UtcNow > limite && !depasse) { Console.WriteLine("TEMPS DÉPASSÉ"); depasse = true; serveur.Arreter(); }
    await Task.Delay(1000);
    Console.WriteLine($"  global {serveur.PourcentageGlobal:0}% | " + string.Join(" | ", serveur.Fichiers.Select(f => $"{f.Nom}: {f.Etat} {f.Pourcentage:0}% {f.Detail}"))
        + " || " + string.Join(" | ", serveur.Clients.Select(c => $"{c.Poste}: {c.Etat} {c.Pourcentage:0}% {c.PoolTexte}"))
        + $" || {serveur.Statut} || client2: {clients.LastOrDefault()?.Statut}");
}
await diff;
await Task.Delay(2500);

if (args.Contains("deux"))
{
    // 2e diffusion, programmée dans 5 s : tous les fichiers sont déjà présents sur les postes
    serveur.Programmer(DateTime.Now.AddSeconds(5));
    Console.WriteLine($"Programmation : {serveur.ProgrammationTexte}");
    while (serveur.EstProgramme || !serveur.EnCours) { await Task.Delay(500); if (!serveur.EstProgramme && !serveur.EnCours) break; }
    Console.WriteLine("Diffusion programmée démarrée");
    while (serveur.EnCours) await Task.Delay(500);
    foreach (var f in serveur.Fichiers) Console.WriteLine($"2e diffusion — {f.Nom} : {f.Etat}");
    Console.WriteLine($"Client1, 2e passage : {string.Join(" | ", clients[0].Historique.Take(tailles.Length).Select(h => $"{h.Nom}: {h.Detail}"))}");
}

if (args.Contains("illisible"))
    Process("icacls", $"\"{Path.Combine(source, "été ü disque.vhdx")}\" /remove:d \"{Environment.UserName}\"");

bool tout = true;
foreach (var (c, i) in clients.Select((c, i) => (c, i + 1)))
    foreach (var (nom, _) in tailles)
    {
        string a = Path.Combine(source, nom), b = Path.Combine(racine, $"client{i}", nom);
        if (verrou != null && i == 1 && nom == "petit.iso")
        {
            // L'ancienne version, ouverte, est intacte ; la nouvelle est à côté
            bool garde = File.ReadAllText(b) == "ancienne version";
            Console.WriteLine($"client1 petit.iso (ouvert) : {(garde ? "ancienne version intacte" : "MODIFIÉ")}");
            tout &= garde;
            b = Path.Combine(racine, "client1", "petit (2).iso");
        }
        if (absentsAttendus.Contains(nom))
        {
            bool absent = !File.Exists(b);
            tout &= absent;
            Console.WriteLine($"client{i} {nom} : {(absent ? "absent, comme attendu" : "PRÉSENT ALORS QU'IL NE DEVRAIT PAS")}");
            continue;
        }
        bool ok = File.Exists(b) && Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(a))) == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(b)));
        tout &= ok;
        Console.WriteLine($"client{i} {nom} : {(ok ? "IDENTIQUE" : "DIFFÉRENT/ABSENT")}");
    }
verrou?.Dispose();
Console.WriteLine($"Diffusion réussie selon le serveur : {serveur.DerniereDiffusionReussie} (attendu : {reussiteAttendue})");
tout &= serveur.DerniereDiffusionReussie == reussiteAttendue && !depasse;
foreach (var f in serveur.Fichiers) Console.WriteLine($"Envoi {f.Nom} : {f.Etat} — {f.Detail}");
Console.WriteLine($"Historique client1 détails : {string.Join(" | ", clients.FirstOrDefault()?.Historique.Select(h => $"{h.Nom}: {h.Detail}") ?? [])}");
Console.WriteLine($"Rapport : {serveur.DernierRapport}");
foreach (var c in serveur.Clients) Console.WriteLine($"Alerte {c.Poste} : « {c.Alerte} »");
Console.WriteLine($"Historique client1 : {string.Join(", ", clients.FirstOrDefault()?.Historique.Select(h => $"{h.Nom}={h.Etat}") ?? [])}");
var partiels = Directory.EnumerateFiles(racine, "*" + ClientReception.ExtensionPartielle, SearchOption.AllDirectories).ToList();
Console.WriteLine($"Fichiers partiels restants : {partiels.Count}");
tout &= partiels.Count == 0;
Console.WriteLine(tout ? "RÉSULTAT : OK" : "RÉSULTAT : ÉCHEC");
foreach (var c in clients) c.Dispose();
return tout ? 0 : 1;

static void Process(string exe, string arguments)
{
    using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, arguments) { UseShellExecute = false, RedirectStandardOutput = true })!;
    p.WaitForExit();
}

/// <summary>Flux de sortie qui casse après 3 écritures (comme un tube dont udp-sender s'est arrêté).</summary>
sealed class SortieCassee : Stream
{
    private int _n;
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> b, CancellationToken j = default) =>
        ++_n > 3 ? throw new IOException("tube cassé") : ValueTask.CompletedTask;
    public override void Write(byte[] b, int o, int c) => WriteAsync(b.AsMemory(o, c)).AsTask().GetAwaiter().GetResult();
    public override void Flush() { }
    public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
    public override long Length => 0; public override long Position { get => 0; set { } }
    public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
    public override long Seek(long o, SeekOrigin s) => 0; public override void SetLength(long v) { }
}
