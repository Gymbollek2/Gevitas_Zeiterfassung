// Live-Uhr, laufende Arbeitszeit und Fortschrittsring. Alles rechnet ab Seitenaufruf weiter
// und bleibt dadurch auch nach dem Ruhezustand richtig.
const geladen = Date.now();
const minuten = () => (Date.now() - geladen) / 60000;
const zweistellig = zahl => String(zahl).padStart(2, '0');

// Gewertete Zeit in so vielen Minuten ab jetzt. Die Knickpunkte kommen vom Server, der Pausen und Höchstzeiten kennt.
function gewertet(punkte, nach) {
    const i = punkte.findIndex(([n]) => n > nach);
    if (i < 1) {
        return punkte.at(-1)[1];
    }
    const [[n0, w0], [n1, w1]] = [punkte[i - 1], punkte[i]];
    return Math.floor(w0 + (w1 - w0) * (nach - n0) / (n1 - n0));
}

function tick() {
    document.querySelectorAll('[data-uhr]').forEach(e => {
        const m = Math.floor(+e.dataset.uhr + minuten()) % 1440;
        e.textContent = `${zweistellig(Math.floor(m / 60))}:${zweistellig(m % 60)}`;
    });
    document.querySelectorAll('[data-prognose*=":"]').forEach(e => {
        const m = gewertet(e.dataset.prognose.split(' ').map(p => p.split(':').map(Number)), minuten());
        e.textContent = `${Math.floor(m / 60)}:${zweistellig(m % 60)}`;
        if (+e.dataset.soll > 0) {
            const prozent = Math.min(100, Math.round(m * 100 / +e.dataset.soll));
            document.querySelector('[data-ring]')?.setAttribute('stroke-dasharray', `${prozent} 100`);
        }
    });
}

if (document.querySelector('[data-uhr]')) {
    setInterval(tick, 5000);
}

// Wer den Tab offen lässt und später zurückkommt, soll den aktuellen Stand sehen.
document.addEventListener('visibilitychange', () => {
    if (!document.hidden && minuten() > 5 && document.querySelector('[data-neu-laden]')) {
        location.reload();
    }
});

// Rückfrage vor endgültigen Aktionen und Schutz vor Doppelklicks.
const rueckfrage = document.getElementById('rueckfrage');
let bestaetigt = null;

document.addEventListener('submit', event => {
    const formular = event.target;
    const knopf = event.submitter;
    if (formular.method === 'dialog') {
        return;
    }

    if (formular.dataset.gesendet) {
        event.preventDefault();
        return;
    }

    if (knopf?.dataset.bestaetigen && bestaetigt !== knopf) {
        event.preventDefault();
        rueckfrage.querySelector('p').textContent = knopf.dataset.bestaetigen;
        rueckfrage.querySelector('[value=ja]').textContent = knopf.textContent.trim();
        rueckfrage.returnValue = '';
        rueckfrage.onclose = () => {
            if (rueckfrage.returnValue === 'ja') {
                bestaetigt = knopf;
                formular.requestSubmit(knopf);
            }
        };
        rueckfrage.showModal();
        return;
    }

    bestaetigt = null;
    formular.dataset.gesendet = 'ja';
});

addEventListener('pageshow', () => {
    document.querySelectorAll('form[data-gesendet]').forEach(f => delete f.dataset.gesendet);
});

// Dialoge, Drucken und Auswahlfelder, die ihr Formular sofort abschicken
document.addEventListener('click', event => {
    const knopf = event.target.closest('[data-dialog], [data-schliessen], [data-drucken]');
    if (knopf?.dataset.dialog) {
        document.getElementById(knopf.dataset.dialog).showModal();
    } else if (knopf && 'schliessen' in knopf.dataset) {
        knopf.closest('dialog').close();
    } else if (knopf) {
        print();
    }
});

