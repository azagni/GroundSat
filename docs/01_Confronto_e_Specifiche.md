# GroundSat — Confronto dei programmi esistenti e specifiche iniziali

Rev. 0.1 — 19/12/2026 — I2KBD

Analisi condotta sulle installazioni presenti sul PC Home: file di configurazione reali,
documentazione installata, sorgenti (OscarWatch) e manuale utente (PstRotator).

---

## 1. Programmi esaminati

| | **Orbitron** | **SkyRoof** | **OscarWatch** | **PstRotator** |
|---|---|---|---|---|
| Versione installata | 3.71 (09/2005) | 1.60 | 1.1.13.1 (build nostra da sorgente) | 17.83 |
| Autore | Sebastian Stoff | Alex Shovkoplyas VE3NEA | Peter Goodhall MM9SQL | Codrut Buda YO3DMU |
| Licenza | Cardware, sorgenti chiusi | **AGPL-3.0**, GitHub | **AGPL-3.0**, GitHub | Proprietaria, chiusa |
| Tecnologia | Delphi, Win32 | C# .NET (WinForms, SharpGL, SoapySDR, liquid-dsp, FFTW) | C# .NET 10 + Avalonia | VB6 (runtime COM/DDE) |
| Piattaforme | Windows | Windows | Windows / macOS / Linux | Windows |
| Stato | Fermo dal 2005 | Molto attivo | Molto attivo | Attivo (aggiornamenti mensili) |
| Filosofia | Tracker visuale universale | Stazione SDR integrata "tutto in uno" | Assistente al QSO via satellite | Controllo rotore universale + moduli |

---

## 2. Confronto funzionale per area

Legenda: ● completo · ◐ parziale · ○ assente

### 2.1 Modello orbitale e dati

| Funzione | Orbitron | SkyRoof | OscarWatch | PstRotator |
|---|---|---|---|---|
| Propagatore SGP4/SDP4 | ● | ● (SGP.NET) | ● (OrbitTools) | ● |
| Sorgenti TLE | ● Celestrak, Space-Track, URL liberi, ZIP | ● Space-Track/SatNOGS (JSON) | ● tle.oscarwatch.org, AMSAT, URL, file | ◐ file TLE scaricabili |
| Aggiornamento automatico TLE | ● | ● | ● (avvio + ogni 6 h) | ◐ (anche via UDP) |
| Catalogo di oggetti | ● tutto il catalogo (Iridium, visibili, ecc.) | ● intero DB SatNOGS (~migliaia) | ◐ solo satelliti amatoriali | ◐ preferiti da TLE |
| DB transponder/frequenze | ○ | ● SatNOGS + JE9PEL + AMSAT, override utente | ● DB proprio, editor, merge con DB remoto | ◐ Doppler.sqf (formato SatPC32) |
| Stato operativo satelliti (AMSAT status) | ○ | ● lettura e invio report | ◐ reporting stato OscarWatch | ○ |
| Nomi LoTW / AMSAT | ○ | ● tabelle di mapping | ◐ | ○ |
| Sole, Luna, oggetti celesti | ◐ Sole/Luna | ○ | ○ | ● Sole, Luna, siderale, RA/Dec |
| Deep space (JPL Horizons) | ○ | ○ | ○ | ● modulo DSN (48 oggetti, Artemis II) |
| Geostazionari (QO-100) | ◐ | ◐ | ● Earth View dedicata | ● GeoSats |
| Sincronizzazione orario | ● NTP integrato | ○ | ● UTC da GPS | ○ |

### 2.2 Visualizzazione

| Funzione | Orbitron | SkyRoof | OscarWatch | PstRotator |
|---|---|---|---|---|
| Mappa mondo con footprint e traccia | ● (illuminazione/eclisse sulla traccia) | ● Earth View OpenGL | ● + frecce di moto, greyline | ◐ mappe Google/APRS |
| Vista polare (radar/sky) | ● ruotabile, declinazione magnetica | ● Sky View | ● | ◐ |
| Timeline passaggi | ○ | ● | ● profili di elevazione, zoom 30 min–6 h | ○ |
| Simulazione nel tempo | ● scorrimento libero | ◐ | ◐ ±5/15 min (HW resta live) | ● modalità Simulazione |
| Vista "dall'alto" sul satellite (azimutale) | ○ | ○ | ● Earth View | ○ |
| Pannelli agganciabili (docking) | ○ | ● | ◐ | ○ |
| Temi chiaro/scuro | ◐ schemi colore | ● | ● | ○ |
| Modalità banner / info compatta | ● | ○ | ○ | ○ |
| Dati estesi (range rate, anomalia, fase AMSAT 0–255, magnitudine) | ● | ◐ | ◐ | ◐ |

