using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services.Email;
using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Services;

/// <summary>Stammdaten, Rollen und die Frage, wer wessen Daten sehen darf.</summary>
public class MitarbeiterService(ApplicationDbContext db, Uhr uhr, UserService users, BenachrichtigungsService benachrichtigungen, AntragsService antraege)
{
    private static readonly StringComparer Alphabet = StringComparer.Create(Zeitformat.Deutsch, ignoreCase: true);

    public async Task<List<Mitarbeiter>> AktiveAsync() =>
        NachNamen(await db.Mitarbeiter.AsNoTracking().Where(m => m.Aktiv).ToListAsync());

    /// <summary>Nicht in der Datenbank sortieren: SQLite stellt Umlaute ans Ende, also „Böhm“ hinter „Busch“.</summary>
    public static List<Mitarbeiter> NachNamen(IEnumerable<Mitarbeiter> personen) =>
        [.. personen.OrderByDescending(m => m.Aktiv).ThenBy(m => m.Nachname, Alphabet).ThenBy(m => m.Vorname, Alphabet)];

    /// <summary>Alle direkt und indirekt Unterstellten.</summary>
    public async Task<List<Mitarbeiter>> UnterstellteAsync(int fuehrungskraftId)
    {
        var aktive = await AktiveAsync();
        HashSet<int> team = [fuehrungskraftId];
        while (aktive.Count(m => m.VorgesetzterId is { } chef && team.Contains(chef) && team.Add(m.Id)) > 0)
        {
        }

        return aktive.Where(m => team.Contains(m.Id) && m.Id != fuehrungskraftId).ToList();
    }

    /// <summary>Die Personalabteilung sieht alle, Führungskräfte sich und ihr Team, alle anderen nur sich selbst.</summary>
    public async Task<List<Mitarbeiter>> SichtbareAsync(int benutzerId, Rolle rolle)
    {
        if (rolle >= Rolle.Personal)
        {
            return await AktiveAsync();
        }

        var selbst = await db.Mitarbeiter.AsNoTracking().SingleAsync(m => m.Id == benutzerId);
        return rolle >= Rolle.Fuehrungskraft ? [selbst, .. await UnterstellteAsync(benutzerId)] : [selbst];
    }

    /// <summary>Die gewählte Person oder man selbst. Null, wenn die eigene Rolle dafür nicht reicht.</summary>
    /// <param name="mindestens">Rolle, ab der man andere wählen darf. Führungskräfte erreichen auch dann nur ihr Team.</param>
    public async Task<Mitarbeiter?> AuswaehlenAsync(int benutzerId, Rolle rolle, int? gewaehlt, Rolle mindestens)
    {
        if (gewaehlt is { } id && id != benutzerId && rolle < Rolle.Personal)
        {
            return rolle >= mindestens ? (await UnterstellteAsync(benutzerId)).FirstOrDefault(m => m.Id == id) : null;
        }

        return await db.Mitarbeiter.AsNoTracking().SingleOrDefaultAsync(m => m.Id == (gewaehlt ?? benutzerId));
    }

    /// <summary>Wer als Führungskraft oder Vertretung infrage kommt: niemand aus dem eigenen Team, sonst entstünde ein Kreis.</summary>
    public async Task<List<Mitarbeiter>> MoeglicheGenehmigerAsync(int? fuerId)
    {
        var ausgeschlossen = fuerId is { } id ? (await UnterstellteAsync(id)).Select(m => m.Id).Append(id).ToHashSet() : [];
        return (await AktiveAsync()).Where(m => m.Rolle >= Rolle.Fuehrungskraft && !ausgeschlossen.Contains(m.Id)).ToList();
    }

