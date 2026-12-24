using GevitasZeiterfassung.Services.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace GevitasZeiterfassung.Tests;

public class ErinnerungTests : AppTests
{
    [Fact]
    public async Task Erinnerung_kommt_genau_einmal_und_nur_wenn_gewuenscht()
    {
        var mit = await App.AddUserAsync("mit", email: "mit@example.com");
        var ohne = await App.AddUserAsync("ohne", email: "ohne@example.com");
        await App.WithDbAsync(db => db.Mitarbeiter.Where(m => m.Id == ohne).ExecuteUpdateAsync(s => s.SetProperty(m => m.ErinnerungAktiv, false)));
        await AddZeitAsync(mit, Heute, "08:00", null);
        await AddZeitAsync(ohne, Heute, "08:00", null);
        var service = App.Services.GetServices<IHostedService>().OfType<ErinnerungService>().Single();

        App.Uhr.Utc += TimeSpan.FromHours(9);
        await service.CheckAsync(default);
        App.Uhr.Utc += TimeSpan.FromHours(1);
        await service.CheckAsync(default);
        await service.CheckAsync(default);

        await WaitForMailsAsync(1);
        await Task.Delay(200);
        var mail = Assert.Single(App.Emails.Gesendet);
        Assert.Equal(("mit@example.com", "Hast du das Ausstempeln vergessen?"), (mail.An, mail.Betreff));
        Assert.Contains("15.07.2026, 08:00 Uhr", mail.Text);
    }
}