document.querySelectorAll('[data-absenden]').forEach(feld => {
    feld.addEventListener('change', () => {
        // Beim Tippen eines Datums meldet sich der Browser schon nach der ersten Ziffer des Jahres.
        if (!['date', 'month'].includes(feld.type) || feld.value.startsWith('2')) {
            feld.form.requestSubmit();
        }
    });
});

// Der letzte Tag liegt nie vor dem ersten
document.querySelectorAll('form:has([data-von])').forEach(formular => {
    const [von, bis] = [formular.querySelector('[data-von]'), formular.querySelector('[data-bis]')];
    von.addEventListener('change', () => {
        if (von.value.startsWith('2') && bis.value < von.value) {
            bis.value = von.value;
        }
    });
});

// Erklärung zur gewählten Abwesenheitsart
document.querySelectorAll('[data-hinweise]').forEach(auswahl => {
    const text = auswahl.parentElement.querySelector('[data-hinweis-text]');
    const zeigen = () => {
        text.textContent = auswahl.selectedOptions[0]?.dataset.hinweis ?? '';
        text.hidden = !text.textContent;
    };
    auswahl.addEventListener('change', zeigen);
    zeigen();
});

// Eine Ablehnung braucht eine Bemerkung, eine Genehmigung nicht. Die Eingabetaste soll keins von beidem auslösen.
document.querySelectorAll('.entscheidung').forEach(formular => {
    const bemerkung = formular.querySelector('input[name=bemerkung]');
    formular.addEventListener('click', event => {
        const knopf = event.target.closest('button');
        if (knopf) {
            bemerkung.required = 'pflicht' in knopf.dataset;
        }
    });
    bemerkung.addEventListener('keydown', event => {
        if (event.key === 'Enter') {
            event.preventDefault();
        }
    });
});

document.querySelectorAll('[data-alle]').forEach(alle => {
    alle.addEventListener('change', () => {
        alle.closest('form').querySelectorAll(`[name=${alle.dataset.alle}]`).forEach(haken => {
            haken.checked = alle.checked && !haken.closest('tr').hidden;
        });
    });
});

// Zeiten eines Tages: Zeilen ergänzen und vor dem Speichern zeigen, was sich ändert
function zeilenVorbereiten(formular) {
    const liste = formular.querySelector('.zeilen');
    const dialog = formular.querySelector('dialog');
    const zeilen = () => [...liste.querySelectorAll('.zeile:not(.kopf)')];
    const feld = (zeile, name) => zeile.querySelector(`[name$="].${name}"]`);

    formular.querySelector('[data-zeile-neu]').addEventListener('click', () => {
        const neu = formular.querySelector('template').content.cloneNode(true);
        const nummer = zeilen().length;
        neu.querySelectorAll('[name]').forEach(e => e.name = e.name.replace('#', nummer));
        liste.append(neu);
        feld(zeilen().at(-1), 'Beginn').focus();
    });

    const aenderung = zeile => {
        const alt = zeile.dataset.alt;
        const [beginn, ende] = [feld(zeile, 'Beginn').value, feld(zeile, 'Ende').value];
        const neu = `${beginn} – ${ende || 'offen'}, ${feld(zeile, 'Art').selectedOptions[0].text}`;
        if (feld(zeile, 'Loeschen').checked) {
            return alt && ['Gelöscht', alt];
        }
        return alt ? alt !== neu && ['Geändert', `${alt} → ${neu}`] : (beginn || ende) && ['Neu', neu];
    };

    formular.querySelector('[data-uebernehmen]').addEventListener('click', event => {
        const aenderungen = zeilen().map(aenderung).filter(Boolean);
        if (dialog.open || aenderungen.length === 0 || !formular.checkValidity()) {
            return;
        }
        event.preventDefault();
        dialog.querySelector('ul').replaceChildren(...aenderungen.map(([titel, text]) => {
            const punkt = document.createElement('li');
            punkt.append(Object.assign(document.createElement('small'), { textContent: titel }), text);
            return punkt;
        }));
        dialog.showModal();
    });
}
document.querySelectorAll('[data-zeilen]').forEach(zeilenVorbereiten);