    /// <summary>Legt eine Person an oder ändert sie. Beim Anlegen steht das Startpasswort im Ergebnis.</summary>
    public async Task<(Ergebnis Ergebnis, string? Startpasswort)> SpeichernAsync(Mitarbeiter eingabe, int benutzerId, Rolle benutzerRolle)
    {
        var bisher = eingabe.Id == 0 ? null : await db.Mitarbeiter.SingleOrDefaultAsync(m => m.Id == eingabe.Id);
        if (await PruefenAsync(eingabe, bisher, benutzerId, benutzerRolle) is { } fehler)
        {
            return (Ergebnis.Fehler(fehler), null);
        }

        var alteFuehrungskraft = bisher?.VorgesetzterId;
        var alteVertretung = bisher?.AbweichenderGenehmigerId;
        var person = bisher ?? db.Mitarbeiter.Add(new Mitarbeiter { Personalnummer = "", Vorname = "", Nachname = "" }).Entity;
        person.Personalnummer = eingabe.Personalnummer;
        person.Vorname = eingabe.Vorname;
        person.Nachname = eingabe.Nachname;
        person.Email = eingabe.Email;
        person.Abteilung = eingabe.Abteilung;
        person.Rolle = eingabe.Rolle;
        person.VorgesetzterId = eingabe.VorgesetzterId;
        person.AbweichenderGenehmigerId = eingabe.AbweichenderGenehmigerId;
        person.SollMinutenProTag = eingabe.SollMinutenProTag;
        person.Jahresurlaub = eingabe.Jahresurlaub;
        person.ResturlaubZuBeginn = eingabe.ResturlaubZuBeginn;
        person.Eintrittsdatum = eingabe.Eintrittsdatum;
        person.ErfassungAb = eingabe.ErfassungAb;
        person.Aktiv = eingabe.Aktiv;

        var startpasswort = bisher is null ? users.SetInitialPassword(person) : null;
        await db.SaveChangesAsync();

        var perMail = startpasswort is not null && benachrichtigungen.KontoAngelegt(person, startpasswort);

        if (person.VorgesetzterId is { } neueFuehrungskraft && neueFuehrungskraft != alteFuehrungskraft)
        {
            var name = await db.Mitarbeiter.Where(m => m.Id == neueFuehrungskraft).Select(m => m.Vorname + " " + m.Nachname).SingleAsync();
            await benachrichtigungen.MeldenAsync(neueFuehrungskraft, $"{person.VollerName} gehört jetzt zu deinem Team. Du entscheidest künftig über die Anträge.",
                "/Gruppenkalender", "Teamkalender öffnen",
                new Mailinhalt("Neu in deinem Team", $"dein Team wächst: {person.VollerName} gehört jetzt dazu. Ab sofort landen alle Anträge von {person.Vorname} bei dir.")
                {
                    Betreff = $"Neu in deinem Team: {person.VollerName}",
                    Rubrik = "Team"
                });
            if (bisher is not null)
            {
                await benachrichtigungen.MeldenAsync(person.Id, $"Deine Führungskraft ist jetzt {name}.", "/MeineDaten", "Meine Daten ansehen",
                    new Mailinhalt("Du hast eine neue Führungskraft", $"ab sofort ist {name} für dich zuständig und entscheidet über deine Anträge.")
                    {
                        Betreff = $"Deine neue Führungskraft: {name}",
                        Rubrik = "Team"
                    });
            }
        }

        if (person.AbweichenderGenehmigerId is { } neueVertretung && neueVertretung != alteVertretung)
        {
            await benachrichtigungen.MeldenAsync(neueVertretung, $"Ab sofort entscheidest du über die Anträge von {person.VollerName}.",
                "/Antraege/Genehmigen", "Anträge ansehen",
                new Mailinhalt("Du springst als Vertretung ein", $"ab sofort entscheidest du über die Anträge von {person.VollerName}. Sobald etwas ansteht, bekommst du eine Mail.")
                {
                    Betreff = $"Du vertrittst: Anträge von {person.VollerName}",
                    Rubrik = "Team"
                });
        }

        await benachrichtigungen.SpeichernAsync();
        var weitergeleitet = await antraege.GenehmigerAktualisierenAsync(person.Id);
        return (Ergebnis.Ok(bisher is null
            ? $"{person.VollerName} ist angelegt.{(perMail ? $" Die Zugangsdaten gehen per E-Mail an {person.Email}." : "")}"
            : $"{person.VollerName} ist gespeichert.{(weitergeleitet == 0 ? "" : " Offene Anträge wurden weitergeleitet.")}"), startpasswort);
    }

