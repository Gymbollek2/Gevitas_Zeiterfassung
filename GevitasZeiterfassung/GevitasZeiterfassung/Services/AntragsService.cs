using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using GevitasZeiterfassung.Services.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Services;

public enum AntragsFilter
{
    Offen,
    Erledigt,
    Alle
}

/// <summary>
/// Anträge auf Abwesenheiten, deren Löschung, Freigaben für einzelne Tage und die Übertragung von Resturlaub.
/// Entscheiden muss die disziplinarische Führungskraft; ist sie abwesend, die nächsthöhere. Kein Genehmiger
/// (null) bedeutet immer: Die Personalabteilung ist zuständig.
/// </summary>
public class AntragsService(
    ApplicationDbContext db, Uhr uhr, BenachrichtigungsService benachrichtigungen, UrlaubService urlaub, IOptions<ZeiterfassungOptions> optionen)
{
    private const string LinkZuGenehmigen = "/Antraege/Genehmigen";
    private const string LinkEigene = "/Antraege?filter=Alle";
    private const string StimmtEtwasNicht = "Stimmt etwas nicht? Dann melde dich bei deiner Personalabteilung.";

    /// <summary>Freigaben für einen einzelnen Tag.</summary>
    public static readonly IReadOnlyList<AntragsArt> Freigaben = [AntragsArt.ArbeitUeber10Stunden, AntragsArt.ArbeitVorRahmen, AntragsArt.ArbeitNachRahmen];

    private readonly ZeiterfassungOptions _optionen = optionen.Value;

    // ---------- Anträge stellen ----------

    /// <param name="durchPersonal">Die Personalabteilung trägt für jemanden ein, dann gilt die Abwesenheit sofort als genehmigt.</param>
    public async Task<Ergebnis> AbwesenheitBeantragenAsync(
        int mitarbeiterId, DateOnly von, DateOnly bis, string? artCode, string? bemerkung, bool durchPersonal = false)
    {
        var person = await db.Mitarbeiter.SingleAsync(m => m.Id == mitarbeiterId);
        var art = await db.Abwesenheitsarten.SingleOrDefaultAsync(a => a.Code == artCode && a.Aktiv);
        if (art is null || (art.NurPersonal && !durchPersonal))
        {
            return Ergebnis.Fehler("Bitte wähle eine Art der Abwesenheit.");
        }

        if (await PruefenAsync(person, art, von, bis) is { } fehler)
        {
            return Ergebnis.Fehler(fehler);
        }

        var abwesenheit = db.Abwesenheiten.Add(new Abwesenheit
        {
            MitarbeiterId = mitarbeiterId,
            Art = art,
            ArtCode = art.Code,
            Von = von,
            Bis = bis,
            Status = durchPersonal ? AbwesenheitsStatus.Genehmigt : AbwesenheitsStatus.Beantragt,
            Bemerkung = bemerkung.Bereinigt(),
            ErstelltAm = uhr.Jetzt
        }).Entity;

        var zeitraum = Zeitformat.Zeitraum(von, bis);
        if (durchPersonal)
        {
            await benachrichtigungen.MeldenAsync(mitarbeiterId, $"Die Personalabteilung hat für dich „{art.Name}“ eingetragen: {zeitraum}.",
                $"/Kalender?monat={von:yyyy-MM}", "Im Kalender ansehen",
                new Mailinhalt("Neue Abwesenheit in deinem Kalender", "die Personalabteilung hat eine Abwesenheit für dich eingetragen. Du musst nichts weiter tun.")
                {
                    Betreff = $"Für dich eingetragen: {art.Name}, {zeitraum}",
                    Rubrik = "Abwesenheit",
                    Zeitraum = (von, bis, Arbeitstage(person, von, bis)),
                    Angaben = [("Art", art.Name)],
                    Zitat = bemerkung.Bereinigt() is { } text ? ("Personalabteilung", text) : null,
                    Hinweis = StimmtEtwasNicht
                });
            await benachrichtigungen.SpeichernAsync();
            return Ergebnis.Ok($"„{art.Name}“ ist für {person.VollerName} eingetragen: {zeitraum}.");
        }

        var antrag = await AnlegenAsync(person, AntragsArt.Abwesenheit, von, bis, bemerkung, abwesenheit);
        await benachrichtigungen.SpeichernAsync();
        return Ergebnis.Ok($"Dein Antrag „{art.Name}“ ging an {await NameAsync(antrag.GenehmigerId)}."
            + (art.NachweisErforderlich ? " Bitte reiche den Nachweis (Urkunde) bei der Personalabteilung ein." : ""));
    }

    /// <summary>
    /// Offene Anträge werden zurückgezogen. Für schon genehmigte Abwesenheiten entsteht ein Löschantrag,
    /// nur die Personalabteilung löscht sie direkt.
    /// </summary>
    /// <param name="von">Erster Tag, der gelöscht werden soll. So lässt sich auch ein einzelner Tag herausnehmen, an dem doch gearbeitet wurde.</param>
    public async Task<Ergebnis> AbwesenheitLoeschenAsync(
        int mitarbeiterId, int abwesenheitId, DateOnly von, DateOnly bis, string? bemerkung, bool durchPersonal = false)
    {
        var abwesenheit = await db.Abwesenheiten.Include(a => a.Art).Include(a => a.Mitarbeiter)
            .SingleOrDefaultAsync(a => a.Id == abwesenheitId && a.MitarbeiterId == mitarbeiterId);
        if (abwesenheit is not { IstWirksam: true })
        {
            return Ergebnis.Fehler("Diese Abwesenheit gibt es nicht mehr.");
        }

        var offene = await db.Antraege.Include(a => a.Antragsteller)
            .Where(a => a.AbwesenheitId == abwesenheitId && a.Status == AntragsStatus.Offen)
            .ToListAsync();
        if (abwesenheit.Status == AbwesenheitsStatus.Beantragt)
        {
            // Über einen offenen Antrag wird nur im Ganzen entschieden, also lässt er sich auch nur ganz zurückziehen.
            (von, bis) = (abwesenheit.Von, abwesenheit.Bis);
        }
        else if (bis < von || von < abwesenheit.Von || bis > abwesenheit.Bis)
        {
            return Ergebnis.Fehler($"Wähle Tage aus dem Zeitraum {Zeitformat.Zeitraum(abwesenheit.Von, abwesenheit.Bis)}.");
        }

        if (durchPersonal || abwesenheit.Status == AbwesenheitsStatus.Beantragt)
        {
            foreach (var antrag in offene)
            {
                await ZurueckziehenAsync(antrag);
            }

            if (durchPersonal)
            {
                Herausnehmen(abwesenheit, von, bis);
                var (art, zeitraum) = (abwesenheit.Art!.Name, Zeitformat.Zeitraum(von, bis));
                await benachrichtigungen.MeldenAsync(mitarbeiterId, $"Die Personalabteilung hat „{art}“ gelöscht: {zeitraum}.",
                    $"/Kalender?monat={von:yyyy-MM}", "Im Kalender ansehen",
                    new Mailinhalt("Abwesenheit gelöscht", "die Personalabteilung hat eine Abwesenheit aus deinem Kalender gelöscht. Diese Tage zählen wieder ganz normal:")
                    {
                        Betreff = $"Gelöscht: {art}, {zeitraum}",
                        Rubrik = "Abwesenheit",
                        Zeitraum = (von, bis, Arbeitstage(abwesenheit.Mitarbeiter!, von, bis)),
                        Angaben = [("Art", art)],
                        Zitat = bemerkung.Bereinigt() is { } text ? ("Personalabteilung", text) : null,
                        Hinweis = StimmtEtwasNicht
                    });
            }
            else
            {
                abwesenheit.Status = AbwesenheitsStatus.Zurueckgezogen;
            }

            await benachrichtigungen.SpeichernAsync();
            return Ergebnis.Ok(durchPersonal ? "Die Abwesenheit ist gelöscht." : "Dein Antrag ist zurückgezogen.");
        }

        if (offene.Count > 0)
        {
            return Ergebnis.Fehler("Die Löschung hast du schon beantragt.");
        }

        var loeschantrag = await AnlegenAsync(abwesenheit.Mitarbeiter!, AntragsArt.AbwesenheitLoeschen, von, bis, bemerkung, abwesenheit);
        await benachrichtigungen.SpeichernAsync();
        return Ergebnis.Ok($"Dein Antrag auf Löschung ging an {await NameAsync(loeschantrag.GenehmigerId)}. Bis dahin gilt die Abwesenheit weiter.");
    }

    /// <summary>Die Personalabteilung ändert die Art, zum Beispiel „Krank mit eAU“ in „Krank mit Attest“, sobald es vorliegt.</summary>
    public async Task<Ergebnis> UmbuchenAsync(int abwesenheitId)
    {
        var abwesenheit = await db.Abwesenheiten.Include(a => a.Art).SingleOrDefaultAsync(a => a.Id == abwesenheitId);
        if (abwesenheit is not { IstWirksam: true, Art.UmbuchenNach: { } code }
            || await db.Abwesenheitsarten.SingleOrDefaultAsync(a => a.Code == code) is not { } ziel)
        {
            return Ergebnis.Fehler("Diese Abwesenheit lässt sich nicht umbuchen.");
        }

        abwesenheit.ArtCode = ziel.Code;
        abwesenheit.Art = ziel;
        await db.SaveChangesAsync();
        return Ergebnis.Ok($"Die Abwesenheit ist jetzt als „{ziel.Name}“ gebucht.");
    }

    /// <summary>Freigaben gelten ab dem Antrag und werden bei einer Ablehnung wieder entzogen.</summary>
    public async Task<Ergebnis> FreigabeBeantragenAsync(int mitarbeiterId, DateOnly datum, IReadOnlyCollection<AntragsArt> arten, string? bemerkung)
    {
        if (datum > uhr.Heute)
        {
            return Ergebnis.Fehler("Freigaben gibt es nur für Tage, an denen du schon gearbeitet hast.");
        }

        var person = await db.Mitarbeiter.SingleAsync(m => m.Id == mitarbeiterId);
        var berechtigung = await BerechtigungAsync(mitarbeiterId, datum)
            ?? db.Tagesberechtigungen.Add(new Tagesberechtigung { MitarbeiterId = mitarbeiterId, Datum = datum }).Entity;
        var neue = arten.Where(a => IstFreigabe(a) && !berechtigung.Hat(a)).Distinct().ToList();
        if (neue.Count == 0)
        {
            return Ergebnis.Fehler("Bitte wähle aus, was freigegeben werden soll.");
        }

        foreach (var art in neue)
        {
            berechtigung.Setzen(art, true);
            await AnlegenAsync(person, art, datum, datum, bemerkung);
        }

        await benachrichtigungen.SpeichernAsync();
        return Ergebnis.Ok("Dein Antrag ist gestellt. Die Zeit zählt ab sofort, bei einer Ablehnung wird sie wieder abgezogen.");
    }

    /// <summary>Alle Freigabeanträge eines Zeitraums, der neueste zuerst.</summary>
    public Task<List<Antrag>> FreigabenAsync(int mitarbeiterId, DateOnly von, DateOnly bis) =>
        db.Antraege.AsNoTracking()
            .Where(a => a.AntragstellerId == mitarbeiterId && a.Von >= von && a.Von <= bis
                && (a.Art == AntragsArt.ArbeitUeber10Stunden || a.Art == AntragsArt.ArbeitVorRahmen || a.Art == AntragsArt.ArbeitNachRahmen))
            .OrderByDescending(a => a.Id)
            .ToListAsync();

    /// <summary>Anträge auf Übertragung sind nur Anfang des Jahres möglich.</summary>
    public bool UebertragMoeglich =>
        uhr.Heute >= UrlaubOptions.Datum(uhr.Heute.Year, _optionen.Urlaub.UebertragAntragVon)
        && uhr.Heute <= UrlaubOptions.Datum(uhr.Heute.Year, _optionen.Urlaub.UebertragAntragBis);

    public Task<bool> UebertragBeantragtAsync(int mitarbeiterId)
    {
        var jahresbeginn = new DateOnly(uhr.Heute.Year, 1, 1);
        return db.Antraege.AnyAsync(a => a.AntragstellerId == mitarbeiterId && a.Art == AntragsArt.UrlaubsUebertrag && a.Von == jahresbeginn
            && (a.Status == AntragsStatus.Offen || a.Status == AntragsStatus.Genehmigt));
    }

    /// <summary>Resturlaub über den 31. März hinaus. Braucht zwei Genehmigungen: Führungskraft und Bereichsleitung.</summary>
    public async Task<Ergebnis> UebertragBeantragenAsync(int mitarbeiterId, string? bemerkung)
    {
        var jahr = uhr.Heute.Year;
        if (!UebertragMoeglich)
        {
            return Ergebnis.Fehler($"Die Übertragung kannst du nur vom {Zeitformat.Datum(UrlaubOptions.Datum(jahr, _optionen.Urlaub.UebertragAntragVon))} "
                + $"bis {Zeitformat.Datum(UrlaubOptions.Datum(jahr, _optionen.Urlaub.UebertragAntragBis))} beantragen. Schreib sonst bitte an {_optionen.Support.PersonalabteilungEmail}.");
        }

        if (await UebertragBeantragtAsync(mitarbeiterId))
        {
            return Ergebnis.Fehler("Die Übertragung hast du für dieses Jahr schon beantragt.");
        }

        var person = await db.Mitarbeiter.SingleAsync(m => m.Id == mitarbeiterId);
        await AnlegenAsync(person, AntragsArt.UrlaubsUebertrag, new DateOnly(jahr, 1, 1),
            UrlaubOptions.Datum(jahr, _optionen.Urlaub.VerlaengerterVerfall), bemerkung, stufen: 2);
        await benachrichtigungen.SpeichernAsync();
        return Ergebnis.Ok("Dein Antrag ist gestellt. Erst entscheidet deine Führungskraft, danach die Bereichsleitung.");
    }

    public async Task<Ergebnis> ZurueckziehenAsync(int mitarbeiterId, int antragId)
    {
        var antrag = await db.Antraege.Include(a => a.Abwesenheit!.Art).Include(a => a.Antragsteller)
            .SingleOrDefaultAsync(a => a.Id == antragId && a.AntragstellerId == mitarbeiterId);
        if (antrag is not { Status: AntragsStatus.Offen })
        {
            return Ergebnis.Fehler("Dieser Antrag ist schon entschieden.");
        }

        if (antrag is { Art: AntragsArt.Abwesenheit, Abwesenheit: not null })
        {
            antrag.Abwesenheit.Status = AbwesenheitsStatus.Zurueckgezogen;
        }

        if (IstFreigabe(antrag.Art))
        {
            await FreigabeEntziehenAsync(antrag);
        }

        await ZurueckziehenAsync(antrag);
        await benachrichtigungen.SpeichernAsync();
        return Ergebnis.Ok("Dein Antrag ist zurückgezogen.");
    }

    // ---------- Entscheiden ----------

    public async Task<Ergebnis> EntscheidenAsync(int benutzerId, Rolle rolle, int antragId, bool genehmigen, string? bemerkung)
    {
        bemerkung = bemerkung.Bereinigt();
        var antrag = await db.Antraege.Include(a => a.Abwesenheit!.Art).Include(a => a.Antragsteller!.Vorgesetzter)
            .SingleOrDefaultAsync(a => a.Id == antragId);
        if (antrag is null || !DarfEntscheiden(antrag, benutzerId, rolle))
        {
            return Ergebnis.Fehler("Für diesen Antrag bist du nicht zuständig.");
        }

        if (antrag.Status != AntragsStatus.Offen)
        {
            return Ergebnis.Fehler("Dieser Antrag ist schon entschieden.");
        }

        if (!genehmigen && bemerkung is null)
        {
            return Ergebnis.Fehler("Bitte begründe die Ablehnung im Feld „Bemerkung“.");
        }

        var antragsteller = antrag.Antragsteller!;
        var entscheider = await db.Mitarbeiter.SingleAsync(m => m.Id == benutzerId);
        antrag.Entscheidungsbemerkung = bemerkung;

        if (genehmigen && antrag.Stufe < antrag.Stufen)
        {
            // Wer nur vertritt, steht nicht in der Linie. Dann zählt die eigentliche Führungskraft.
            var vertritt = antragsteller.AbweichenderGenehmigerId == benutzerId;
            antrag.Stufe++;
            antrag.GenehmigerId = await AnwesendeFuehrungskraftAsync(
                vertritt ? antragsteller.Vorgesetzter?.VorgesetzterId : entscheider.VorgesetzterId, [antragsteller.Id, benutzerId]);
            await GenehmigerInformierenAsync(antrag);
            var naechster = await NameAsync(antrag.GenehmigerId);
            await MeldenAsync(antrag, entscheider, $"{entscheider.VollerName} hat genehmigt. Jetzt entscheidet {naechster}.",
                new Mailinhalt("Die erste Genehmigung ist da", $"{entscheider.VollerName} hat deinen Antrag genehmigt. Als Nächstes entscheidet {naechster}. Danach bekommst du wieder eine Mail.")
                {
                    Betreff = $"Erste Genehmigung: {Beschreibung(antrag)}",
                    Status = "Schritt 1 von 2"
                });
            await benachrichtigungen.SpeichernAsync();
            return Ergebnis.Ok($"Genehmigt. Als Nächstes entscheidet {naechster}.");
        }

        switch (antrag.Art)
        {
            case AntragsArt.Abwesenheit:
                antrag.Abwesenheit!.Status = genehmigen ? AbwesenheitsStatus.Genehmigt : AbwesenheitsStatus.Abgelehnt;
                break;
            case AntragsArt.AbwesenheitLoeschen when genehmigen:
                Herausnehmen(antrag.Abwesenheit!, antrag.Von, antrag.Bis);
                break;
            case var art when IstFreigabe(art) && !genehmigen:
                await FreigabeEntziehenAsync(antrag);
                break;
        }

        antrag.Status = genehmigen ? AntragsStatus.Genehmigt : AntragsStatus.Abgelehnt;
        antrag.EntschiedenVonId = benutzerId;
        antrag.EntschiedenAm = uhr.Jetzt;

        var status = genehmigen ? "genehmigt" : "abgelehnt";
        await MeldenAsync(antrag, entscheider,
            $"{entscheider.VollerName} hat deinen Antrag „{Beschreibung(antrag)}“ {status}.{(bemerkung is null ? "" : $" Bemerkung: {bemerkung}")}",
            new Mailinhalt(genehmigen ? "Dein Antrag ist genehmigt" : "Dein Antrag wurde abgelehnt",
                $"{entscheider.VollerName} hat deinen Antrag {status}. {Folge(antrag, genehmigen)}")
            {
                Betreff = $"{antrag.Status.Text()}: {Beschreibung(antrag)}",
                Status = antrag.Status.Text(),
                Ton = genehmigen ? Mailton.Gut : Mailton.Schlecht
            });
        await benachrichtigungen.SpeichernAsync();
        return Ergebnis.Ok($"Der Antrag von {antragsteller.VollerName} ist {(genehmigen ? "genehmigt" : "abgelehnt")}.");
    }

    public static bool DarfEntscheiden(Antrag antrag, int benutzerId, Rolle rolle) =>
        antrag.AntragstellerId != benutzerId
        && (antrag.GenehmigerId == benutzerId || (antrag.GenehmigerId is null && rolle >= Rolle.Personal));

    /// <summary>Hängt offene Anträge um, nachdem sich Führungskraft oder Vertretung geändert haben.</summary>
    /// <returns>Anzahl der weitergeleiteten Anträge.</returns>
    public async Task<int> GenehmigerAktualisierenAsync(int mitarbeiterId)
    {
        var offene = await db.Antraege.Include(a => a.Abwesenheit!.Art).Include(a => a.Antragsteller)
            .Where(a => a.AntragstellerId == mitarbeiterId && a.Status == AntragsStatus.Offen && a.Stufe == 1)
            .ToListAsync();
        if (offene.Count == 0)
        {
            return 0;
        }

        var genehmigerId = await GenehmigerAsync(offene[0].Antragsteller!);
        offene = offene.Where(a => a.GenehmigerId != genehmigerId).ToList();
        foreach (var antrag in offene)
        {
            antrag.GenehmigerId = genehmigerId;
            await GenehmigerInformierenAsync(antrag);
        }

        await benachrichtigungen.SpeichernAsync();
        return offene.Count;
    }

    // ---------- Abfragen ----------

    public Task<List<Antrag>> EigeneAsync(int mitarbeiterId, AntragsFilter filter, DateOnly ab) =>
        ListeAsync(db.Antraege.Where(a => a.AntragstellerId == mitarbeiterId), filter, ab);

    public Task<List<Antrag>> ZuGenehmigendeAsync(int benutzerId, Rolle rolle, AntragsFilter filter, DateOnly ab) =>
        ListeAsync(db.Antraege.Where(a => a.AntragstellerId != benutzerId
            && (a.GenehmigerId == benutzerId || a.EntschiedenVonId == benutzerId || (a.GenehmigerId == null && rolle >= Rolle.Personal))), filter, ab);

    public Task<int> AnzahlZuGenehmigenAsync(int benutzerId, Rolle rolle) =>
        db.Antraege.CountAsync(a => a.Status == AntragsStatus.Offen && a.AntragstellerId != benutzerId
            && (a.GenehmigerId == benutzerId || (a.GenehmigerId == null && rolle >= Rolle.Personal)));

    private static Task<List<Antrag>> ListeAsync(IQueryable<Antrag> antraege, AntragsFilter filter, DateOnly ab)
    {
        var beginn = ab.ToDateTime(TimeOnly.MinValue);
        return antraege.AsNoTracking()
            .Include(a => a.Antragsteller).Include(a => a.Genehmiger).Include(a => a.EntschiedenVon).Include(a => a.Abwesenheit!.Art)
            // Offene Anträge bleiben immer sichtbar, sonst würden alte einfach vergessen.
            .Where(a => a.Status == AntragsStatus.Offen ? filter != AntragsFilter.Erledigt : filter != AntragsFilter.Offen && a.ErstelltAm >= beginn)
            .OrderByDescending(a => a.ErstelltAm).ThenByDescending(a => a.Id)
            .ToListAsync();
    }

    public static string Titel(Antrag antrag) => antrag.Art switch
    {
        AntragsArt.Abwesenheit => antrag.Abwesenheit!.Art!.Name,
        AntragsArt.AbwesenheitLoeschen => $"{antrag.Abwesenheit!.Art!.Name} löschen",
        _ => antrag.Art.Text()
    };

    public static string Zeitraum(Antrag antrag) =>
        antrag.Art == AntragsArt.UrlaubsUebertrag ? $"bis {Zeitformat.Datum(antrag.Bis)}" : Zeitformat.Zeitraum(antrag.Von, antrag.Bis);

    private static string Beschreibung(Antrag antrag) => $"{Titel(antrag)}, {Zeitraum(antrag)}";

    // ---------- Hilfsmethoden ----------

    private async Task<string?> PruefenAsync(Mitarbeiter person, Abwesenheitsart art, DateOnly von, DateOnly bis)
    {
        if (bis < von)
        {
            return "Das Ende liegt vor dem Beginn.";
        }

        if (bis.DayNumber - von.DayNumber > 366)
        {
            return "Eine Abwesenheit kann höchstens ein Jahr dauern.";
        }

        var vorhandene = await db.Abwesenheiten
            .Where(a => a.MitarbeiterId == person.Id && (a.Status == AbwesenheitsStatus.Beantragt || a.Status == AbwesenheitsStatus.Genehmigt))
            .ToListAsync();
        if (vorhandene.FirstOrDefault(a => a.Von <= bis && a.Bis >= von) is { } andere)
        {
            return $"In diesem Zeitraum gibt es schon eine Abwesenheit ({Zeitformat.Zeitraum(andere.Von, andere.Bis)}).";
        }

        if (art.MaxKalendertage is { } maximal && Zusammenhaengend(vorhandene.Where(a => a.ArtCode == art.Code), von, bis) > maximal)
        {
            return $"„{art.Name}“ geht höchstens {maximal} Kalendertage am Stück. Für mehr brauchst du eine Krankschreibung, wähle dann „Krank mit eAU“.";
        }

        if (!art.ZaehltAlsUrlaub)
        {
            return null;
        }

        return urlaub.UrlaubstageImZeitraum(person, von, bis).Count == 0
            ? "In diesem Zeitraum liegen keine Arbeitstage."
            : await urlaub.PruefenAsync(person.Id, von, bis);
    }

    /// <summary>Nimmt Tage aus einer Abwesenheit heraus. Liegen sie mittendrin, entstehen daraus zwei.</summary>
    private void Herausnehmen(Abwesenheit abwesenheit, DateOnly von, DateOnly bis)
    {
        if (von <= abwesenheit.Von && bis >= abwesenheit.Bis)
        {
            abwesenheit.Status = AbwesenheitsStatus.Storniert;
            return;
        }

        if (von > abwesenheit.Von && bis < abwesenheit.Bis)
        {
            db.Abwesenheiten.Add(new Abwesenheit
            {
                MitarbeiterId = abwesenheit.MitarbeiterId,
                ArtCode = abwesenheit.ArtCode,
                Von = bis.AddDays(1),
                Bis = abwesenheit.Bis,
                Status = abwesenheit.Status,
                Bemerkung = abwesenheit.Bemerkung,
                ErstelltAm = abwesenheit.ErstelltAm
            });
        }

        if (von > abwesenheit.Von)
        {
            abwesenheit.Bis = von.AddDays(-1);
        }
        else
        {
            abwesenheit.Von = bis.AddDays(1);
        }
    }

    /// <summary>Kalendertage einschließlich direkt angrenzender Abwesenheiten.</summary>
    private static int Zusammenhaengend(IEnumerable<Abwesenheit> andere, DateOnly von, DateOnly bis)
    {
        var rest = andere.ToList();
        while (rest.FirstOrDefault(a => a.Bis == von.AddDays(-1) || a.Von == bis.AddDays(1)) is { } nachbar)
        {
            rest.Remove(nachbar);
            von = nachbar.Von < von ? nachbar.Von : von;
            bis = nachbar.Bis > bis ? nachbar.Bis : bis;
        }

        return bis.DayNumber - von.DayNumber + 1;
    }

    private async Task<Antrag> AnlegenAsync(
        Mitarbeiter person, AntragsArt art, DateOnly von, DateOnly bis, string? bemerkung, Abwesenheit? abwesenheit = null, int stufen = 1)
    {
        var antrag = db.Antraege.Add(new Antrag
        {
            Antragsteller = person,
            AntragstellerId = person.Id,
            Art = art,
            Von = von,
            Bis = bis,
            Abwesenheit = abwesenheit,
            Bemerkung = bemerkung.Bereinigt(),
            GenehmigerId = await GenehmigerAsync(person),
            Stufen = stufen,
            ErstelltAm = uhr.Jetzt
        }).Entity;
        await GenehmigerInformierenAsync(antrag);
        return antrag;
    }

    private async Task<int?> GenehmigerAsync(Mitarbeiter person) =>
        person.AbweichenderGenehmigerId is { } vertretung && await db.Mitarbeiter.AnyAsync(m => m.Id == vertretung && m.Aktiv)
            ? vertretung
            : await AnwesendeFuehrungskraftAsync(person.VorgesetzterId, [person.Id]);

    /// <summary>Geht die Linie nach oben, bis jemand da ist.</summary>
    private async Task<int?> AnwesendeFuehrungskraftAsync(int? kandidatId, HashSet<int> ausgeschlossen)
    {
        var heute = uhr.Heute;
        while (kandidatId is { } id)
        {
            var kandidat = await db.Mitarbeiter.AsNoTracking().SingleAsync(m => m.Id == id);
            var abwesend = await db.Abwesenheiten.AnyAsync(a =>
                a.MitarbeiterId == id && a.Status == AbwesenheitsStatus.Genehmigt && a.Von <= heute && a.Bis >= heute);
            if (ausgeschlossen.Add(id) && kandidat.Aktiv && !abwesend)
            {
                return id;
            }

            kandidatId = kandidat.VorgesetzterId is { } naechster && ausgeschlossen.Contains(naechster) ? null : kandidat.VorgesetzterId;
        }

        return null;
    }

    private Task GenehmigerInformierenAsync(Antrag antrag)
    {
        var person = antrag.Antragsteller!;
        var zusatz = antrag.Stufe > 1 ? " Die erste Genehmigung liegt schon vor."
            : IstFreigabe(antrag.Art) ? " Die Zeit zählt schon jetzt. Lehnst du ab, wird sie wieder abgezogen."
            : "";
        return ZustaendigeInformierenAsync(antrag, $"{person.VollerName} beantragt „{Beschreibung(antrag)}“.", "Antrag entscheiden",
            Einzelheiten(antrag, new Mailinhalt($"Neuer Antrag von {person.VollerName}", $"{person.Vorname} hat einen Antrag gestellt und wartet auf deine Entscheidung.{zusatz}")
            {
                Betreff = $"{person.VollerName} beantragt: {Beschreibung(antrag)}",
                Status = "Wartet auf dich",
                Ton = Mailton.Offen,
                Zitat = antrag.Bemerkung is { } bemerkung ? (person.VollerName, bemerkung) : null
            }));
    }

    private Task ZurueckziehenAsync(Antrag antrag)
    {
        antrag.Status = AntragsStatus.Zurueckgezogen;
        antrag.EntschiedenAm = uhr.Jetzt;
        var person = antrag.Antragsteller!;
        return ZustaendigeInformierenAsync(antrag, $"{person.VollerName} hat den Antrag „{Beschreibung(antrag)}“ zurückgezogen. Du musst nichts mehr tun.", "Alle Anträge ansehen",
            Einzelheiten(antrag, new Mailinhalt("Antrag zurückgezogen", $"{person.VollerName} hat diesen Antrag zurückgezogen. Du musst nichts mehr entscheiden.")
            {
                Betreff = $"Zurückgezogen: {person.VollerName}, {Beschreibung(antrag)}",
                Status = "Erledigt"
            }));
    }

    private async Task ZustaendigeInformierenAsync(Antrag antrag, string kurz, string knopf, Mailinhalt mail)
    {
        IEnumerable<int> zustaendige = antrag.GenehmigerId is { } id ? [id] : await PersonalAsync(antrag.AntragstellerId);
        foreach (var zustaendiger in zustaendige)
        {
            await benachrichtigungen.MeldenAsync(zustaendiger, kurz, LinkZuGenehmigen, knopf, mail);
        }
    }

    /// <summary>Administratoren springen nur ein, solange es niemanden mit der Rolle Personalabteilung gibt.</summary>
    private async Task<IEnumerable<int>> PersonalAsync(int ausserId)
    {
        var alle = await db.Mitarbeiter.Where(m => m.Aktiv && m.Rolle >= Rolle.Personal && m.Id != ausserId)
            .Select(m => new { m.Id, m.Rolle }).ToListAsync();
        var rolle = alle.Select(m => m.Rolle).DefaultIfEmpty().Min();
        return alle.Where(m => m.Rolle == rolle).Select(m => m.Id);
    }

    private Task MeldenAsync(Antrag antrag, Mitarbeiter entscheider, string kurz, Mailinhalt mail) =>
        benachrichtigungen.MeldenAsync(antrag.AntragstellerId, kurz, LinkEigene, "Meine Anträge ansehen", Einzelheiten(antrag, mail) with
        {
            Zitat = antrag.Entscheidungsbemerkung is { } bemerkung ? (entscheider.VollerName, bemerkung) : null
        });

    private Mailinhalt Einzelheiten(Antrag antrag, Mailinhalt mail) => mail with
    {
        Rubrik = "Antrag",
        Zeitraum = antrag.Art == AntragsArt.UrlaubsUebertrag ? null
            : (antrag.Von, antrag.Bis, IstFreigabe(antrag.Art) ? null : Arbeitstage(antrag.Antragsteller!, antrag.Von, antrag.Bis)),
        Angaben = antrag.Art == AntragsArt.UrlaubsUebertrag
            ? [("Beantragt", Titel(antrag)), ("Gilt", Zeitraum(antrag))]
            : [("Beantragt", Titel(antrag))]
    };

    /// <summary>Was die Entscheidung bedeutet und ob noch etwas zu tun ist.</summary>
    private string Folge(Antrag antrag, bool genehmigt) => (antrag.Art, genehmigt) switch
    {
        (AntragsArt.Abwesenheit, true) when antrag.Abwesenheit!.Art!.NachweisErforderlich => "Denk bitte noch an den Nachweis für die Personalabteilung.",
        (AntragsArt.Abwesenheit, true) when antrag.Abwesenheit!.Art!.ZaehltAlsUrlaub => "Wir wünschen dir eine schöne Zeit!",
        (AntragsArt.Abwesenheit, true) => "Alles ist eingetragen, du musst nichts weiter tun.",
        (AntragsArt.Abwesenheit, false) => "Passen auch andere Tage, stell einfach einen neuen Antrag.",
        (AntragsArt.AbwesenheitLoeschen, true) => "Die Tage zählen wieder ganz normal.",
        (AntragsArt.AbwesenheitLoeschen, false) => "Deine Abwesenheit bleibt also eingetragen.",
        (AntragsArt.UrlaubsUebertrag, true) => $"Deinen Resturlaub kannst du jetzt noch bis zum {Zeitformat.Datum(antrag.Bis)} nehmen.",
        (AntragsArt.UrlaubsUebertrag, false) => $"Dein Resturlaub verfällt damit nach dem {Zeitformat.Datum(UrlaubOptions.Datum(antrag.Von.Year, _optionen.Urlaub.Verfall))}.",
        (_, true) => "Deine Zeit zählt damit vollständig.",
        _ => "Die Zeit wurde deshalb wieder abgezogen."
    };

    private string Arbeitstage(Mitarbeiter person, DateOnly von, DateOnly bis) =>
        urlaub.UrlaubstageImZeitraum(person, von, bis).Count is var tage && tage == 1 ? "1 Arbeitstag" : $"{tage} Arbeitstage";

    /// <summary>Wer einen Antrag dieser Person bekäme; null steht für die Personalabteilung.</summary>
    public async Task<string> GenehmigerNameAsync(Mitarbeiter person) => await NameAsync(await GenehmigerAsync(person));

    private static bool IstFreigabe(AntragsArt art) => Freigaben.Contains(art);

    private Task<Tagesberechtigung?> BerechtigungAsync(int mitarbeiterId, DateOnly datum) =>
        db.Tagesberechtigungen.SingleOrDefaultAsync(t => t.MitarbeiterId == mitarbeiterId && t.Datum == datum);

    private async Task FreigabeEntziehenAsync(Antrag antrag)
    {
        if (await BerechtigungAsync(antrag.AntragstellerId, antrag.Von) is { } berechtigung)
        {
            berechtigung.Setzen(antrag.Art, false);
        }
    }

    private async Task<string> NameAsync(int? genehmigerId) =>
        genehmigerId is null
            ? "die Personalabteilung"
            : await db.Mitarbeiter.Where(m => m.Id == genehmigerId).Select(m => m.Vorname + " " + m.Nachname).SingleAsync();
}