// Uhrzeit in der Monatsliste anklicken: Genau dort erscheint ein Eingabefeld.
// Eingabetaste oder Klick daneben speichert, Esc bricht ab.
document.addEventListener('click', event => {
    const knopf = event.target.closest('button[data-zeit]');
    if (!knopf) {
        return;
    }
    const alt = /\d/.test(knopf.textContent) ? knopf.textContent.trim() : '';
    const platz = Object.assign(document.createElement('span'), { className: 'zeitfeld' });
    const feld = Object.assign(document.createElement('input'), { type: 'time', value: alt, title: 'Eingabetaste speichert, Esc bricht ab' });
    feld.setAttribute('aria-label', knopf.dataset.feld);
    Object.assign(platz.dataset, { zeit: knopf.dataset.zeit, feld: knopf.dataset.feld });
    platz.append(feld);
    knopf.replaceWith(platz);
    feld.focus();
    if (matchMedia('(pointer: coarse)').matches) {
        feld.showPicker?.();
    }

    // Beim Entfernen verliert das Feld den Fokus und würde sonst noch einmal speichern.
    let [beschaeftigt, abgelehnt] = [false, null];
    const beenden = () => {
        const fokus = document.activeElement === feld;
        beschaeftigt = true;
        platz.replaceWith(knopf);
        if (fokus) {
            knopf.focus({ preventScroll: true });
        }
    };
    const fehler = text => {
        platz.querySelector('[role=alert]')?.remove();
        const hinweis = Object.assign(document.createElement('span'), { textContent: text });
        hinweis.setAttribute('role', 'alert');
        platz.append(hinweis);
        [beschaeftigt, abgelehnt] = [false, feld.value];
        feld.focus();
    };
    const speichern = async () => {
        if (beschaeftigt) {
            return;
        }
        if (feld.value === alt && !feld.validity.badInput) {
            beenden();
            return;
        }
        if (!feld.value) {
            fehler('Bitte gib eine vollständige Uhrzeit ein.');
            return;
        }
        beschaeftigt = true;
        const daten = new URLSearchParams({
            id: knopf.dataset.zeit, ende: knopf.dataset.feld === 'Ende', zeit: feld.value,
            __RequestVerificationToken: document.querySelector('[name=__RequestVerificationToken]').value
        });
        try {
            const antwort = await fetch(document.getElementById('monat').dataset.zeitUrl, { method: 'POST', body: daten });
            if (!antwort.headers.get('content-type')?.includes('json')) {
                location.reload(); // zum Beispiel inzwischen abgemeldet
                return;
            }
            const { erfolg, meldung } = await antwort.json();
            if (erfolg) {
                await monatAktualisieren(knopf);
            } else {
                fehler(meldung);
            }
        } catch {
            fehler('Das hat nicht geklappt. Bitte prüfe deine Verbindung und versuche es noch einmal.');
        }
    };
    feld.addEventListener('keydown', e => {
        if (e.key === 'Enter') {
            e.preventDefault();
            speichern();
        } else if (e.key === 'Escape') {
            beenden();
        }
    });
    feld.addEventListener('blur', () => {
        if (document.hasFocus() && !beschaeftigt && !('ersetzt' in platz.dataset)) {
            // Wer nach einer Fehlermeldung einfach weitergeht, will die Änderung nicht mehr.
            abgelehnt !== null && feld.value === abgelehnt ? beenden() : speichern();
        }
    });
});