    /// <summary>Löscht eine Person mit allen Zeiten. Was auf sie verweist, geht danach an die Personalabteilung.</summary>
    public async Task EntfernenAsync(Mitarbeiter person)
    {
        foreach (var m in await db.Mitarbeiter.Where(m => m.VorgesetzterId == person.Id || m.AbweichenderGenehmigerId == person.Id).ToListAsync())
        {
            m.VorgesetzterId = m.VorgesetzterId == person.Id ? person.VorgesetzterId : m.VorgesetzterId;
            m.AbweichenderGenehmigerId = m.AbweichenderGenehmigerId == person.Id ? null : m.AbweichenderGenehmigerId;
        }

        foreach (var a in await db.Antraege.Where(a => a.AntragstellerId == person.Id || a.GenehmigerId == person.Id || a.EntschiedenVonId == person.Id).ToListAsync())
        {
            if (a.AntragstellerId == person.Id)
            {
                db.Antraege.Remove(a);
                continue;
            }

            a.GenehmigerId = a.GenehmigerId == person.Id ? null : a.GenehmigerId;
            a.EntschiedenVonId = a.EntschiedenVonId == person.Id ? null : a.EntschiedenVonId;
        }

        db.Mitarbeiter.Remove(person);
        await db.SaveChangesAsync();
    }

    private async Task<string?> PruefenAsync(Mitarbeiter e, Mitarbeiter? bisher, int benutzerId, Rolle benutzerRolle)
    {
        if (e.Id != 0 && bisher is null)
        {
            return "Diese Person gibt es nicht mehr.";
        }

        if (benutzerRolle < Rolle.Administrator && (e.Rolle == Rolle.Administrator || bisher?.Rolle == Rolle.Administrator))
        {
            return "Administratoren können nur von Administratoren verwaltet werden.";
        }

        if (e.Id == benutzerId && (e.Rolle != bisher!.Rolle || !e.Aktiv))
        {
            return "Deine eigene Rolle kannst du nicht ändern, und du kannst dich nicht selbst sperren.";
        }

        if (await db.Mitarbeiter.AnyAsync(m => m.Id != e.Id && m.Personalnummer == e.Personalnummer))
        {
            return "Diese Personalnummer ist schon vergeben.";
        }

        if (e.Aktiv && await users.EmailVergebenAsync(e.Email, e.Id))
        {
            return "Diese E-Mail-Adresse gehört schon jemand anderem. Sie muss eindeutig sein, weil man sich damit anmelden kann.";
        }

        if (e.Eintrittsdatum.Year < 1950 || e.Eintrittsdatum > uhr.Heute.AddYears(2) || e.ErfassungAb.Year < 2000 || e.ErfassungAb > uhr.Heute.AddYears(2))
        {
            return "Bitte prüfe das Eintrittsdatum und den Beginn der Zeiterfassung.";
        }

        var moegliche = (await MoeglicheGenehmigerAsync(e.Id == 0 ? null : e.Id)).Select(m => m.Id).ToHashSet();
        if ((e.VorgesetzterId is { } fk && !moegliche.Contains(fk)) || (e.AbweichenderGenehmigerId is { } vertretung && !moegliche.Contains(vertretung)))
        {
            return "Führungskraft und Vertretung brauchen mindestens die Rolle Führungskraft und dürfen nicht selbst zum Team der Person gehören.";
        }

        if (bisher is null || (e.Rolle >= Rolle.Fuehrungskraft && e.Aktiv))
        {
            return null;
        }

        // Ohne Führungsrolle oder ohne Zugang blieben Team und Anträge verwaist.
        var zugeordnet = await db.Mitarbeiter.CountAsync(m => m.Aktiv && m.Id != e.Id && (m.VorgesetzterId == e.Id || m.AbweichenderGenehmigerId == e.Id));
        var offen = await db.Antraege.CountAsync(a => a.Status == AntragsStatus.Offen && a.GenehmigerId == e.Id);
        return zugeordnet > 0 ? $"{bisher.VollerName} ist noch für {zugeordnet} {(zugeordnet == 1 ? "Person" : "Personen")} zuständig. Weise dort zuerst jemand anderen zu."
            : offen > 0 ? $"{bisher.VollerName} muss noch über offene Anträge entscheiden ({offen})."
            : null;
    }
}
