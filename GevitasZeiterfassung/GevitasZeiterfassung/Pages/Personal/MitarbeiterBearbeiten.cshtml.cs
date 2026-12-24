using System.ComponentModel.DataAnnotations;
using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Pages.Personal;

public class MitarbeiterEingabe
{
    [Required(ErrorMessage = "Bitte gib eine Personalnummer ein.")]
    [StringLength(50, ErrorMessage = "Die Personalnummer ist zu lang.")]
    public string Personalnummer { get; set; } = "";

    [Required(ErrorMessage = "Bitte gib einen Vornamen ein.")]
    [StringLength(100, ErrorMessage = "Der Vorname ist zu lang.")]
    public string Vorname { get; set; } = "";

    [Required(ErrorMessage = "Bitte gib einen Nachnamen ein.")]
    [StringLength(100, ErrorMessage = "Der Nachname ist zu lang.")]
    public string Nachname { get; set; } = "";

    [Display(Name = "E-Mail-Adresse")]
    [EmailAddress(ErrorMessage = "Die E-Mail-Adresse ist ungültig.")]
    [StringLength(254, ErrorMessage = "Die E-Mail-Adresse ist zu lang.")]
    public string? Email { get; set; }

    [StringLength(100, ErrorMessage = "Die Abteilung ist zu lang.")]
    public string? Abteilung { get; set; }

    [EnumDataType(typeof(Rolle), ErrorMessage = "Diese Rolle gibt es nicht.")]
    public Rolle Rolle { get; set; }

    [Display(Name = "Führungskraft")]
    public int? VorgesetzterId { get; set; }

    [Display(Name = "Vertretung")]
    public int? AbweichenderGenehmigerId { get; set; }

    [Display(Name = "Sollzeit pro Tag")]
    [Required(ErrorMessage = "Bitte gib die Sollzeit ein.")]
    [RegularExpression(@"\d{1,2}(:[0-5]\d)?", ErrorMessage = "Bitte gib die Sollzeit so ein: 7:30.")]
    public string Sollzeit { get; set; } = "";

    [Display(Name = "Urlaubstage im Jahr")]
    [Range(0, 366, ErrorMessage = "Bitte prüfe die Urlaubstage.")]
    public int Jahresurlaub { get; set; }

    [Display(Name = "Resturlaub zu Beginn")]
    [Range(0, 366, ErrorMessage = "Bitte prüfe den Resturlaub zu Beginn.")]
    public int? ResturlaubZuBeginn { get; set; }

    [Display(Name = "Eintritt")]
    public DateOnly Eintrittsdatum { get; set; }

    [Display(Name = "Zeiterfassung ab")]
    public DateOnly ErfassungAb { get; set; }

    public bool Aktiv { get; set; } = true;
}