// Nach dem Speichern nur die Teile austauschen, deren Zahlen sich ändern. Die Seite springt dadurch nicht.
async function monatAktualisieren(geaendert) {
    const adresse = new URL(location);
    adresse.searchParams.delete('handler');
    const neu = new DOMParser().parseFromString(await (await fetch(adresse)).text(), 'text/html');
    const knopf = ({ zeit, feld }) => document.querySelector(`button[data-zeit="${zeit}"][data-feld="${feld}"]`);

    // Wurde inzwischen schon die nächste Uhrzeit angeklickt, bleibt sie offen.
    const naechstes = [...document.querySelectorAll('.zeitfeld')]
        .find(({ dataset: d }) => d.zeit !== geaendert.dataset.zeit || d.feld !== geaendert.dataset.feld);
    const getippt = naechstes?.querySelector('input').value;
    if (naechstes) {
        naechstes.dataset.ersetzt = '';
    }

    const [tagAlt, tagNeu] = [document.getElementById('tag'), neu.getElementById('tag')];
    if (tagAlt && tagNeu) {
        const formular = tagAlt.querySelector('[data-zeilen]');
        const angefangen = formular && [...formular.elements].some(e =>
            ('defaultValue' in e && e.value !== e.defaultValue) || e.checked !== e.defaultChecked || e.selectedOptions?.[0]?.defaultSelected === false);
        if (angefangen) {
            const zahlen = tagNeu.querySelectorAll('.rechnung');
            tagAlt.querySelectorAll('.rechnung').forEach((liste, i) => zahlen[i] && liste.replaceWith(zahlen[i]));
        } else {
            const offen = [...tagAlt.querySelectorAll('.klappen details')].map(d => d.open);
            tagNeu.querySelectorAll('.klappen details').forEach((d, i) => d.open = offen[i] ?? d.open);
            tagAlt.replaceWith(tagNeu);
            tagNeu.querySelectorAll('[data-zeilen]').forEach(zeilenVorbereiten);
        }
    }
    document.getElementById('monat').replaceWith(neu.getElementById('monat'));

    knopf(geaendert.dataset)?.classList.add('gespeichert');
    if (naechstes) {
        knopf(naechstes.dataset)?.click();
        document.activeElement.value = getippt;
    } else {
        knopf(geaendert.dataset)?.focus({ preventScroll: true });
    }
}

// Zeitraum im Kalender anklicken: erster Klick Beginn, zweiter Klick Ende
document.querySelectorAll('[data-kalender]').forEach(kalender => {
    const tage = [...kalender.querySelectorAll('[data-tag]')];
    const text = kalender.querySelector('[data-gewaehlt]');
    const loeschen = kalender.querySelector('[data-loeschen]');
    const hinzufuegen = kalender.querySelector('[data-hinzufuegen]');
    let [von, bis] = [null, null];

    const verlinken = (link, werte) => {
        const ziel = new URL(link.href);
        Object.entries(werte).forEach(([name, wert]) => ziel.searchParams.set(name, wert));
        link.href = ziel;
    };
    const datum = iso => iso.split('-').reverse().join('.');

    tage.forEach(tag => tag.addEventListener('click', () => {
        const wahl = tag.dataset.tag;
        [von, bis] = von && von === bis && wahl !== von ? [von, wahl].sort() : [wahl, wahl];
        const gewaehlte = tage.filter(t => t.dataset.tag >= von && t.dataset.tag <= bis);
        tage.forEach(t => t.setAttribute('aria-pressed', String(gewaehlte.includes(t))));
        text.textContent = von === bis ? `${datum(von)} gewählt` : `${datum(von)} bis ${datum(bis)} gewählt`;
        verlinken(hinzufuegen, { von, bis });

        // Löschen lässt sich immer nur ein Eintrag.
        const eintraege = new Set(gewaehlte.map(t => t.dataset.eintrag).filter(Boolean));
        loeschen.hidden = eintraege.size !== 1;
        if (eintraege.size === 1) {
            verlinken(loeschen, { id: [...eintraege][0], von, bis });
        }
    }));
});

document.querySelectorAll('[data-filter]').forEach(suche => {
    const zeilen = [...document.querySelectorAll(`${suche.dataset.filter} tbody tr`)];
    suche.addEventListener('input', () => {
        const text = suche.value.trim().toLowerCase();
        zeilen.forEach(z => z.hidden = !z.dataset.suchtext.toLowerCase().includes(text));
        document.querySelector('[data-filter-leer]').hidden = zeilen.some(z => !z.hidden);
    });
});

