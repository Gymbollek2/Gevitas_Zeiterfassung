using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using GevitasZeiterfassung.Services.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Services;

public enum TerminalAktion
{
    Kommen,
    Gehen,
    Aendern,
    KrankUntertaegig,
    WegezeitKommen,
    WegezeitGehen
}

/// <summary>Eine Zeile aus den Zeitkorrekturen. Ohne Id wird sie neu angelegt.</summary>
public class BuchungEingabe
{
    public int? Id { get; set; }
    public TimeOnly? Beginn { get; set; }
    public TimeOnly? Ende { get; set; }
    public BuchungsArt Art { get; set; }
    public bool Loeschen { get; set; }
}

/// <summary>Stempeln, Zeitkorrekturen und der Buchungsverlauf dazu.</summary>
public class BuchungsService(ApplicationDbContext db, Uhr uhr, BenachrichtigungsService benachrichtigungen, IOptions<ZeiterfassungOptions> optionen)
{
    // Kürzel aus der Zeitwirtschaft, sie stehen im Buchungsverlauf.
    private const string Kommen = "P10";
    private const string Wechsel = "P11";
    private const string Gehen = "P20";

    private readonly ZeiterfassungOptions _optionen = optionen.Value;

    /// <summary>Die Buchung, mit der jemand gerade eingestempelt ist, auch über Mitternacht hinaus.</summary>
    public async Task<Zeitbuchung?> OffeneBuchungAsync(int mitarbeiterId)
    {
        var jetzt = uhr.Jetzt;
        var gestern = uhr.Heute.AddDays(-1);
        var offene = await db.Zeitbuchungen
            .Where(b => b.MitarbeiterId == mitarbeiterId && b.Ende == null && b.Datum >= gestern)
            .ToListAsync();
        return offene.Where(b => b.Laeuft(jetzt, _optionen.MaximaleSchicht)).MaxBy(b => b.Start);
    }

    public async Task<Ergebnis> TerminalAsync(int mitarbeiterId, TerminalAktion aktion)
    {
        var heute = uhr.Heute;
        var jetzt = TimeOnly.FromDateTime(uhr.Jetzt);
        var uhrzeit = Zeitformat.Uhrzeit(jetzt);
        var offen = await OffeneBuchungAsync(mitarbeiterId);
        var krank = await db.Zeitbuchungen.AnyAsync(b =>
            b.MitarbeiterId == mitarbeiterId && b.Datum == heute && b.Art == BuchungsArt.KrankUntertaegig);

        switch (aktion)
        {
            case TerminalAktion.Kommen when offen is not null:
                return Ergebnis.Fehler($"Du bist bereits seit {Zeitformat.Uhrzeit(offen.Beginn)} Uhr eingestempelt.");

            case TerminalAktion.Kommen or TerminalAktion.WegezeitKommen or TerminalAktion.KrankUntertaegig when krank:
                return Ergebnis.Fehler("Für heute ist schon „Krank untertägig“ gebucht.");

            case TerminalAktion.Gehen or TerminalAktion.Aendern when offen is null:
                return Ergebnis.Fehler("Du bist gerade nicht eingestempelt.");

            case TerminalAktion.WegezeitKommen when offen?.Art == BuchungsArt.Wegezeit:
                return Ergebnis.Fehler($"Deine Wegezeit läuft schon seit {Zeitformat.Uhrzeit(offen.Beginn)} Uhr.");

            case TerminalAktion.WegezeitGehen when offen?.Art != BuchungsArt.Wegezeit:
                return Ergebnis.Fehler("Es läuft gerade keine Wegezeit.");

            case TerminalAktion.KrankUntertaegig when offen is null && !await HatGearbeitetAsync(mitarbeiterId, heute):
                return Ergebnis.Fehler("Buche zuerst deinen Arbeitsbeginn. Bist du den ganzen Tag krank, trage bitte eine Abwesenheit ein.");
        }

        if (offen is not null)
        {
            Schliessen(offen, jetzt);
        }

        var (details, meldung) = aktion switch
        {
            TerminalAktion.Kommen => ($"{Kommen}, Kommen", "Du bist eingestempelt. Guten Start!"),
            TerminalAktion.Gehen => ($"{Gehen}, Gehen{ArtZusatz(offen!.Art)}", $"Du bist seit {uhrzeit} Uhr ausgestempelt."),
            TerminalAktion.Aendern => ($"{Wechsel}, Wechselbuchung", $"Ab {uhrzeit} Uhr läuft eine neue Buchung."),
            TerminalAktion.KrankUntertaegig => ($"{Gehen}, Krank untertägig", "Der Tag wird bis zu deiner Sollzeit aufgefüllt. Gute Besserung!"),
            TerminalAktion.WegezeitKommen => ($"{(offen is null ? Kommen : Wechsel)}, Kommen, Wegezeit", $"Ab {uhrzeit} Uhr läuft deine Wegezeit."),
            _ => ($"{Gehen}, Gehen, Wegezeit", $"Deine Wegezeit endet um {uhrzeit} Uhr.")
        };

        BuchungsArt? neu = aktion switch
        {
            TerminalAktion.Kommen or TerminalAktion.Aendern => BuchungsArt.Arbeit,
            TerminalAktion.WegezeitKommen => BuchungsArt.Wegezeit,
            TerminalAktion.KrankUntertaegig => BuchungsArt.KrankUntertaegig,
            _ => null
        };
        if (neu is { } art)
        {
            db.Zeitbuchungen.Add(new Zeitbuchung { MitarbeiterId = mitarbeiterId, Datum = heute, Beginn = jetzt, Art = art, GeaendertAm = uhr.Jetzt });
        }

        // Endet eine Nachtschicht, gehört der Eintrag in den Verlauf des Tages, an dem sie begonnen hat.
        await ProtokollierenAsync(mitarbeiterId, neu is null ? offen!.Datum : heute, [$"Hinzugefügt: {uhrzeit}, {details}"], null, mitarbeiterId);
        await db.SaveChangesAsync();
        return Ergebnis.Ok(meldung);
    }

