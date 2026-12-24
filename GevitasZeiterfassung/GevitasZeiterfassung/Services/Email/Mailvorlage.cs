using System.Net;
using System.Text;

namespace GevitasZeiterfassung.Services.Email;

/// <summary>
/// Gestaltet Mails wie die Anwendung. Mailprogramme verstehen nur einen Bruchteil von CSS, deshalb Tabellen
/// und Formate direkt am Element.
/// </summary>
public static class Mailvorlage
{
    /// <summary>Unter dieser Kennung hängt das Icon an der Mail. Bilder aus dem Netz blockieren viele Mailprogramme.</summary>
    public const string IconId = "gevitas-icon";

    public static readonly byte[] Icon = IconLaden();

    private const string Schrift = "font-family:Onest,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;";
    private const string Titelschrift = "font-family:Unbounded,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;";
    private const string Tabelle = "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\"";

    public static EmailNachricht Erstellen(string an, Mailinhalt inhalt) =>
        new(an, inhalt.Betreff ?? inhalt.Titel, AlsText(inhalt), AlsHtml(inhalt));

    private static string AlsText(Mailinhalt m)
    {
        var text = new StringBuilder(m.Anrede is null ? "Hallo" : $"Hallo {m.Anrede}").Append(",\n\n").Append(m.Text);
        List<string> angaben = [];
        if (m.Zeitraum is { } z)
        {
            angaben.Add($"Zeitraum: {Zeitformat.Zeitraum(z.Von, z.Bis)}{(z.Zusatz is null ? "" : $" ({z.Zusatz})")}");
        }

        if (m.Zahl is { } zahl)
        {
            angaben.Add($"{zahl.Name}: {zahl.Wert}");
        }

        if (m.Adresse is { } adresse)
        {
            angaben.Add($"{adresse.Name}: {adresse.Url}");
        }

        angaben.AddRange(m.Angaben.Select(a => $"{a.Name}: {a.Wert}"));
        if (angaben.Count > 0)
        {
            text.Append("\n\n").AppendJoin('\n', angaben);
        }

        if (m.Zitat is { } zitat)
        {
            text.Append($"\n\n{zitat.Von}: „{zitat.Text}“");
        }

        if (m.Schritte.Count > 0)
        {
            text.Append("\n\n").AppendJoin('\n', m.Schritte.Select((s, i) => $"{i + 1}. {s}"));
        }

        if (m.Knopf is { } knopf)
        {
            text.Append($"\n\n{knopf.Text}: {knopf.Url}");
        }

        if (m.Hinweis is not null)
        {
            text.Append("\n\n").Append(m.Hinweis);
        }

        return text.Append("\n\nViele Grüße\nDeine Gevitas Zeiterfassung").ToString();
    }