public class MitarbeiterBearbeitenModel(
    ApplicationDbContext db, MitarbeiterService mitarbeiter, UserService users, BenachrichtigungsService benachrichtigungen, Uhr uhr,
    IOptions<ZeiterfassungOptions> optionen) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public int? Id { get; set; }

    [BindProperty]
    public MitarbeiterEingabe Eingabe { get; set; } = new();

    public bool IstNeu => Id is null;
    public bool IstSelbst => Id == User.GetUserId();
    public int AnzahlZeiten { get; private set; }
    public IReadOnlyList<Mitarbeiter> Genehmiger { get; private set; } = [];
    public IReadOnlyList<string> Abteilungen { get; private set; } = [];
    public IEnumerable<Rolle> Rollen => Enum.GetValues<Rolle>().Where(r => User.Mindestens(r));

    public async Task<IActionResult> OnGetAsync()
    {
        if (IstNeu)
        {
            Eingabe = new MitarbeiterEingabe
            {
                Sollzeit = Zeitformat.Dauer((int)optionen.Value.SollzeitProTag.TotalMinutes),
                Jahresurlaub = optionen.Value.Urlaub.StandardJahresurlaub,
                Eintrittsdatum = uhr.Heute,
                ErfassungAb = uhr.Heute
            };
        }
        else
        {
            if (await FindenAsync() is not { } person)
            {
                return NotFound();
            }

            Eingabe = new MitarbeiterEingabe
            {
                Personalnummer = person.Personalnummer,
                Vorname = person.Vorname,
                Nachname = person.Nachname,
                Email = person.Email,
                Abteilung = person.Abteilung,
                Rolle = person.Rolle,
                VorgesetzterId = person.VorgesetzterId,
                AbweichenderGenehmigerId = person.AbweichenderGenehmigerId,
                Sollzeit = Zeitformat.Dauer(person.SollMinutenProTag),
                Jahresurlaub = person.Jahresurlaub,
                ResturlaubZuBeginn = person.ResturlaubZuBeginn,
                Eintrittsdatum = person.Eintrittsdatum,
                ErfassungAb = person.ErfassungAb,
                Aktiv = person.Aktiv
            };
        }

        await LadenAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!Zeitformat.TryParseDauer(Eingabe.Sollzeit, out var soll) || soll > 24 * 60)
        {
            ModelState.TryAddModelError("", "Bitte prüfe die Sollzeit.");
        }

        if (ModelState.IsValid)
        {
            var (ergebnis, startpasswort) = await mitarbeiter.SpeichernAsync(new Mitarbeiter
            {
                Id = Id ?? 0,
                Personalnummer = Eingabe.Personalnummer.Trim(),
                Vorname = Eingabe.Vorname.Trim(),
                Nachname = Eingabe.Nachname.Trim(),
                Email = Eingabe.Email.Bereinigt(),
                Abteilung = Eingabe.Abteilung.Bereinigt(),
                Rolle = Eingabe.Rolle,
                VorgesetzterId = Eingabe.VorgesetzterId,
                AbweichenderGenehmigerId = Eingabe.AbweichenderGenehmigerId,
                SollMinutenProTag = soll,
                Jahresurlaub = Eingabe.Jahresurlaub,
                ResturlaubZuBeginn = Eingabe.ResturlaubZuBeginn,
                Eintrittsdatum = Eingabe.Eintrittsdatum,
                ErfassungAb = Eingabe.ErfassungAb,
                Aktiv = Eingabe.Aktiv
            }, User.GetUserId(), User.GetRolle());
            if (ergebnis.Erfolg)
            {
                StartpasswortZeigen(ergebnis.Meldung, startpasswort);
                return RedirectToPage("/Personal/Mitarbeiter");
            }

            ModelState.AddModelError("", ergebnis.Meldung);
        }

        await LadenAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostPasswortZuruecksetzenAsync()
    {
        if (IstSelbst || await FindenAsync() is not { } person)
        {
            return NotFound();
        }

        var passwort = users.SetInitialPassword(person);
        benachrichtigungen.PasswortGeaendert(person, zurueckgesetzt: true);
        await benachrichtigungen.SpeichernAsync();
        StartpasswortZeigen($"{person.VollerName} hat ein neues Passwort.", passwort);
        return RedirectToPage("/Personal/Mitarbeiter");
    }

    public async Task<IActionResult> OnPostEntfernenAsync()
    {
        if (!User.Mindestens(Rolle.Administrator))
        {
            return Forbid();
        }

        if (IstSelbst || await FindenAsync() is not { } person)
        {
            return NotFound();
        }

        await mitarbeiter.EntfernenAsync(person);
        this.Meldung($"{person.VollerName} wurde entfernt.");
        return RedirectToPage("/Personal/Mitarbeiter");
    }

    /// <summary>Administratoren kann nur ein Administrator bearbeiten, sonst käme man über das Passwort an deren Rechte.</summary>
    private async Task<Mitarbeiter?> FindenAsync() =>
        await db.Mitarbeiter.FindAsync(Id) is { } person && User.Mindestens(person.Rolle) ? person : null;

    private void StartpasswortZeigen(string meldung, string? startpasswort)
    {
        this.Meldung(startpasswort is null
            ? meldung
            : $"{meldung} Startpasswort: {startpasswort} – bitte jetzt notieren, es wird nur einmal angezeigt.");
        TempData["Kopieren"] = startpasswort;
    }

    private async Task LadenAsync()
    {
        Genehmiger = await mitarbeiter.MoeglicheGenehmigerAsync(Id);
        Abteilungen = await db.Mitarbeiter.Where(m => m.Abteilung != null).Select(m => m.Abteilung!).Distinct().OrderBy(a => a).ToListAsync();
        AnzahlZeiten = await db.Zeitbuchungen.CountAsync(b => b.MitarbeiterId == Id);
    }
}