    public int MaxRueckwirkendeTage => _optionen.MaxRueckwirkendeTage;

    /// <summary>Darf dieser Tag bearbeitet werden? Nur die Personalabteilung darf beliebig weit zurück.</summary>
    public bool IstBearbeitbar(DateOnly datum, bool ohneZeitgrenze) =>
        datum <= uhr.Heute && (ohneZeitgrenze || datum >= uhr.Heute.AddDays(-_optionen.MaxRueckwirkendeTage));

    /// <summary>Übernimmt alle geänderten, neuen und gelöschten Zeilen eines Tages auf einmal.</summary>
    public async Task<Ergebnis> SpeichernAsync(
        int mitarbeiterId, DateOnly datum, IReadOnlyList<BuchungEingabe> zeilen, string? bemerkung, int ausfuehrenderId, bool ohneZeitgrenze)
    {
        var ergebnis = await UebernehmenAsync(mitarbeiterId, datum, zeilen, bemerkung, ausfuehrenderId, ohneZeitgrenze);
        if (!ergebnis.Erfolg)
        {
            // Halb übernommene Zeilen dürfen nicht beim nächsten Speichern mit in die Datenbank geraten.
            db.ChangeTracker.Clear();
        }

        return ergebnis;
    }

    /// <summary>Ändert nur den Beginn oder nur das Ende einer Buchung. Es gelten dieselben Regeln wie beim Speichern eines ganzen Tages.</summary>
    public async Task<Ergebnis> UhrzeitAendernAsync(int mitarbeiterId, int buchungId, bool ende, TimeOnly? zeit, int ausfuehrenderId, bool ohneZeitgrenze)
    {
        var buchung = await db.Zeitbuchungen.AsNoTracking().SingleOrDefaultAsync(b => b.Id == buchungId && b.MitarbeiterId == mitarbeiterId);
        return buchung is null
            ? Ergebnis.Fehler("Diese Buchung gibt es nicht mehr. Bitte lade die Seite neu.")
            : await SpeichernAsync(mitarbeiterId, buchung.Datum,
                [new BuchungEingabe { Id = buchung.Id, Beginn = ende ? buchung.Beginn : zeit, Ende = ende ? zeit : buchung.Ende, Art = buchung.Art }],
                null, ausfuehrenderId, ohneZeitgrenze);
    }