// Tabellen sortieren: Klick auf die Überschrift, noch ein Klick dreht die Reihenfolge um
const alphabet = new Intl.Collator('de', { numeric: true, sensitivity: 'base' });

// Daten, Stunden und Zahlen als Zahl, alles andere als Text. data-wert geht vor, wenn der Text zum Sortieren nicht taugt.
function sortierwert(zelle) {
    const text = zelle.dataset.wert ?? zelle.textContent.replace(/\u2060/g, '').trim();
    const datum = text.match(/(\d\d)\.(\d\d)\.(\d{4})/);
    if (datum) {
        return +(datum[3] + datum[2] + datum[1]);
    }
    const dauer = text.match(/^([-−+]?)(\d+):(\d\d)$/);
    if (dauer) {
        return (/[-−]/.test(dauer[1]) ? -1 : 1) * (+dauer[2] * 60 + +dauer[3]);
    }
    return /^[-−+]?\d+(,\d+)?$/.test(text) ? +text.replace('−', '-').replace(',', '.') : text === '–' ? '' : text;
}

document.querySelectorAll('table.sortierbar').forEach(tabelle => {
    const inhalt = tabelle.tBodies[0];
    const koepfe = [...tabelle.tHead.rows[0].cells];
    const merker = `sortierung:${location.pathname}`;

    function sortieren(spalte, richtung) {
        const zeilen = [...inhalt.rows].map(zeile => [sortierwert(zeile.cells[spalte]), zeile]);
        zeilen.sort(([a], [b]) => {
            // Leere Felder stehen in beiden Richtungen unten.
            if (a === '' || b === '') {
                return (a === '') - (b === '');
            }
            const [zahlA, zahlB] = [typeof a === 'number', typeof b === 'number'];
            return richtung * (zahlA && zahlB ? a - b : zahlA === zahlB ? alphabet.compare(a, b) : zahlB - zahlA);
        });
        inhalt.append(...zeilen.map(([, zeile]) => zeile));
        koepfe.forEach(kopf => kopf.removeAttribute('aria-sort'));
        koepfe[spalte].setAttribute('aria-sort', richtung > 0 ? 'ascending' : 'descending');
    }

    koepfe.forEach((kopf, spalte) => {
        if (kopf.querySelector('.nur-vorlesen')) {
            return;
        }
        const knopf = document.createElement('button');
        knopf.type = 'button';
        knopf.className = 'sortieren';
        knopf.title = 'Nach dieser Spalte sortieren';
        knopf.append(...kopf.childNodes);
        kopf.append(knopf);
        knopf.addEventListener('click', () => {
            const richtung = kopf.getAttribute('aria-sort') === 'ascending' ? -1 : 1;
            sortieren(spalte, richtung);
            sessionStorage.setItem(merker, `${spalte} ${richtung}`);
        });
    });

    // Nach dem Bearbeiten eines Eintrags soll die Liste wieder so aussehen wie vorher.
    const [spalte, richtung] = (sessionStorage.getItem(merker) ?? '').split(' ').map(Number);
    if (richtung && koepfe[spalte]) {
        sortieren(spalte, richtung);
    }
});

// Passwort ein- und ausblenden
document.querySelectorAll('[data-zeigen]').forEach(knopf => {
    const feld = document.getElementById(knopf.dataset.zeigen);
    knopf.addEventListener('click', () => {
        const sichtbar = feld.type === 'text';
        feld.type = sichtbar ? 'password' : 'text';
        knopf.setAttribute('aria-pressed', String(!sichtbar));
    });
});

document.querySelectorAll('[data-kopieren]').forEach(knopf => {
    knopf.addEventListener('click', async () => {
        await navigator.clipboard.writeText(knopf.dataset.kopieren);
        knopf.textContent = 'Kopiert';
    });
});