    private static string AlsHtml(Mailinhalt m) => $"""
        <!DOCTYPE html>
        <html lang="de">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <meta name="color-scheme" content="light">
          <title>{H(m.Titel)}</title>
        </head>
        <body style="margin:0;padding:0;background:#eff4f8;">
          <div style="display:none;max-height:0;overflow:hidden;">{H(m.Text)}</div>
          {Tabelle} width="100%" bgcolor="#eff4f8">
            <tr>
              <td align="center" style="padding:28px 12px 36px;">
                {Tabelle} width="100%" style="max-width:560px;">
                  <tr>
                    <td bgcolor="#0168b3" style="padding:28px 32px 30px;border-radius:28px 28px 0 0;background:#0168b3;background:linear-gradient(135deg,#0168b3,#013c6c);">
                      {Tabelle} width="100%">
                        <tr>
                          <td width="62"><img src="cid:{IconId}" width="48" height="48" alt="" style="display:block;border:0;"></td>
                          <td style="{Titelschrift}font-size:16px;line-height:21px;font-weight:700;color:#ffffff;">Gevitas <span style="font-weight:400;color:#cfe5f7;">Zeiterfassung</span></td>
                        </tr>
                      </table>
                      <p style="{Schrift}margin:28px 0 8px;font-size:14px;line-height:24px;font-weight:600;color:#cfe5f7;">{H(m.Rubrik)}{Status(m)}</p>
                      <h1 style="{Titelschrift}margin:0;font-size:25px;line-height:33px;font-weight:700;letter-spacing:-0.5px;color:#ffffff;">{H(m.Titel)}</h1>
                    </td>
                  </tr>
                  <tr>
                    <td bgcolor="#ffffff" style="{Schrift}padding:28px 32px 32px;border-radius:0 0 28px 28px;background:#ffffff;font-size:16px;line-height:25px;color:#10202f;">
                      <p style="margin:0 0 10px;">Hallo{(m.Anrede is null ? "" : " " + H(m.Anrede))},</p>
                      <p style="margin:0;">{H(m.Text)}</p>
                      {Zeitraum(m)}{Zahl(m)}{Angaben(m)}{Zitat(m)}{Schritte(m)}{Knopf(m)}
                      <p style="margin:26px 0 0;">Viele Grüße<br>Deine Gevitas Zeiterfassung</p>
                      {(m.Hinweis is null ? "" : $"""<p style="margin:22px 0 0;padding:16px 0 0;border-top:1px solid #dae4ed;font-size:14px;line-height:21px;color:#52657a;">{H(m.Hinweis)}</p>""")}
                    </td>
                  </tr>
                  <tr>
                    <td align="center" style="{Schrift}padding:20px 32px 0;font-size:13px;line-height:19px;color:#52657a;">Diese Mail kommt automatisch. Antworten darauf liest niemand.</td>
                  </tr>
                </table>
              </td>
            </tr>
          </table>
        </body>
        </html>
        """;

    private static string Status(Mailinhalt m)
    {
        if (m.Status is null)
        {
            return "";
        }

        var (grund, schrift) = m.Ton switch
        {
            Mailton.Gut => ("#5ff0ae", "#053b22"),
            Mailton.Schlecht => ("#ffd9d4", "#8a1a11"),
            Mailton.Offen => ("#ffd66b", "#4a3200"),
            _ => ("#cfe5f7", "#013c6c")
        };
        return $"""&nbsp;&nbsp;<span style="display:inline-block;padding:1px 12px;border-radius:14px;background:{grund};font-size:13px;line-height:22px;font-weight:700;color:{schrift};">{H(m.Status)}</span>""";
    }

    /// <summary>Kalenderblätter für den ersten und den letzten Tag.</summary>
    private static string Zeitraum(Mailinhalt m)
    {
        if (m.Zeitraum is not { } z)
        {
            return "";
        }

        var blaetter = z.Von == z.Bis
            ? $"<td>{Blatt(z.Von)}</td>"
            : $"""<td>{Blatt(z.Von)}</td><td style="{Schrift}padding:0 12px;font-size:22px;color:#52657a;">&rarr;</td><td>{Blatt(z.Bis)}</td>""";
        var zusatz = z.Zusatz is null ? "" : $"""<p style="margin:10px 0 0;font-size:15px;line-height:21px;font-weight:600;color:#014f88;">{H(z.Zusatz)}</p>""";
        return $"""{Tabelle} style="margin:24px 0 0;"><tr>{blaetter}</tr></table>{zusatz}""";
    }

    private static string Blatt(DateOnly tag) => $"""
        {Tabelle} width="104" style="width:104px;border-radius:16px;background:#e2effa;">
          <tr><td align="center" bgcolor="#0168b3" style="{Schrift}padding:4px 4px;border-radius:16px 16px 0 0;font-size:13px;line-height:19px;font-weight:600;color:#ffffff;">{tag.ToString("MMM yyyy", Zeitformat.Deutsch)}</td></tr>
          <tr><td align="center" style="{Titelschrift}padding:8px 4px 0;font-size:32px;line-height:38px;font-weight:700;letter-spacing:-1px;color:#10202f;">{tag.Day}</td></tr>
          <tr><td align="center" style="{Schrift}padding:0 4px 9px;font-size:13px;line-height:19px;color:#52657a;">{tag.ToString("dddd", Zeitformat.Deutsch)}</td></tr>
        </table>
        """;