    private async Task<Ergebnis> UebernehmenAsync(
        int mitarbeiterId, DateOnly datum, IReadOnlyList<BuchungEingabe> zeilen, string? bemerkung, int ausfuehrenderId, bool ohneZeitgrenze)
    {
        if (datum > uhr.Heute)
        {
            return Ergebnis.Fehler("Buchungen in der Zukunft sind nicht möglich.");
        }

        if (!IstBearbeitbar(datum, ohneZeitgrenze))
        {
            return Ergebnis.Fehler($"Du kannst Zeiten höchstens {_optionen.MaxRueckwirkendeTage} Tage rückwirkend ändern. Wende dich für ältere Tage bitte an die Personalabteilung.");
        }

        // Die Nachbartage gehören dazu, weil Nachtschichten in sie hineinreichen.
        var (gestern, morgen) = (datum.AddDays(-1), datum.AddDays(1));
        var umgebung = await db.Zeitbuchungen
            .Where(b => b.MitarbeiterId == mitarbeiterId && b.Datum >= gestern && b.Datum <= morgen)
            .ToListAsync();
        var tag = umgebung.Where(b => b.Datum == datum).ToList();
        var verlauf = new List<string>();

        foreach (var zeile in zeilen)
        {
            var buchung = tag.FirstOrDefault(b => b.Id == zeile.Id && zeile.Id is not null);
            if (zeile.Id is not null && buchung is null)
            {
                return Ergebnis.Fehler("Eine der Buchungen gibt es nicht mehr. Bitte lade die Seite neu.");
            }

            if (zeile.Loeschen)
            {
                if (buchung is not null)
                {
                    db.Zeitbuchungen.Remove(buchung);
                    tag.Remove(buchung);
                    umgebung.Remove(buchung);
                    verlauf.Add($"Gelöscht: {Text(buchung)}");
                }

                continue;
            }

            if (buchung is null && zeile is { Beginn: null, Ende: null })
            {
                continue;
            }

            if (Pruefen(zeile, buchung, datum) is { } fehler)
            {
                return Ergebnis.Fehler(fehler);
            }

            if (buchung is null)
            {
                buchung = new Zeitbuchung { MitarbeiterId = mitarbeiterId, Datum = datum };
                Uebernehmen(buchung, zeile);
                db.Zeitbuchungen.Add(buchung);
                tag.Add(buchung);
                umgebung.Add(buchung);
                verlauf.Add($"Hinzugefügt: {Text(buchung)}");
            }
            else if (buchung.Beginn != zeile.Beginn || buchung.Ende != zeile.Ende || buchung.Art != zeile.Art)
            {
                var vorher = Text(buchung);
                Uebernehmen(buchung, zeile);
                verlauf.Add($"Geändert: {vorher} → {Text(buchung)}");
            }
        }

        if (verlauf.Count == 0)
        {
            return Ergebnis.Ok("Es gab nichts zu ändern.");
        }

        if (Ueberschneidung(tag, umgebung) is { } ueberschneidung)
        {
            return Ergebnis.Fehler(ueberschneidung);
        }

        await ProtokollierenAsync(mitarbeiterId, datum, verlauf, bemerkung, ausfuehrenderId);
        if (mitarbeiterId != ausfuehrenderId)
        {
            await benachrichtigungen.MeldenAsync(mitarbeiterId, $"Die Personalabteilung hat deine Zeiten vom {Zeitformat.Datum(datum)} geändert.",
                $"/Zeitkorrekturen?tag={datum:yyyy-MM-dd}", "Tag ansehen",
                new Mailinhalt("Deine Zeiten wurden geändert", "die Personalabteilung hat an diesem Tag etwas für dich angepasst:")
                {
                    Betreff = $"Deine Zeiten vom {Zeitformat.Datum(datum)} wurden geändert",
                    Rubrik = "Zeiten",
                    Zeitraum = (datum, datum, null),
                    Angaben = [.. verlauf.Select(v => v.Split(": ", 2)).Select(v => (v[0], v[1]))],
                    Zitat = bemerkung.Bereinigt() is { } text ? ("Personalabteilung", text) : null,
                    Hinweis = "Stimmt etwas nicht? Dann melde dich bei deiner Personalabteilung."
                });
        }

        await benachrichtigungen.SpeichernAsync();
        return Ergebnis.Ok($"Die Zeiten vom {Zeitformat.Datum(datum)} sind gespeichert.");
    }

    public async Task<Ergebnis> BemerkungSpeichernAsync(int mitarbeiterId, DateOnly datum, string? text)
    {
        var vorhandene = await db.Tagesbemerkungen.FirstOrDefaultAsync(t => t.MitarbeiterId == mitarbeiterId && t.Datum == datum);
        if (text.Bereinigt() is not { } bereinigt)
        {
            if (vorhandene is not null)
            {
                db.Tagesbemerkungen.Remove(vorhandene);
            }
        }
        else
        {
            vorhandene ??= db.Tagesbemerkungen.Add(new Tagesbemerkung { MitarbeiterId = mitarbeiterId, Datum = datum }).Entity;
            vorhandene.Text = bereinigt;
            vorhandene.GeaendertAm = uhr.Jetzt;
        }

        await db.SaveChangesAsync();
        return Ergebnis.Ok($"Die Bemerkung zum {Zeitformat.Datum(datum)} ist gespeichert.");
    }

    public Task<List<Buchungsprotokoll>> VerlaufAsync(int mitarbeiterId, DateOnly datum) =>
        db.Buchungsprotokolle.AsNoTracking()
            .Where(p => p.MitarbeiterId == mitarbeiterId && p.Datum == datum)
            .OrderBy(p => p.Zeitpunkt).ThenBy(p => p.Id)
            .ToListAsync();

