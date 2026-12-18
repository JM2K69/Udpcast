using System.Globalization;
using System.Net;
using System.Text;

namespace Udpcast.Core;

/// <summary>
/// Rapport de fin de diffusion : un fichier HTML lisible et un CSV (pour Excel/LibreOffice),
/// avec le résultat de chaque fichier envoyé et de chaque poste.
/// </summary>
public sealed class Rapport
{
    private sealed record Envoi(int Pool, string Nom, long Taille, long OctetsReseau, bool Reussi, bool DejaPresent,
                                DateTime? Debut, DateTime? Fin, string? Empreinte);
    private sealed record Poste(string Nom, string Ip, int Pool, int Recus, string DernierEtat, bool Participe, string Alerte);

    private readonly DateTime _debut;
    private readonly int _nombreFichiers;
    private readonly bool _pools, _compression, _verification;
    private readonly string? _descCompression;
    private readonly int _debitMbits;
    private readonly List<Envoi> _envois = new();
    private readonly List<Poste> _postes = new();

    public Rapport(DateTime debut, IReadOnlyList<FichierDiffusion> fichiers, bool pools, string? compression, bool verification, int debitMbits)
    {
        _descCompression = compression;
        _debut = debut;
        _nombreFichiers = fichiers.Count;
        _pools = pools;
        _compression = compression != null;
        _verification = verification;
        _debitMbits = debitMbits;
    }

    public void AjouterEnvoi(int pool, FichierDiffusion f)
    {
        lock (_envois)
            _envois.Add(new Envoi(pool, f.Nom, f.Taille, f.DejaPresent ? 0 : f.OctetsReseau, f.Reussi, f.DejaPresent,
                                  f.Debut, f.Fin, f.Empreinte));
    }

    public void AjouterPoste(string nom, string ip, int pool, int recus, string dernierEtat, bool participe = true, string alerte = "")
    {
        lock (_postes)
        {
            // En mode pools, un poste en échec peut repasser dans un pool suivant : on garde la dernière tentative
            _postes.RemoveAll(p => p.Nom == nom && p.Ip == ip);
            _postes.Add(new Poste(nom, ip, pool, recus, dernierEtat, participe, alerte));
        }
    }

    private string Resultat(Poste p) =>
        !p.Participe ? L.T("r.nonConcerne") : p.Recus >= _nombreFichiers ? L.T("r.ok") : L.F("r.incomplet", p.Recus, _nombreFichiers);