    private static string Zahl(Mailinhalt m) => m.Zahl is not { } zahl ? "" : $"""
        <p style="margin:24px 0 0;font-size:15px;line-height:21px;color:#52657a;">{H(zahl.Name)}</p>
        <p style="{Titelschrift}margin:2px 0 0;font-size:34px;line-height:42px;font-weight:700;letter-spacing:-1px;color:#014f88;">{H(zahl.Wert)}</p>
        """;

    private static string Angaben(Mailinhalt m)
    {
        var angaben = m.Angaben.Select(a => (a.Name, Wert: H(a.Wert))).ToList();
        if (m.Adresse is { } adresse)
        {
            angaben.Insert(0, (adresse.Name, $"""<a href="{H(adresse.Url)}" style="color:#0168b3;word-break:break-all;">{H(adresse.Url)}</a>"""));
        }

        if (angaben.Count == 0)
        {
            return "";
        }

        // Beschriftung über dem Wert, damit auch lange Texte auf dem Handy Platz haben.
        var zeilen = angaben.Select((a, i) => $"""
            <tr><td style="{Schrift}padding:12px 18px;{(i == 0 ? "" : "border-top:1px solid #dae4ed;")}font-size:16px;line-height:23px;font-weight:600;color:#10202f;"><span style="font-size:13px;line-height:18px;font-weight:400;color:#52657a;">{H(a.Name)}</span><br>{a.Wert}</td></tr>
            """);
        return $"""{Tabelle} width="100%" style="margin:24px 0 0;border-radius:16px;background:#f3f7fa;">{string.Concat(zeilen)}</table>""";
    }

    private static string Zitat(Mailinhalt m) => m.Zitat is not { } zitat ? "" : $"""
        {Tabelle} width="100%" style="margin:22px 0 0;"><tr><td style="{Schrift}padding:2px 0 2px 16px;border-left:4px solid #5ff0ae;font-size:16px;line-height:24px;color:#10202f;">„{H(zitat.Text).Replace("\n", "<br>")}“<br><span style="font-size:14px;line-height:20px;color:#52657a;">{H(zitat.Von)}</span></td></tr></table>
        """;

    private static string Schritte(Mailinhalt m)
    {
        if (m.Schritte.Count == 0)
        {
            return "";
        }

        var zeilen = m.Schritte.Select((s, i) => $"""
            <tr>
              <td valign="top" style="padding:7px 14px 7px 0;"><div style="{Schrift}width:28px;height:28px;border-radius:14px;background:#e2effa;font-size:14px;line-height:28px;font-weight:700;text-align:center;color:#014f88;">{i + 1}</div></td>
              <td style="{Schrift}padding:8px 0;font-size:16px;line-height:25px;color:#10202f;">{H(s)}</td>
            </tr>
            """);
        return $"""{Tabelle} style="margin:18px 0 0;">{string.Concat(zeilen)}</table>""";
    }

    private static string Knopf(Mailinhalt m) => m.Knopf is not { } knopf ? "" : $"""
        {Tabelle} style="margin:28px 0 0;"><tr><td bgcolor="#0168b3" style="border-radius:16px;"><a href="{H(knopf.Url)}" style="{Schrift}display:inline-block;padding:15px 28px;font-size:16px;line-height:20px;font-weight:700;color:#ffffff;text-decoration:none;">{H(knopf.Text)}</a></td></tr></table>
        """;

    private static byte[] IconLaden()
    {
        using var datei = typeof(Mailvorlage).Assembly.GetManifestResourceStream("mail-icon.png")!;
        using var speicher = new MemoryStream();
        datei.CopyTo(speicher);
        return speicher.ToArray();
    }

    private static string H(string text) => WebUtility.HtmlEncode(text);
}
