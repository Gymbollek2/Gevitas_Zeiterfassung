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

// ---------- Zeitkorrekturen: alles direkt in der Monatstabelle ----------

const speicherleiste = document.getElementById('speicherleiste');
if (speicherleiste) {
    zeitkorrekturen();
}

// Änderungen an Zeiten und Bemerkungen bleiben in der Tabelle stehen, bis jemand auf „Speichern“ klickt.
function zeitkorrekturen() {
    const fenster = document.getElementById('fenster');
    const toast = document.getElementById('toast');
    const tabelle = () => document.getElementById('monat');
    const zeileVon = datum => tabelle().querySelector(`tr[data-tag="${datum}"]`);
    const vorlage = id => document.getElementById(id).content.firstElementChild.cloneNode(true);
    const artname = art => document.getElementById('werkzeug').content.querySelector(`[value=${art}]`).text;

    // ----- Was hat sich geändert? -----
    const gespeichert = li => ({ beginn: li.dataset.beginn, ende: li.dataset.ende, art: li.dataset.art, loeschen: false });
    const stand = li => li.stand ??= gespeichert(li);
    const gleich = (a, b) => ['beginn', 'ende', 'art', 'loeschen'].every(feld => a[feld] === b[feld]);
    const neueWerte = li => Object.fromEntries(['beginn', 'ende', 'art'].map(name => [name, li.querySelector(`[name=${name}]`).value]));

    function buchungen(zeile) {
        return [...zeile.querySelectorAll('.zeiten > li')].flatMap(li => {
            if (li.classList.contains('neu')) {
                const werte = neueWerte(li);
                return werte.beginn || werte.ende ? [werte] : [];
            }
            return gleich(stand(li), gespeichert(li)) ? [] : [{ id: li.dataset.id, ...stand(li) }];
        });
    }
    const notiz = zeile => {
        const zelle = zeile.querySelector('td.notiz');
        return zelle.text !== undefined && zelle.text.trim() !== zelle.dataset.text ? zelle.text : null;
    };
    const anzahl = zeile => buchungen(zeile).length + (notiz(zeile) === null ? 0 : 1);
    const geaenderteTage = () => [...tabelle().querySelectorAll('tr[data-tag]')].filter(anzahl);

    function leisteZeigen() {
        const summe = geaenderteTage().reduce((n, zeile) => n + anzahl(zeile), 0);
        speicherleiste.hidden = summe === 0;
        speicherleiste.querySelector('[data-anzahl]').textContent = summe === 1 ? '1 Änderung' : `${summe} Änderungen`;
    }

    function buchungZeigen(li) {
        const [jetzt, vorher] = [stand(li), gespeichert(li)];
        for (const seite of ['beginn', 'ende']) {
            const knopf = li.querySelector(`[data-feld=${seite}]`);
            knopf.textContent = jetzt[seite] || 'offen';
            knopf.classList.toggle('geaendert', jetzt[seite] !== vorher[seite]);
        }
        const krank = jetzt.art === 'KrankUntertaegig';
        li.querySelector('.ab').hidden = !krank;
        li.querySelector('.bis').hidden = krank;
        li.querySelector('.folgetag').hidden = !jetzt.ende || jetzt.ende >= jetzt.beginn;
        const art = li.querySelector('.art');
        art.textContent = artname(jetzt.art);
        art.hidden = jetzt.art === 'Arbeit' && vorher.art === 'Arbeit';
        art.classList.toggle('geaendert', jetzt.art !== vorher.art);
        li.classList.toggle('entfernt', jetzt.loeschen);
        li.querySelector('[data-rueckgaengig]').hidden = !jetzt.loeschen;
        leisteZeigen();
    }

    // Klick daneben oder Eingabetaste schließt ein Feld und behält die Eingabe, Esc verwirft sie.
    function feldFuehren(platz, { fertig, verwerfen }) {
        platz.addEventListener('focusout', e => {
            if (platz.isConnected && document.hasFocus() && !platz.contains(e.relatedTarget)) {
                fertig();
            }
        });
        platz.addEventListener('keydown', e => {
            if (e.key === 'Enter' && !e.shiftKey && e.target.tagName !== 'BUTTON') {
                e.preventDefault();
                fertig(true);
            } else if (e.key === 'Escape') {
                verwerfen();
            }
        });
        // Safari gibt angeklickten Knöpfen keinen Fokus und würde das Feld vor dem Klick schließen.
        platz.querySelectorAll('button').forEach(knopf => knopf.addEventListener('mousedown', e => e.preventDefault()));
    }

    function uhrzeitBearbeiten(knopf) {
        const li = knopf.closest('li');
        const seite = knopf.dataset.feld;
        const werte = stand(li);
        const vorher = { ...werte };
        const platz = Object.assign(document.createElement('span'), { className: 'zeitfeld' });
        const feld = Object.assign(document.createElement('input'), { type: 'time', value: werte[seite] });
        feld.setAttribute('aria-label', seite === 'beginn' ? 'Beginn' : 'Ende');
        const werkzeug = vorlage('werkzeug');
        const eigenschaft = werkzeug.querySelector('select');
        eigenschaft.value = werte.art;
        platz.append(feld, werkzeug);
        knopf.replaceWith(platz);
        feld.focus();
        if (matchMedia('(pointer: coarse)').matches) {
            navigator.userActivation?.isActive && feld.showPicker?.();
        }

        const schliessen = fokus => {
            platz.replaceWith(knopf);
            buchungZeigen(li);
            if (fokus === true) {
                knopf.focus({ preventScroll: true });
            }
        };
        feld.addEventListener('input', () => {
            if (!feld.validity.badInput) {
                werte[seite] = feld.value;
                leisteZeigen();
            }
        });
        eigenschaft.addEventListener('change', () => {
            werte.art = eigenschaft.value;
            werte.ende = werte.art === 'KrankUntertaegig' ? '' : werte.ende;
            leisteZeigen();
        });
        werkzeug.querySelector('[data-loeschen]').addEventListener('click', () => {
            werte.loeschen = true;
            schliessen();
        });
        feldFuehren(platz, { fertig: schliessen, verwerfen: () => { Object.assign(werte, vorher); schliessen(true); } });
    }

    function buchungHinzufuegen(zeile) {
        const li = vorlage('neue-buchung');
        const entfernen = () => {
            li.remove();
            leisteZeigen();
        };
        zeile.querySelector('.zeiten').append(li);
        li.addEventListener('input', leisteZeigen);
        li.querySelector('[data-loeschen]').addEventListener('click', entfernen);
        feldFuehren(li, {
            fertig: () => {
                const { beginn, ende } = neueWerte(li);
                if (!beginn && !ende) {
                    entfernen();
                }
            },
            verwerfen: entfernen
        });
        li.querySelector('input').focus();
    }

    function notizBearbeiten(knopf) {
        const zelle = knopf.closest('td');
        const vorher = zelle.text;
        const feld = Object.assign(document.createElement('textarea'), { value: vorher ?? zelle.dataset.text, rows: 1, maxLength: 1000, placeholder: 'Bemerkung' });
        feld.setAttribute('aria-label', 'Bemerkung');
        const platz = Object.assign(document.createElement('span'), { className: 'notizfeld' });
        platz.append(feld);
        knopf.replaceWith(platz);
        zelle.classList.remove('ohne-text');
        feld.focus();

        const schliessen = fokus => {
            const text = (zelle.text ?? zelle.dataset.text).trim();
            knopf.textContent = text;
            knopf.classList.toggle('geaendert', text !== zelle.dataset.text);
            zelle.classList.toggle('ohne-text', !text && !zelle.dataset.text);
            platz.replaceWith(knopf);
            leisteZeigen();
            if (fokus === true) {
                knopf.focus({ preventScroll: true });
            }
        };
        feld.addEventListener('input', () => {
            zelle.text = feld.value;
            leisteZeigen();
        });
        feldFuehren(platz, { fertig: schliessen, verwerfen: () => { zelle.text = vorher; schliessen(true); } });
    }

    // ----- Speichern -----
    function melden(text) {
        toast.textContent = text;
        toast.classList.add('an');
        clearTimeout(toast.ende);
        toast.ende = setTimeout(() => toast.classList.remove('an'), 6000);
    }

    async function senden(handler, daten) {
        const adresse = new URL(tabelle().dataset.url, location);
        adresse.searchParams.set('handler', handler);
        daten.set('__RequestVerificationToken', document.querySelector('[name=__RequestVerificationToken]').value);
        try {
            const antwort = await fetch(adresse, { method: 'POST', body: daten });
            return antwort.headers.get('content-type')?.includes('json')
                ? await antwort.json()
                : { erfolg: false, meldung: 'Du bist nicht mehr angemeldet. Bitte lade die Seite neu.' };
        } catch {
            return { erfolg: false, meldung: 'Keine Verbindung. Bitte versuche es gleich noch einmal.' };
        }
    }

    // Lädt nur die Tabelle neu. Zeilen mit Änderungen, die noch nicht gespeichert sind, bleiben, wie sie sind.
    async function aktualisieren(behalten = geaenderteTage()) {
        const seite = new DOMParser().parseFromString(await (await fetch(location)).text(), 'text/html');
        const neu = seite.getElementById('monat');
        if (!neu) {
            location.reload();
            return;
        }
        behalten.forEach(zeile => neu.querySelector(`tr[data-tag="${zeile.dataset.tag}"]`)?.replaceWith(zeile));
        tabelle().replaceWith(neu);
        leisteZeigen();
    }

    async function speichern() {
        const knoepfe = speicherleiste.querySelectorAll('button');
        knoepfe.forEach(knopf => knopf.disabled = true);
        const grund = speicherleiste.querySelector('[name=grund]');
        const [gelungen, misslungen] = [[], []];
        for (const zeile of geaenderteTage()) {
            zeile.querySelector('.zeilenfehler')?.remove();
            const antworten = [];
            const zeilen = buchungen(zeile);
            if (zeilen.length > 0) {
                const daten = new FormData();
                daten.set('tag', zeile.dataset.tag);
                daten.set('grund', grund?.value ?? '');
                zeilen.forEach((werte, i) => Object.entries(werte).forEach(([name, wert]) => daten.set(`zeilen[${i}].${name}`, wert)));
                antworten.push(await senden('Speichern', daten));
            }
            if (notiz(zeile) !== null && antworten.every(a => a.erfolg)) {
                const daten = new FormData();
                daten.set('tag', zeile.dataset.tag);
                daten.set('text', notiz(zeile));
                antworten.push(await senden('Bemerkung', daten));
            }
            const fehler = antworten.find(a => !a.erfolg);
            if (fehler) {
                const hinweis = Object.assign(document.createElement('p'), { className: 'zeilenfehler', textContent: fehler.meldung });
                hinweis.setAttribute('role', 'alert');
                zeile.cells[1].append(hinweis);
            }
            (fehler ? misslungen : gelungen).push(zeile);
        }
        const tage = gelungen.map(zeile => zeile.dataset.tag);
        if (tage.length > 0) {
            await aktualisieren(misslungen);
            tage.forEach(tag => zeileVon(tag)?.classList.add('gespeichert'));
        }
        knoepfe.forEach(knopf => knopf.disabled = false);
        misslungen[0]?.scrollIntoView({ block: 'nearest' });
        if (misslungen.length === 0) {
            if (grund) {
                grund.value = '';
            }
            melden('Gespeichert.');
        }
    }

    // ----- Fenster an der Zeile: Menü des Tages und Formulare -----
    function fensterZeigen(teil, zeile, anker) {
        fenster.zeile = zeile;
        fenster.anker = anker;
        fenster.querySelectorAll('[data-teil]').forEach(e => e.hidden = e.dataset.teil !== teil);
        fenster.querySelector('[data-titel]').textContent = zeile.dataset.name;
        if (!fenster.matches(':popover-open')) {
            fenster.showPopover();
        }
        // Unter dem angeklickten Knopf, bei zu wenig Platz darüber. Auf dem Handy legt es das CSS nach unten.
        const [stelle, { offsetWidth: breite, offsetHeight: hoehe }] = [anker.getBoundingClientRect(), fenster];
        const links = stelle.left < innerWidth / 2 ? stelle.left : stelle.right - breite;
        const oben = stelle.bottom + 8 + hoehe > innerHeight && stelle.top - 8 - hoehe > 0 ? stelle.top - 8 - hoehe : stelle.bottom + 8;
        fenster.style.left = `${Math.max(12, Math.min(links, innerWidth - breite - 12)) + scrollX}px`;
        fenster.style.top = `${oben + scrollY}px`;
        fenster.querySelector(`[data-teil=${teil}] :is(select, input:not([type=hidden]), button):not([hidden], :disabled)`)?.focus({ preventScroll: true });
    }

    async function oeffnen(was, zeile, anker, knopf) {
        const tag = zeile.dataset;
        const eintrag = zeile.querySelector('.kuerzel[data-id]')?.dataset;
        const formular = fenster.querySelector(`form[data-teil=${was}]`);
        formular?.reset();
        formular?.querySelector('[role=alert]')?.remove();
        if (was === 'neu' || was === 'bemerkung') {
            fenster.hidePopover();
            was === 'neu' ? buchungHinzufuegen(zeile) : notizBearbeiten(zeile.querySelector('[data-notiz]'));
            return;
        }
        if (was === 'menue') {
            fenster.querySelectorAll('[data-teil=menue] button').forEach(b => b.hidden = !tag.moeglich.split(' ').includes(b.dataset.oeffnen));
            fenster.querySelector('[data-name]').textContent = eintrag?.art ?? '';
        } else if (was === 'abwesenheit') {
            formular.querySelectorAll('[data-heute]').forEach(feld => feld.value = tag.tag);
            formular.querySelector('[data-hinweis-text]').hidden = true;
        } else if (was === 'loeschen') {
            formular.elements.id.value = eintrag.id;
            formular.querySelectorAll('[data-wenn]').forEach(e => e.hidden = e.dataset.wenn !== eintrag.stand);
            for (const name of ['von', 'bis']) {
                Object.assign(formular.elements[name], { value: eintrag.stand === 'offen' ? eintrag[name] : tag.tag, min: eintrag.von, max: eintrag.bis });
            }
        } else if (was === 'freigabe') {
            formular.querySelectorAll('[name=arten]').forEach(haken => {
                haken.disabled = tag.freigegeben.split(' ').includes(haken.value);
                haken.checked = haken.disabled || haken.value === knopf.dataset.art;
            });
        } else if (was === 'umbuchen') {
            formular.querySelectorAll('option').forEach(o => o.textContent = `${o.dataset.konto === 'wege' ? 'Wegezeit' : 'Sonderarbeitszeit'} (${tag[o.dataset.konto]})`);
        } else if (was === 'details') {
            const adresse = new URL(tabelle().dataset.url, location);
            adresse.searchParams.set('handler', 'Details');
            adresse.searchParams.set('tag', tag.tag);
            fenster.querySelector('[data-teil=details]').innerHTML = await (await fetch(adresse)).text();
        }
        fensterZeigen(was, zeile, anker);
    }

    fenster.addEventListener('submit', async event => {
        event.preventDefault();
        event.stopPropagation(); // sonst sperrt der Schutz vor Doppelklicks das Formular auch für den nächsten Tag
        const formular = event.target;
        const knopf = formular.querySelector('[type=submit]');
        const daten = new FormData(formular);
        daten.set('tag', fenster.zeile.dataset.tag);
        knopf.disabled = true;
        const { erfolg, meldung } = await senden(formular.dataset.handler, daten);
        knopf.disabled = false;
        formular.querySelector('[role=alert]')?.remove();
        if (erfolg) {
            fenster.hidePopover();
            await aktualisieren();
            melden(meldung);
        } else {
            const hinweis = Object.assign(document.createElement('p'), { className: 'hinweis fehler', textContent: meldung });
            hinweis.setAttribute('role', 'alert');
            formular.prepend(hinweis);
        }
    });

    document.addEventListener('click', event => {
        const knopf = event.target.closest('#monat button, #fenster [data-oeffnen], #speicherleiste button');
        if (!knopf) {
            return;
        }
        const daten = knopf.dataset;
        if (daten.oeffnen) {
            const zeile = knopf.closest('tr') ?? fenster.zeile;
            oeffnen(daten.oeffnen, zeile, knopf.closest('tr') ? knopf : fenster.anker, knopf);
        } else if (daten.feld) {
            uhrzeitBearbeiten(knopf);
        } else if ('rueckgaengig' in daten) {
            const li = knopf.closest('li');
            stand(li).loeschen = false;
            buchungZeigen(li);
        } else if ('notiz' in daten) {
            notizBearbeiten(knopf);
        } else if ('speichern' in daten) {
            speichern();
        } else if ('verwerfen' in daten) {
            aktualisieren([]);
        }
    });

    addEventListener('beforeunload', event => {
        if (!speicherleiste.hidden) {
            event.preventDefault();
        }
    });

    // Links aus Mails, Berichten und Hinweisen führen zu einem bestimmten Tag.
    if (new URLSearchParams(location.search).has('tag')) {
        tabelle().querySelector('[aria-current=date]')?.scrollIntoView({ block: 'center' });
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