### 2.3 Previsione passaggi e pianificazione

| Funzione | Orbitron | SkyRoof | OscarWatch | PstRotator |
|---|---|---|---|---|
| Tabella passaggi | ● (anche visibilità ottica, flare Iridium) | ● | ● filtri elev./durata | ● |
| Maschera d'orizzonte | ○ | ○ | ● | ◐ soglia Rise/Set |
| Passaggi mutui (due stazioni) | ○ | ○ | ● | ○ |
| Monitor stazione DX (az/el da locatore remoto) | ○ | ○ | ● | ◐ EME, doppler mutuo |
| Multi-QTH (casa/portatile) | ● profili località | ○ | ● | ○ |
| Export calendario (.ics, Google) | ○ | ○ | ● | ○ |
| Selezione automatica satellite con priorità | ○ | ● (con isteresi elevazione e programmi) | ○ | ● (priorità 0–9) |
| Annunci vocali AOS / posizione | ◐ suono WAV | ● TTS configurabile, anche az/el | ● TTS | ○ |

### 2.4 Doppler e controllo radio (CAT)

| Funzione | Orbitron | SkyRoof | OscarWatch | PstRotator |
|---|---|---|---|---|
| Calcolo Doppler | ● | ● | ● | ● |
| Correzione UP+DN (frequenza al satellite costante) | ◐ via driver esterni | ● | ● | ● |
| Solo uplink / solo downlink | ◐ | ● (abilitabili separatamente) | ● | ● |
| Accordo col VFO durante il passaggio (passband tuning) | ○ | ● | ● con ripresa CAT temporizzata | ● (knob) |
| Lead / soglie adattative CAT | ○ | ○ | ● (lavoro fatto insieme) | ◐ intervallo refresh |
| Offset RX separati Voce/CW | ○ | ◐ correzione manuale | ● | ◐ calibrazione |
| CTCSS uplink | ○ | ● | ● | ◐ |
| Architettura CAT | Driver DDE esterni (MyDDE, SDR#) | **Hamlib rigctld** (TCP) + capability JSON | **Driver nativi per protocollo**, niente Hamlib | **OmniRig** (+ ini dedicati PST) |
| Radio doppie (RX su una, TX su altra) | ○ | ● RX-CAT e TX-CAT separati | ● molte combinazioni (FT-817, IC-705, …) | ◐ |
| Gestione transverter | ○ | ● bande SDR e CAT | ◐ legge transverter Kenwood | ● offset |
| Parcheggio radio a fine passaggio | ○ | ○ | ◐ Standby | ● |

### 2.5 Controllo rotore

| Funzione | Orbitron | SkyRoof | OscarWatch | PstRotator |
|---|---|---|---|---|
| Protocolli | Via driver esterni | **Hamlib rotctld** | GS-232, SPID, MD-01 TCP, EasyComm, SAEBRTrack, URC, RT-21 | **~40 controller** (tutti i principali) |
| Az ed El su controller separati | ○ | ○ | ● (RT-21) | ● |
| 450° / smart azimuth | ○ | ● range configurabile | ● | ● |
| Elevazione 0–180° / flip mode | ○ | ● range | ● + keyhole avoidance | ● flip automatico |
| Offset di calibrazione | ○ | ● | ● | ● |
| Park | ○ | ● | ● | ● |
| Rotore manuale tra passaggi | ○ | ◐ | ● | ● (mappa, locatore, prefisso, tastierino globale) |
| Server/client di rete | ○ | ○ | ◐ TCP serial | ● TCP server/client, web server |
| Controllo da altri programmi | ◐ DDE (sorgente) | ○ | ◐ WebSocket "Satellite link" | ● **UDP control** XML (usato da molti log) |
| Integrazione con logger/cluster | ○ | ○ | ◐ Cloudlog | ● decine di programmi (N1MM, Win-Test, WSJT-X, …) |

### 2.6 Ricezione SDR e decodifica

| Funzione | Orbitron | SkyRoof | OscarWatch | PstRotator |
|---|---|---|---|---|
| SDR integrato | ○ | ● SoapySDR (RTL-SDR, Airspy, SDRplay, …) + SoapyRemote | ○ (solo SDR esterno via rigctl) | ○ (SDR# via plugin DDE) |
| Waterfall con correzione Doppler | ○ | ● | ● (nelle finestre CW/FT4/SSTV, su audio) | ○ |
| Demodulatori | ○ | ● FM, SSB, CW, ecc. | ○ (usa la radio) | ○ |
| Telemetria | ○ | ● via gr-satellites (molti satelliti), KISS server, upload SatNOGS | ○ (dichiarato: non decodifica telemetria) | ○ |
| SSTV | ○ | ● | ● RX, molti modi | ○ |
| FT4 duplex satellitare | ○ | ● console FT4 RX/TX | ● con calibrazione eco | ○ |
| CW decoder | ○ | ○ | ● DeepCW (ONNX) + keyer + allineamento uplink | ○ |
| Codec2 / FreeDV | ○ | ● (codec2.dll presente) | ○ | ○ |
| Uscita audio verso altri programmi | ○ | ● VAC + UDP (porta 7355) | ○ | ○ |
| Registrazione passaggio | ○ | ◐ archivio telemetria | ● WAV/MP3 automatica | ○ |

### 2.7 Operatività, log, integrazioni

| Funzione | Orbitron | SkyRoof | OscarWatch | PstRotator |
|---|---|---|---|---|
| Logbook interno + ADIF | ○ | ● QSO entry, ADIF | ● più logbook, multi-grid | ○ (si appoggia ai logger) |
| Callbook QRZ/HamQTH | ○ | ○ | ● | ● QRZ |
| Cloudlog / hams.at | ○ | ○ | ● | ○ |
| GPS | ○ | ○ | ● NMEA seriale / gpsd | ● GPS/AUX (anche come comando) |
| Meteo / punta nel vento | ○ | ○ | ○ | ● METAR |
| Lingue UI | ● ~40 | ○ inglese | ● selezionabile | ○ |
| Riga di comando / avvio automatico driver | ● | ○ | ○ | ○ |

---

## 3. Cosa prendere da ciascuno

**Orbitron** — semplicità e immediatezza: una finestra, mappa grande, radar, pannello dati
ricco (range rate, fase AMSAT 0–255, eclisse sulla traccia), simulazione temporale libera
col mouse, NTP integrato, modalità banner. Nessuna curva di apprendimento.

**SkyRoof** — l'SDR come parte del tracker: waterfall con Doppler già corretto, demodulazione,
telemetria via gr-satellites, SSTV, FT4, uscita audio verso altri programmi, selezione
automatica del satellite, database SatNOGS completo con override, docking dei pannelli.

**OscarWatch** — la qualità del Doppler in QSO reale: driver nativi per radio (con le
stranezze di ogni modello), lead e soglie adattative, offset Voce/CW, radio doppie,
passaggi mutui, monitor DX, timeline, Earth View, logbook, CW/FT4 integrati, multipiattaforma.

**PstRotator** — l'universalità del rotore: decine di protocolli, az/el separati, flip,
server TCP e controllo UDP usato da tutto l'ecosistema dei log, Sole/Luna/siderale/DSN
(EME e radioastronomia), parcheggio di radio e antenne.

## 4. Lacune comuni (spazio per GroundSat)

1. **Nessuno copre tutta la catena** tracking → rotore → CAT → SDR → decodifica → log con
   qualità uniforme: si finisce sempre per usarne due o tre insieme, collegati via DDE/UDP/rigctld.
2. **Satelliti HEO** (Molniya, futuri HEO AMSAT, storico AO-10/AO-13/AO-40): fase AMSAT,
   finestre di squint e puntamento antenne non sono trattati da nessuno dei tre moderni.
3. **Squint angle** (orientamento d'antenna del satellite) assente ovunque.
4. **Interoperabilità bidirezionale**: ciascuno parla un solo "dialetto"; nessuno espone
   contemporaneamente rigctld/rotctld, UDP PstRotator e DDE stile Orbitron verso terzi.
5. **Verificabilità del Doppler**: nessuno registra i comandi CAT inviati insieme all'errore
   misurato sul segnale (con l'SDR si può chiudere l'anello e misurarlo).
6. **Telemetria "storica" e italiana**: decoder per IO-26/ITAMSAT, IO-86, IO-117 e per il futuro
   CubeSat 10 GHz ARI non esistono come moduli integrati in un tracker.
7. **Microonde**: QO-100 e 10 GHz (beacon CubeSat ARI) richiedono gestione LO/transverter con
   deriva e aggancio su beacon, oggi trattata solo in parte.

---

## 5. Specifiche GroundSat (proposta)

Priorità: **M** = obbligatorio, **S** = desiderabile, **C** = opzionale/futuro.

### 5.1 Nucleo orbitale
- M — SGP4/SDP4 validato con i vettori di prova ufficiali (Vallado), tempo UTC con correzione da NTP/GPS.
- M — TLE e OMM (JSON/XML) da Celestrak, Space-Track, AMSAT, SatNOGS, URL e file locali; aggiornamento automatico.
- M — Database transponder unificato: SatNOGS + override locale + import Doppler.sqf (SatPC32/PstRotator) e DB OscarWatch.
- M — Previsione passaggi con maschera d'orizzonte, filtri, multi-QTH.
- S — Sole, Luna (EME: doppler mutuo, degradazione), siderale RA/Dec.
- S — Fase AMSAT e squint per satelliti HEO, con assetto inseribile.
- C — Oggetti JPL Horizons.

### 5.2 Interfaccia
- M — Finestra principale stile Orbitron: mappa + radar + pannello dati, simulazione temporale libera.
- M — Mappa del mondo trascinabile in orizzontale con avvolgimento continuo (nessun bordo a ±180°),
  zoom, centratura automatica sul QTH o sul satellite attivo; deve restare leggibile quando
  altre finestre (SSTV, CW, Packet) ne coprono una parte. Richiesta di Ivo I6IBE (19/12/2026),
  riferimento visivo: mappa di Aurora di IU3WJQ (traccia, footprint, terminatore con luci notturne).
- M — Timeline passaggi e tabella prossimi passaggi.
- M — Stile grafico dei nostri programmi (finestra CW di FT8Pilota: pannelli scuri, tasti a pillola, verde neon, Bahnschrift), simmetrie e allineamenti misurati.
- S — Pannelli agganciabili/sganciabili; Earth View azimutale; passaggi mutui; monitor DX.
- S — Annunci vocali AOS/posizione.

### 5.3 Doppler e CAT
- M — Modalità UP+DN, solo UP, solo DN; NOR/REV; offset Voce/CW; CTCSS; passband tuning col VFO.
- M — Algoritmo con lead temporale e soglie adattative (ripreso dal lavoro su OscarWatch).
- M — Driver nativi per le radio della stazione (FT-817/818 in coppia, IC-9700, IC-705) con interfaccia `IRigDriver`-like; **backend rigctld come ripiego** per le radio non coperte.
- S — Radio doppie miste, transverter con offset e correzione deriva LO.
- S — Log temporizzato dei comandi CAT per analisi a posteriori.

### 5.4 Rotore
- M — GS-232 (ARCO via USB CDC), SPID Rot2Prog, EasyComm II; 360/450°, 0–90/0–180°, flip/keyhole, offset, park.
- S — Az ed El su controller separati; rotctld come ripiego; TCP serial.
- S — **Compatibilità UDP PstRotator** (stessi comandi `<PST>…</PST>`) per farsi pilotare dai logger esistenti.

### 5.5 SDR e decodifica
- S — Ingresso SoapySDR (RTL-SDR, Airspy R2+SpyVerter, Pluto) con waterfall a Doppler corretto e demodulazione FM/SSB/CW.
- S — Anello chiuso: misura dell'errore di frequenza residuo sul segnale ricevuto e correzione fine.
- S — Uscita audio (VAC/UDP) verso decoder esterni; decoder integrati come plugin (CW DeepCW già nostro, SSTV, telemetria via gr-satellites).
- C — Decoder telemetria satelliti italiani; FT4 duplex.

### 5.6 Integrazioni
- M — Server rigctld e rotctld verso altri programmi (GroundSat come "sorgente di verità").
- S — Logbook minimo con ADIF; Cloudlog; GPS NMEA/gpsd.
- C — Server web per controllo remoto; DDE compatibile Orbitron per SDR#/MyDDE.

### 5.7 Requisiti non funzionali
- M — Open source su GitHub (`azagni/GroundSat`), documentazione in italiano e inglese.
- M — Windows come piattaforma primaria; architettura che non precluda Linux (es. Raspberry Pi in stazione remota).
- M — Core separato dalla UI (libreria testabile, test automatici su propagazione e Doppler).
- M — Configurazione in JSON leggibile; nessuna dipendenza da DDE/COM/VB6.

---

## 6. Architettura proposta (modulare)

```
groundsat/
  core/        orbita (SGP4), tempo, coordinate, Doppler, passaggi, DB satelliti
  data/        scaricamento TLE/OMM, SatNOGS, merge DB transponder
  hw/rig/      driver CAT nativi + backend rigctld
  hw/rotor/    driver rotore nativi + backend rotctld
  hw/sdr/      SoapySDR, canalizzazione, waterfall
  dsp/         demodulatori, misura errore Doppler
  decoders/    plugin (CW, SSTV, telemetria)
  services/    server rigctld/rotctld/UDP-PST, logbook, GPS, NTP
  ui/          interfaccia
  tests/
```

Il motore di tracking pubblica lo stato (satellite attivo, az/el, frequenze) su un bus
interno; rotore, CAT, SDR e servizi di rete sono consumatori indipendenti, attivabili a caldo.

## 7. Sviluppo per passi

| Fase | Contenuto | Risultato verificabile |
|---|---|---|
| 0 | Repository, licenza, struttura, CI, test SGP4 su vettori Vallado | Test verdi — **fatta 19/12/2026 (v0.0.1)** |
| 1 | Tracker visuale: TLE, mappa, radar, pannello dati, tabella passaggi | "Orbitron moderno" utilizzabile — **prima versione 19/12/2026 (v0.1.0)** |
| 2 | Rotore: GS-232/ARCO, SPID, EasyComm, flip, park, rotore manuale | Inseguimento reale col rotore ARCO |
| 3 | Doppler + CAT: FT-817 in coppia, rigctld di ripiego, DB transponder | QSO su satellite FM e lineare |
| 4 | Servizi verso terzi: server rigctld/rotctld, UDP PstRotator | Logger/WSJT-X pilotano GroundSat |
| 5 | SDR: SoapySDR, waterfall Doppler-corretto, demod FM/SSB/CW | Ascolto passaggio solo con SDR |
| 6 | Anello chiuso Doppler e plugin decoder (CW DeepCW, SSTV, telemetria) | Errore residuo misurato e corretto |
| 7 | HEO (fase, squint), EME (Luna), microonde/QO-100, telemetria italiana | Funzioni distintive di GroundSat |

## 8. Decisioni aperte

> **Deciso il 19/12/2026 — Linguaggio: C# .NET 10 + Avalonia.** Motivo principale:
> distribuzione come `.exe` self-contained single-file, senza runtime da installare,
> con prestazioni DSP adeguate e possibilità di riuso del codice di OscarWatch/SkyRoof.
>
> **Deciso il 19/12/2026 — Licenza: AGPL-3.0.** Compatibile con OscarWatch e SkyRoof
> (entrambi AGPL-3.0): il loro codice può essere riusato e adattato, citando gli autori
> originali nei file interessati e in CREDITS.md.

1. **Linguaggio e UI** (chiusa, vedi sopra)
   - *Python + Tk* (o PySide6): coerente con FT8Pilota, CW Assistant, EMELab e CW_Streamer;
     riuso diretto di DeepCW, della catena Airspy e dello stile grafico consolidato.
   - *C# .NET + Avalonia*: lo stesso stack di OscarWatch e SkyRoof; si potrebbero riusare
     direttamente driver e codice Doppler (con licenza compatibile); multipiattaforma nativo.
2. **Licenza** (chiusa: AGPL-3.0): SkyRoof e OscarWatch sono AGPL-3.0. Se GroundSat adotta GPL-3.0/AGPL-3.0
   si può riusare legalmente il loro codice (anche tradotto); con MIT/BSD no, e va scritto
   tutto da zero (clean-room).
3. **Hamlib**: OscarWatch lo rifiuta per i satelliti (motivazioni tecniche fondate), SkyRoof
   lo usa in esclusiva. La proposta è "nativo per le radio principali, rigctld per il resto".
4. **Nome del repository e prima release** (proposta: `azagni/GroundSat`, fase 1 = v0.1).