    private string? Pruefen(BuchungEingabe zeile, Zeitbuchung? bisher, DateOnly datum)
    {
        if (zeile.Beginn is not { } beginn)
        {
            return "Bitte trage einen Beginn ein.";
        }

        if (zeile.Art == BuchungsArt.KrankUntertaegig && zeile.Ende is not null)
        {
            return "Lass bei „Krank untertägig“ das Ende frei, es wird automatisch ergänzt.";
        }

        var start = datum.ToDateTime(beginn);
        var ende = zeile.Ende is { } e ? datum.ToDateTime(e).AddDays(e < beginn ? 1 : 0) : (DateTime?)null;
        if (start > uhr.Jetzt || ende > uhr.Jetzt)
        {
            return "Buchungen in der Zukunft sind nicht möglich. Das Arbeitsende kannst du erst nach Feierabend eintragen.";
        }

        if (ende == start)
        {
            return "Beginn und Ende sind gleich.";
        }

        if (ende - start > _optionen.MaximaleSchicht)
        {
            return "Das Ende muss nach dem Beginn liegen.";
        }

        // Eine schon vorher offene Buchung darf offen bleiben, solange nur andere Zeilen des Tages geändert werden.
        var bleibtOffen = bisher is { Ende: null } && bisher.Beginn == beginn && bisher.Art == zeile.Art;
        return ende is null && zeile.Art != BuchungsArt.KrankUntertaegig && datum != uhr.Heute && !bleibtOffen
            ? "Bitte trage ein Ende ein."
            : null;
    }

    private static string? Ueberschneidung(List<Zeitbuchung> tag, List<Zeitbuchung> umgebung)
    {
        if (tag.Count(b => b.Art == BuchungsArt.KrankUntertaegig) > 1)
        {
            return "„Krank untertägig“ geht nur einmal am Tag.";
        }

        if (tag.Count(b => b.Ende is null && b.Art != BuchungsArt.KrankUntertaegig) > 1)
        {
            return "Es kann nur eine Buchung ohne Ende geben.";
        }

        static DateTime Ende(Zeitbuchung b) => b.Ende is { } ende
            ? b.Datum.ToDateTime(ende).AddDays(b.EndetAmFolgetag ? 1 : 0)
            : b.Datum.AddDays(1).ToDateTime(TimeOnly.MinValue);

        var zeiten = umgebung.Where(b => b.Art != BuchungsArt.KrankUntertaegig).OrderBy(b => b.Start).ToList();
        for (var i = 1; i < zeiten.Count; i++)
        {
            var (erste, zweite) = (zeiten[i - 1], zeiten[i]);
            if (zweite.Start < Ende(erste) && (tag.Contains(erste) || tag.Contains(zweite)))
            {
                return $"Die Buchungen {Text(erste)} und {Text(zweite)} überschneiden sich.";
            }
        }

        return null;
    }

    private void Uebernehmen(Zeitbuchung buchung, BuchungEingabe zeile)
    {
        buchung.Beginn = zeile.Beginn!.Value;
        buchung.Ende = zeile.Ende;
        buchung.Art = zeile.Art;
        buchung.GeaendertAm = uhr.Jetzt;
    }

    private void Schliessen(Zeitbuchung buchung, TimeOnly ende)
    {
        if (buchung.Start == uhr.Jetzt)
        {
            // Kommen und Gehen in derselben Minute
            db.Zeitbuchungen.Remove(buchung);
            return;
        }

        buchung.Ende = ende;
        buchung.GeaendertAm = uhr.Jetzt;
    }

    private Task<bool> HatGearbeitetAsync(int mitarbeiterId, DateOnly datum) =>
        db.Zeitbuchungen.AnyAsync(b => b.MitarbeiterId == mitarbeiterId && b.Datum == datum && b.Art != BuchungsArt.KrankUntertaegig);

    private async Task ProtokollierenAsync(int mitarbeiterId, DateOnly datum, IEnumerable<string> details, string? bemerkung, int ausfuehrenderId)
    {
        var name = await db.Mitarbeiter.Where(m => m.Id == ausfuehrenderId).Select(m => m.Vorname + " " + m.Nachname).SingleAsync();
        db.Buchungsprotokolle.AddRange(details.Select(d => new Buchungsprotokoll
        {
            MitarbeiterId = mitarbeiterId,
            Datum = datum,
            Details = d,
            Bemerkung = bemerkung.Bereinigt(),
            Zeitpunkt = uhr.Jetzt,
            AusgefuehrtVonName = name
        }));
    }

    private static string Text(Zeitbuchung b) =>
        $"{Zeitformat.Uhrzeit(b.Beginn)} – {(b.Ende is null ? "offen" : Zeitformat.Uhrzeit(b.Ende))}{(b.EndetAmFolgetag ? " (+1 Tag)" : "")}{ArtZusatz(b.Art)}";

    private static string ArtZusatz(BuchungsArt art) => art == BuchungsArt.Arbeit ? "" : $", {art.Text()}";
}