// Farbwelt und Helligkeit. Die Cookies liest der Server, damit die Seite nicht erst falsch aufblitzt.
document.querySelectorAll('input[name=design], input[name=farbe]').forEach(auswahl => {
    auswahl.addEventListener('change', () => {
        document.cookie = `${auswahl.name}=${auswahl.value}; path=/; max-age=31536000; samesite=lax`;
        document.documentElement.dataset[auswahl.name] = auswahl.value;
    });
});

// Schnellbefehle mit Strg + K
const befehle = document.getElementById('befehle');
if (befehle) {
    const suche = befehle.querySelector('input');
    const eintraege = [...befehle.querySelectorAll('li')];
    const ziele = () => eintraege.filter(e => !e.hidden).map(e => e.firstElementChild);
    const stempeln = document.getElementById('stempeln');
    befehle.querySelector('[data-klick=stempeln] span').textContent = stempeln ? `${stempeln.textContent.trim()} stempeln` : '';

    const filtern = () => {
        const text = suche.value.trim().toLowerCase();
        eintraege.forEach(e => {
            const titel = e.textContent.trim().toLowerCase();
            e.hidden = !titel || !titel.includes(text);
        });
    };

    document.addEventListener('keydown', event => {
        if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
            event.preventDefault();
            suche.value = '';
            filtern();
            befehle.open ? befehle.close() : befehle.showModal();
        }
    });
    suche.addEventListener('input', filtern);
    befehle.addEventListener('keydown', event => {
        const liste = ziele();
        const position = liste.indexOf(document.activeElement);
        if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
            event.preventDefault();
            const schritt = event.key === 'ArrowDown' ? 1 : -1;
            (liste[position + schritt] ?? suche).focus();
        } else if (event.key === 'Enter' && document.activeElement === suche) {
            event.preventDefault();
            liste[0]?.click();
        }
    });
    befehle.addEventListener('click', event => {
        const id = event.target.closest('[data-klick]')?.dataset.klick;
        if (event.target === befehle || id) {
            befehle.close();
        }
        if (id) {
            document.getElementById(id)?.click();
        }
    });
}

// Sollzeit geschafft: einmal kurz Rauten regnen lassen
if (document.querySelector('[data-geschafft=True]') && !matchMedia('(prefers-reduced-motion: reduce)').matches) {
    const flaeche = document.body.appendChild(document.createElement('canvas'));
    flaeche.className = 'konfetti';
    flaeche.width = innerWidth;
    flaeche.height = innerHeight;
    const stift = flaeche.getContext('2d');
    const farben = ['#5ff0ae', '#56b0ee', '#0168b3', '#a995ff', '#ff8fbd'];
    const rauten = Array.from({ length: 90 }, () => ({
        x: innerWidth * (.2 + Math.random() * .6),
        y: innerHeight * .45,
        vx: (Math.random() - .5) * 700,
        vy: -350 - Math.random() * 550,
        groesse: 6 + Math.random() * 12,
        drehung: Math.random() * 6,
        farbe: farben[Math.floor(Math.random() * farben.length)]
    }));
    const dauer = 2.6;
    let start;
    const zeichnen = jetzt => {
        // Bewegung nach Sekunden statt nach Bildern, sonst fällt alles auf schnellen Bildschirmen doppelt so schnell.
        const t = (jetzt - (start ??= jetzt)) / 1000;
        stift.clearRect(0, 0, flaeche.width, flaeche.height);
        stift.globalAlpha = Math.min(1, Math.max(0, (dauer - t) * 1.5));
        for (const r of rauten) {
            stift.save();
            stift.translate(r.x + r.vx * t, r.y + r.vy * t + 380 * t * t);
            stift.scale(Math.cos(r.drehung + 4 * t), 1);
            stift.rotate(Math.PI / 4);
            stift.fillStyle = r.farbe;
            stift.fillRect(-r.groesse / 2, -r.groesse / 2, r.groesse, r.groesse);
            stift.restore();
        }
        t < dauer ? requestAnimationFrame(zeichnen) : flaeche.remove();
    };
    requestAnimationFrame(zeichnen);
}
