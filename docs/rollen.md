# Rollen und Regeln

Jede Person hat genau eine Rolle. Höhere Rollen können alles, was die niedrigeren können.
Anmelden geht mit der Personalnummer oder der hinterlegten E-Mail-Adresse. Jede Adresse darf es deshalb nur einmal geben.

| Rolle | Darf zusätzlich |
|---|---|
| Mitarbeiter | stempeln, eigene Zeiten 9 Tage rückwirkend korrigieren, Abwesenheiten und Freigaben beantragen, Stunden umbuchen, eigene Berichte ansehen |
| Führungskraft | Anträge des Teams entscheiden, Gruppenkalender (ohne Gründe), Salden, Urlaub und Regelverletzungen des Teams sehen. Einzelne Buchungen sieht sie nicht. |
| Personalabteilung | alle Zeiten, Konten und Abwesenheiten sehen und ohne Zeitgrenze ändern, Mitarbeiter verwalten |
| Administrator | E-Mail-Versand prüfen, weitere Administratoren verwalten |

## Wer entscheidet über einen Antrag?

1. die Vertretung, falls bei der Person eine hinterlegt ist
2. sonst die Führungskraft, bei deren Abwesenheit die nächsthöhere
3. gibt es niemanden, die Personalabteilung

Die Übertragung von Resturlaub über den 31. März hinaus braucht zwei Genehmigungen.

## Regeln anpassen

Alles steht in `appsettings.json` unter `Zeiterfassung`: Rahmenarbeitszeit, Pausen, Obergrenze pro Tag, Ruhezeit, Ampelgrenzen,
Verfall des Resturlaubs, Feiertage und Abwesenheitsarten. Die Seite **Information** zeigt die geltenden Werte an.

## Umstieg mit vorhandenen Daten

- Aus der Gruppe „Admin“ wird die Rolle Administrator, alle anderen werden Mitarbeiter. Führungskräfte und Personalabteilung
  legst du danach unter **Mitarbeiter** fest.
- Die Konten beginnen am Tag des Umstiegs bei 0:00. Mitgebrachte Stunden bucht die Personalabteilung unter **Kontokorrekturen**.
- Wer in diesem Jahr schon Urlaub hatte, braucht einen Wert bei **Resturlaub zu Beginn**, sonst gilt der volle Anspruch.
- Bei SQLite legt die Anwendung vor dem Umstieg selbst eine Sicherung neben der Datenbank ab.
