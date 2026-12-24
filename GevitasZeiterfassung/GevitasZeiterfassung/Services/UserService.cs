using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Services;

public class UserService(ApplicationDbContext db)
{
    public const int MinPasswordLength = 8;

    private const string PasswordStampClaim = "pwd";
    private const string PasswortAendernClaim = "pwd-neu";

    private static readonly PasswordHasher<Mitarbeiter> Hasher = new();
    private static readonly string DummyHash = Hasher.HashPassword(null!, "dummy");

    public async Task<Mitarbeiter?> AuthenticateAsync(string personalnummer, string password)
    {
        var user = await db.Mitarbeiter.FirstOrDefaultAsync(m => m.Personalnummer == personalnummer && m.Aktiv);
        if (user is null)
        {
            // Gleich viel Rechenzeit wie bei vorhandenen Nutzern, damit sich Personalnummern nicht erraten lassen.
            Hasher.VerifyHashedPassword(null!, DummyHash, password);
            return null;
        }

        return CheckPassword(user, password) ? user : null;
    }

    public bool CheckPassword(Mitarbeiter user, string password) =>
        Hasher.VerifyHashedPassword(user, user.PasswortHash, password) != PasswordVerificationResult.Failed;

    public void SetPassword(Mitarbeiter user, string password) => user.PasswortHash = Hasher.HashPassword(user, password);

    /// <summary>Vergibt ein zufälliges Startpasswort, das beim ersten Anmelden geändert werden muss.</summary>
    public string SetInitialPassword(Mitarbeiter user)
    {
        // Ohne leicht verwechselbare Zeichen wie 0/O oder 1/l, weil es oft abgetippt wird.
        var password = RandomNumberGenerator.GetString("abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789", 12);
        SetPassword(user, password);
        user.PasswortAendern = true;
        return password;
    }

    public static ClaimsPrincipal CreatePrincipal(Mitarbeiter user) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.VollerName),
            new Claim(ClaimTypes.Role, user.Rolle.ToString()),
            new Claim(PasswordStampClaim, PasswordStamp(user)),
            .. user.PasswortAendern ? [new Claim(PasswortAendernClaim, "")] : Array.Empty<Claim>()
        ],
        CookieAuthenticationDefaults.AuthenticationScheme));

    /// <summary>Mit einem Startpasswort angemeldet: Vor allem anderen muss ein eigenes festgelegt werden.</summary>
    public static bool MussPasswortAendern(ClaimsPrincipal principal) => principal.HasClaim(c => c.Type == PasswortAendernClaim);

    /// <summary>
    /// Prüft, ob eine Anmeldung noch gilt. Gelöschte oder gesperrte Nutzer, geänderte Rollen und geänderte Passwörter
    /// wirken dadurch sofort und nicht erst, wenn das Cookie abläuft.
    /// </summary>
    public async Task<bool> IsStillValidAsync(ClaimsPrincipal principal)
    {
        var id = principal.GetUserId();
        var user = await db.Mitarbeiter.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id && m.Aktiv);
        return user is not null
            && principal.GetRolle() == user.Rolle
            && principal.HasClaim(PasswordStampClaim, PasswordStamp(user));
    }

    /// <summary>Früher standen Passwörter nur Base64-kodiert in der Datenbank. Hier werden sie nachträglich gehasht.</summary>
    public async Task UpgradeLegacyPasswordsAsync()
    {
        foreach (var user in await db.Mitarbeiter.ToListAsync())
        {
            var bytes = Convert.FromBase64String(user.PasswortHash);

            // Hashes des PasswordHasher beginnen immer mit dem Versionsbyte 0x01.
            if (bytes.Length > 0 && bytes[0] != 0x01)
            {
                SetPassword(user, Encoding.UTF8.GetString(bytes));
            }
        }

        await db.SaveChangesAsync();
    }

    private static string PasswordStamp(Mitarbeiter user) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user.PasswortHash)))[..16];
}

public static class ClaimsPrincipalExtensions
{
    public static int GetUserId(this ClaimsPrincipal principal) =>
        int.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static Rolle GetRolle(this ClaimsPrincipal principal) =>
        Enum.TryParse<Rolle>(principal.FindFirstValue(ClaimTypes.Role), out var rolle) ? rolle : Rolle.Mitarbeiter;

    public static bool Mindestens(this ClaimsPrincipal principal, Rolle rolle) => principal.GetRolle() >= rolle;
}