    /// <summary>Écrit rapport-AAAAMMJJ-HHMMSS.html et .csv, renvoie le chemin du HTML.</summary>
    public string Enregistrer(string dossier, bool arrete)
    {
        Directory.CreateDirectory(dossier);
        string baseNom = Path.Combine(dossier, $"rapport-{_debut:yyyyMMdd-HHmmss}");
        List<Envoi> envois; List<Poste> postes;
        lock (_envois) envois = _envois.ToList();
        lock (_postes) postes = _postes.OrderBy(p => p.Nom, StringComparer.OrdinalIgnoreCase).ToList();

        var fin = DateTime.Now;
        var dureeTotale = fin - _debut;
        var fr = L.Culture;

        // Volumes : données réelles des fichiers réellement envoyés, et octets effectivement passés sur le réseau
        var envoyes = envois.Where(e => !e.DejaPresent && e.Reussi).ToList();
        long totalReel = envoyes.Sum(e => e.Taille);
        long totalReseau = envoyes.Sum(e => e.OctetsReseau > 0 ? e.OctetsReseau : e.Taille);
        double? gainTotal = _compression && totalReel > 0 ? 100.0 * (1 - (double)totalReseau / totalReel) : null;

        // ----- CSV (séparateur ; et BOM UTF-8 : s'ouvre directement dans Excel en français) -----
        var csv = new StringBuilder();
        csv.AppendLine(L.T("r.csvEntete"));
        csv.AppendLine(string.Join(';', L.T("r.csvDiffusion"), "", "", "", totalReel, totalReseau, gainTotal?.ToString("0.0", fr),
            arrete ? L.T("r.csvArretee") : L.T("r.csvTerminee"), "", _debut.ToString("dd/MM/yyyy HH:mm:ss"), fin.ToString("dd/MM/yyyy HH:mm:ss"),
            ((long)dureeTotale.TotalSeconds).ToString(), "", ""));
        foreach (var e in envois)
            csv.AppendLine(string.Join(';', L.T("r.csvFichier"), e.Pool, Csv(e.Nom), "", e.Taille,
                e.DejaPresent ? 0 : e.OctetsReseau, Gain(e)?.ToString("0.0", fr),
                e.DejaPresent ? L.T("r.dejaPresent") : e.Reussi ? L.T("r.ok") : L.T("r.echec"), "",
                e.Debut?.ToString("HH:mm:ss"), e.Fin?.ToString("HH:mm:ss"),
                e.Debut != null && e.Fin != null ? ((long)(e.Fin.Value - e.Debut.Value).TotalSeconds).ToString() : "",
                Debit(e)?.ToString("0.0", fr), e.Empreinte));
        foreach (var p in postes)
            csv.AppendLine(string.Join(';', L.T("r.csvPoste"), p.Pool, Csv(p.Nom), p.Ip, "", "", "", Resultat(p),
                Csv(p.Alerte.Length > 0 ? $"{L.EtatClient(p.DernierEtat)} — {p.Alerte}" : L.EtatClient(p.DernierEtat)), "", "", "", "", ""));
        File.WriteAllText(baseNom + ".csv", csv.ToString(), new UTF8Encoding(true));

        // ----- HTML -----
        int ok = postes.Count(p => p.Participe && p.Recus >= _nombreFichiers);
        int participants = postes.Count(p => p.Participe);
        string carteVolume = _compression
            ? $"""<div class="carte"><b>{OutilsReseau.Taille(totalReseau)}</b>{L.T("r.envoyesReseau")}<br><span class="gris">{L.F("r.pourReel", OutilsReseau.Taille(totalReel))}{(gainTotal is double g ? L.F("r.gain", g) : "")}</span></div>"""
            : $"""<div class="carte"><b>{OutilsReseau.Taille(totalReseau)}</b>{L.T("r.envoyesReseau")}</div>""";
        var h = new StringBuilder();
        h.Append($$"""
            <!DOCTYPE html><html lang="{{L.Langue}}"><head><meta charset="utf-8"><title>{{L.T("r.titre")}} {{_debut.ToString("g", fr)}}</title>
            <style>
            body{font-family:"Segoe UI",system-ui,sans-serif;margin:32px;color:#1b1b1b;background:#fafafa}
            h1{font-weight:600;margin:0 0 4px} .sous{color:#666;margin-bottom:24px}
            .cartes{display:flex;gap:16px;margin-bottom:24px;flex-wrap:wrap}
            .carte{background:#fff;border:1px solid #e5e5e5;border-radius:8px;padding:14px 20px;min-width:150px}
            .carte b{display:block;font-size:26px;font-weight:600}
            table{border-collapse:collapse;width:100%;background:#fff;border:1px solid #e5e5e5;margin-bottom:28px}
            th,td{text-align:left;padding:8px 12px;border-bottom:1px solid #eee;font-size:14px} th{background:#f3f3f3;font-weight:600}
            td.n{text-align:right;white-space:nowrap} th.n{text-align:right}
            .ok{color:#107c10;font-weight:600} .alerte{color:#9d5d00;font-weight:600} .ko{color:#c42b1c;font-weight:600} .gris{color:#888}
            code{font-size:12px;color:#555}
            </style></head><body>
            <h1>{{L.T("r.titre")}}</h1>
            <div class="sous">{{_debut.ToString("D", fr)}} — {{(arrete ? L.T("r.arretee") : L.T("r.terminee"))}}
            {{(_pools ? L.T("r.pools") : "")}}{{(_descCompression != null ? " — " + _descCompression : "")}}{{(_verification ? L.T("r.verif") : L.T("r.direct"))}}
            {{(_debitMbits > 0 ? L.F("r.debitMax", _debitMbits) : "")}}</div>
            <div class="cartes">
              <div class="carte"><b>{{_debut:HH:mm:ss}}</b>{{L.T("r.debut")}}</div>
              <div class="carte"><b>{{fin:HH:mm:ss}}</b>{{L.T("r.fin")}}</div>
              <div class="carte"><b>{{OutilsReseau.Duree(dureeTotale)}}</b>{{L.T("r.duree")}}</div>
              <div class="carte"><b>{{ok}} / {{participants}}</b>{{L.T("r.servis")}}</div>
              {{carteVolume}}
            </div>
            <h2>{{L.T("r.postes")}}</h2>
            <table><tr>{{(_pools ? $"<th>{L.T("r.pool")}</th>" : "")}}<th>{{L.T("r.poste")}}</th><th>IP</th><th>{{L.T("r.resultat")}}</th><th>{{L.T("r.dernierEtat")}}</th><th>{{L.T("r.ralentissements")}}</th></tr>
            """);
        foreach (var p in postes)
        {
            string r = Resultat(p);
            string cls = r == L.T("r.ok") ? "ok" : r == L.T("r.nonConcerne") ? "gris" : "ko";
            h.Append($"<tr>{(_pools ? $"<td>{(p.Pool > 0 ? p.Pool : "—")}</td>" : "")}<td>{E(p.Nom)}</td><td>{E(p.Ip)}</td><td class=\"{cls}\">{E(r)}</td><td>{E(L.EtatClient(p.DernierEtat))}</td><td class=\"{(p.Alerte.Length > 0 ? "alerte" : "gris")}\">{(p.Alerte.Length > 0 ? E(p.Alerte) : L.T("r.aucun"))}</td></tr>\n");
        }
        if (postes.Count == 0) h.Append($"<tr><td colspan=\"6\" class=\"gris\">{L.T("r.aucunPoste")}</td></tr>");
        h.Append($"</table><h2>{L.T("r.fichiers")}</h2><table><tr>" + (_pools ? $"<th>{L.T("r.pool")}</th>" : "") +
                 $"<th>{L.T("r.fichier")}</th><th class=\"n\">{L.T("r.tailleReelle")}</th><th class=\"n\">{L.T("r.envoyeReseau")}</th>" +
                 (_compression ? $"<th class=\"n\">{L.T("r.gainCol")}</th>" : "") +
                 $"<th>{L.T("r.resultat")}</th><th>{L.T("r.debutCol")}</th><th>{L.T("r.finCol")}</th><th class=\"n\">{L.T("r.dureeCol")}</th><th class=\"n\">{L.T("r.debitCol")}</th><th>SHA-256</th></tr>\n");
        foreach (var e in envois)
        {
            string duree = e.Debut != null && e.Fin != null ? OutilsReseau.Duree(e.Fin.Value - e.Debut.Value) : "—";
            string reseau = e.DejaPresent ? $"0 <span class=\"gris\">{L.T("r.dejaPresentNote")}</span>"
                          : e.OctetsReseau > 0 ? OutilsReseau.Taille(e.OctetsReseau) : "—";
            string resultat = e.DejaPresent ? $"<td class=\"ok\">{L.T("r.dejaPresent")}</td>"
                            : e.Reussi ? $"<td class=\"ok\">{L.T("r.envoye")}</td>" : $"<td class=\"ko\">{L.T("r.echec")}</td>";
            h.Append($"<tr>{(_pools ? $"<td>{e.Pool}</td>" : "")}<td>{E(e.Nom)}</td>" +
                     $"<td class=\"n\">{OutilsReseau.Taille(e.Taille)}</td><td class=\"n\">{reseau}</td>" +
                     (_compression ? $"<td class=\"n\">{(Gain(e) is double ge ? ge.ToString("0", fr) + " %" : "—")}</td>" : "") +
                     $"{resultat}<td>{e.Debut?.ToString("HH:mm:ss") ?? "—"}</td><td>{e.Fin?.ToString("HH:mm:ss") ?? "—"}</td>" +
                     $"<td class=\"n\">{duree}</td><td class=\"n\">{(Debit(e) is double d ? L.F("u.mos", d) : "—")}</td>" +
                     $"<td><code>{E(e.Empreinte ?? "—")}</code></td></tr>\n");
        }
        h.Append($"</table><p class=\"gris\">{L.T("r.piedPage")}</p></body></html>");
        File.WriteAllText(baseNom + ".html", h.ToString(), new UTF8Encoding(false));
        return baseNom + ".html";
    }

    /// <summary>Pourcentage économisé par la compression sur ce fichier (null si non compressé).</summary>
    private double? Gain(Envoi e) =>
        _compression && !e.DejaPresent && e.Taille > 0 && e.OctetsReseau > 0 ? Math.Max(0, 100.0 * (1 - (double)e.OctetsReseau / e.Taille)) : null;

    private static double? Debit(Envoi e) =>
        e.Debut != null && e.Fin != null && (e.Fin.Value - e.Debut.Value).TotalSeconds > 0.5
            ? e.Taille / (e.Fin.Value - e.Debut.Value).TotalSeconds / (1 << 20) : null;

    private static string E(string s) => WebUtility.HtmlEncode(s);
    /// <summary>
    /// Cellule CSV. Les noms de postes et de fichiers viennent du réseau : un texte commençant par = + - @
    /// serait exécuté comme une formule par Excel (injection CSV). Il est précédé d'une apostrophe.
    /// </summary>
    internal static string Csv(string s)
    {
        if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t' or '\r') s = "'" + s;
        return s.Contains(';') || s.Contains('"') || s.Contains('\n') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }
}
