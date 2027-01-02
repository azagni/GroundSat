<div class="copertina" align="center">

<img src="../../src/GroundSat.App/Assets/Icon/groundsat-1024.png" alt="GroundSat" width="300">

<h1 class="cop-titolo">GroundSat</h1>

<p class="cop-sotto">Manuale utente</p>

<p class="cop-desc">Tracking satellitare, Doppler e CAT, rotore, ricezione SDR<br>e decodifica dei pacchetti in un'unica finestra</p>

<p class="cop-ver">Versione 0.22.1 · gennaio 2027</p>

<p class="cop-autore">Progetto di Alberto Zagni, I2KBD</p>

<p class="cop-lic">Software libero · licenza GNU AGPL-3.0<br>www.i2kbd.it/GroundSat</p>

</div>

## Che cos'è GroundSat

GroundSat è un programma di inseguimento satellitare per radioamatori che riunisce in
un'unica finestra il tracking delle orbite, il calcolo dei passaggi, la correzione Doppler con il
comando CAT della radio, il comando del rotore, la ricezione con un SDR e la
decodifica dei pacchetti, con decoder propri o con programmi esterni.

---

## Indice

1. [Installazione e requisiti](#1-installazione-e-requisiti)
2. [GroundSat nella stazione](#2-groundsat-nella-stazione)
3. [Primo avvio](#3-primo-avvio)
4. [La finestra principale](#4-la-finestra-principale)
5. [Intestazione, orologio e tempo simulato](#5-intestazione-orologio-e-tempo-simulato)
6. [La mappa del mondo](#6-la-mappa-del-mondo)
7. [Il cielo dal QTH](#7-il-cielo-dal-qth)
8. [Passaggi e linea temporale](#8-passaggi-e-linea-temporale)
9. [Dati del satellite, trasmettitori e Doppler](#9-dati-del-satellite-trasmettitori-e-doppler)
10. [Strategie Doppler FULL, RX, TX, ISO](#10-strategie-doppler-full-rx-tx-iso)
11. [Comando della radio (CAT)](#11-comando-della-radio-cat)
12. [Rotore](#12-rotore)
13. [Ricevitore SDR e cascata](#13-ricevitore-sdr-e-cascata)
14. [Decoder e programmi esterni](#14-decoder-e-programmi-esterni)
15. [Server per altri programmi](#15-server-per-altri-programmi)
16. [Impostazioni, scheda per scheda](#16-impostazioni-scheda-per-scheda)
17. [File e cartelle](#17-file-e-cartelle)
18. [Problemi frequenti](#18-problemi-frequenti)
19. [Licenza e crediti](#19-licenza-e-crediti)

---

## 1. Installazione e requisiti

| | |
|---|---|
| Sistema operativo | Windows 10 o 11, 64 bit |
| Programma | `GroundSat.exe`, un unico file autosufficiente: non serve installare .NET |
| Internet | solo per scaricare TLE (CelesTrak e SatNOGS) e trasmettitori (SatNOGS); poi funziona anche senza rete |
| Facoltativi | radio con CAT, rotore GS-232 o PstRotator, SDR Airspy R2 o Mini, oppure chiavetta RTL-SDR, Hamlib (`rigctld`) |

**Installazione.** Copiare `GroundSat.exe` in una cartella a scelta e avviarlo. Le librerie
dell'Airspy e dell'RTL-SDR sono già dentro l'eseguibile. La chiavetta RTL-SDR vuole il driver **WinUSB**, che si installa una
volta sola con **Zadig** (zadig.akeo.ie); se funziona già con SDR#, è a posto.

**Compilazione dai sorgenti** (per chi sviluppa): serve l'SDK .NET 10; dalla cartella del
repository `powershell -ExecutionPolicy Bypass -File build.ps1 publish` produce l'eseguibile in
`%USERPROFILE%\build\GroundSat\publish\win-x64\`.

All'avvio GroundSat è sempre in condizioni sicure: **CAT, TRACK del rotore e server sono spenti** o
si riaccendono solo se lo si è chiesto nelle impostazioni; nessun comando parte verso radio o rotore
finché l'operatore non preme il tasto corrispondente.

---

## 2. GroundSat nella stazione

![Schema della stazione](img/schema-architettura.svg)

GroundSat è il centro della stazione:

- **dal satellite** arrivano, attraverso le antenne, il downlink alla radio e all'SDR;
- **da Internet** arrivano gli elementi orbitali (TLE, CelesTrak e SatNOGS) e l'elenco dei beacon e dei
  transponder di ogni satellite (database SatNOGS);
- **verso la radio** va il comando CAT con le frequenze di ricezione e trasmissione già corrette
  per il Doppler (driver nativi per IC-7000, TS-2000, IC-9700, oppure qualunque radio tramite Hamlib);
- **verso il rotore** vanno azimut ed elevazione (protocollo GS-232 su seriale, oppure attraverso
  PstRotator);
- **dall'SDR** arrivano i campioni I/Q per la cascata e per il demodulatore, il cui audio va
  all'altoparlante o, tramite un cavo audio virtuale, ai programmi di decodifica;
- **altri programmi** (SDR++, Gpredict, WSJT-X…) possono leggere frequenze e posizione del rotore
  dai server compatibili Hamlib e PstRotator;
- **i decoder** ricavano i pacchetti dal segnale dell'SDR o dalla scheda audio della radio; per i
  modi non ancora integrati si aprono i programmi esterni di decodifica.

---

## 3. Primo avvio

![Primo avvio in cinque passi](img/schema-primo-avvio.svg)

1. **Stazione** — in *Impostazioni › Stazione* scrivere nominativo e locatore (oppure latitudine,
   longitudine e quota). Il locatore e le coordinate si aggiornano a vicenda.
2. **Satelliti** — in *Impostazioni › Satelliti* premere **Aggiorna TLE**, poi spuntare i satelliti
   preferiti: sono quelli mostrati sulla mappa e nella tabella dei passaggi.
3. **Radio** — in *Impostazioni › Radio* scegliere modello, porta e velocità, spuntare
   *Collegamento attivo*; nella finestra principale il CAT si accende con il tasto **CAT**.
4. **Rotore** — in *Impostazioni › Rotore* scegliere il controller e la porta; il rotore si muove
   solo con **TRACK** o **PARK**.
5. **SDR e decoder** — in *Impostazioni › SDR* scegliere sorgente e uscita audio, in
   *Impostazioni › App* gli eventuali programmi esterni di decodifica.

I passi 3, 4 e 5 sono facoltativi: senza radio, rotore e SDR GroundSat funziona come tracker puro.

---

## 4. La finestra principale

![Panoramica della finestra principale](img/panoramica-numerata.png)

| N. | Elemento | Paragrafo |
|---|---|---|
| 1 | Nome e versione del programma | [§5](#5-intestazione-orologio-e-tempo-simulato) |
| 2 | Tasti del tempo: −10 m, −1 m, Ora, +1 m, +10 m | [§5](#5-intestazione-orologio-e-tempo-simulato) |
| 3 | Orologio UTC e locale; tasti SDR e Impostazioni | [§5](#5-intestazione-orologio-e-tempo-simulato) |
| 4 | Mappa del mondo | [§6](#6-la-mappa-del-mondo) |
| 5 | Tasti della mappa | [§6](#6-la-mappa-del-mondo) |
| 6 | Cascata SDR (si apre con il tasto SDR) | [§13](#13-ricevitore-sdr-e-cascata) |
| 7 | Tabella dei prossimi passaggi (scheda Passaggi) | [§8](#8-passaggi-e-linea-temporale) |
| 8 | Linea temporale dei passaggi | [§8](#8-passaggi-e-linea-temporale) |
| 9 | Cielo dal QTH (radar) | [§7](#7-il-cielo-dal-qth) |
| 10 | Rotore: indicatori e tasti TRACK, PARK, STOP | [§12](#12-rotore) |
| 11 | Strategia Doppler e tasto CAT | [§10](#10-strategie-doppler-full-rx-tx-iso), [§11](#11-comando-della-radio-cat) |
| 12 | Satellite selezionato, stato e trasmettitore | [§9](#9-dati-del-satellite-trasmettitori-e-doppler) |
| 13 | Frequenze RX/TX con il Doppler e dati di posizione | [§9](#9-dati-del-satellite-trasmettitori-e-doppler) |
| 14 | Schede Passaggi · Candidati · Decoder · Registrazioni · Identifica · Auto · Misure | [§8](#8-passaggi-e-linea-temporale), [§13](#13-ricevitore-sdr-e-cascata), [§14](#14-decoder-e-programmi-esterni) |

La finestra si apre larga 1440 pixel e si può stringere fino a 1180; quando manca spazio le etichette dei
comandi SDR e del decoder diventano suggerimenti, ma i comandi restano tutti visibili.

Il riquadro in basso a sinistra ha sette **schede**: **Passaggi** (tabella e linea temporale, §8),
**Candidati** (tutti i satelliti di una banda sotto la cascata, §13),
**Decoder** (pacchetti ricevuti e qualità del segnale, §14), **Registrazioni** (canale dell'SDR e riascolto, §13),
**Identifica** (quale satellite si sta ascoltando, §13), **Auto** (ascolto automatico dei passaggi, §13) e **Misure** (rumore di Sole e Luna a 10 GHz, §13). Un clic sul nome cambia scheda; la scelta si ricorda alla riapertura.
I comandi di ogni scheda sono nella riga sotto i nomi delle schede.

Con la cascata SDR chiusa la mappa occupa tutta la colonna sinistra:

![Finestra senza SDR](img/finestra-senza-sdr.png)

Il **satellite selezionato** è uno solo in ogni momento: è quello seguito da dati, radar, rotore,
CAT e cascata. Si sceglie con un clic sul satellite nella mappa, su una riga della tabella dei
passaggi, su un passaggio della linea temporale, oppure nella scheda *Impostazioni › Satelliti*.
Nella tabella e nel grafico il selezionato è in **verde**; sulla mappa ha un **anello giallo**.

I **messaggi** del programma (errori, conferme) compaiono per 10 secondi in basso a sinistra sulla
mappa, al posto del suggerimento d'uso.

---

## 5. Intestazione, orologio e tempo simulato

![Intestazione](img/pannello-intestazione.png)

- **Orologio**: grande in UTC, sotto in piccolo data e ora locale.
- **Tasti del tempo**: −10 m, −1 m, +1 m, +10 m spostano il **tempo simulato**; **Ora** torna al
  tempo reale. In tempo simulato l'orologio e il tasto *Ora* diventano **ambra** e sotto l'orologio
  compare lo scarto (es. `SIMULATO +04:22`). Mappa, radar, dati, passaggi e Doppler seguono il tempo
  simulato: serve per vedere in anticipo un passaggio, il percorso del rotore o la copertura.
- **SDR**: apre e chiude la cascata sotto la mappa (§13).
- **Impostazioni**: apre la finestra delle impostazioni (§16).

> In tempo simulato il segnale acustico di AOS non suona (i salti avanti e indietro darebbero falsi
> AOS); al ritorno al tempo reale si riparte da capo.

---

## 6. La mappa del mondo

![Mappa](img/pannello-mappa.png)

La mappa è una proiezione equirettangolare con le foto NASA del giorno e delle luci notturne; la
linea del **terminatore** sfuma dal giorno (Sole a +0,5°) alla notte piena (Sole a −12°), passando
per il crepuscolo. Sono disegnati:

- il **QTH** (stella rossa) con nominativo e locatore;
- i **satelliti preferiti**: pallino azzurro se non in vista, verde se in vista, vuoto (solo il
  bordo) se il satellite è in eclisse; il selezionato ha un anello giallo in più, e il nome giallo finché non è in vista;
- i **footprint** (zona da cui il satellite è sopra l'orizzonte): verde per chi è in vista, azzurro per gli
  altri; quello del selezionato è più marcato e colorato dentro;
- la **traccia al suolo** del selezionato: mezza orbita passata tratteggiata, un'orbita futura gialla;
- **Sole** (giallo) e **Luna** (grigia) nel loro punto subsolare e sublunare.

| Comando | Effetto |
|---|---|
| Trascinare con il mouse | sposta la mappa in ogni direzione; in orizzontale si avvolge su se stessa |
| Rotella, tasti **+** e **−** | ingrandisce e riduce |
| Frecce della tastiera | spostano la mappa |
| Doppio clic, tasto **⊕** | tutto il mondo, centrato sul QTH |
| Tasto **★** | centra sul QTH |
| Tasto **◎** | segue il satellite selezionato (si spegne da solo se si trascina la mappa) |
| Tasto **◯** | acceso: footprint di tutti i satelliti; spento: del selezionato e di quelli in vista |
| Clic su un satellite | lo seleziona |

La vista (centro, zoom, inseguimento) si ricorda alla chiusura.

---

## 7. Il cielo dal QTH

![Cielo dal QTH](img/pannello-radar.png)

Il radar è la proiezione polare del cielo vista dalla stazione: centro = zenit, cerchio esterno =
orizzonte, cerchi a 30° e 60° di elevazione, Nord in alto.

- Il **satellite selezionato** è il pallino verde cerchiato; il suo **passaggio** (in corso o
  prossimo) è disegnato in giallo, tratteggiato nella parte già percorsa, con il punto **verde
  all'AOS** e quello **rosso al LOS**.
- Gli altri satelliti in vista sono pallini azzurri; il **Sole** (giallo) e la **Luna** (grigio
  chiaro) compaiono quando sono sopra l'orizzonte.
- In alto a destra: nome, stato del passaggio e elevazione massima.

---

## 8. Passaggi e linea temporale

![Passaggi e linea temporale](img/pannello-passaggi.png)

È la scheda **Passaggi** del riquadro in basso a sinistra.

**Tabella.** I prossimi passaggi dei satelliti preferiti nelle 24 ore, in ordine di AOS: data, AOS,
LOS, durata, elevazione massima (verde da 45° in su, bianca da 20°, grigia sotto), Sole, AMSAT, azimut di levata
e di tramonto, stato.
La colonna **Sole** dice se il satellite è illuminato: **●** al Sole, **○** nell'ombra della Terra, come sulla mappa. Se durante il
passaggio cambia c'è anche l'ora: *● 19:42* vuol dire al Sole fino alle 19:42, poi in ombra. È in rosso se il satellite funziona solo al
Sole (sotto) e il passaggio è tutto in ombra.
La colonna **AMSAT** riassume le segnalazioni che i radioamatori hanno mandato a status.amsat.org nelle ultime 24 ore: **✓** sentito, **TLM** solo
telemetria, **✕** non sentito, **—** nessuna segnalazione; il numero dice quante. Passandoci sopra si leggono modo per modo, con l'ora dell'ultima: un
satellite può essere attivo in SSTV e muto in FM. Nessuna segnalazione non vuol dire spento, e alcuni satelliti, come ITAMSAT, nell'elenco di AMSAT non
ci sono. I dati si scaricano ogni mezz'ora; senza rete, dopo sei ore la colonna si svuota.
Lo stato è `IN CORSO · LOS fra mm:ss` (verde), `fra mm:ss` (ambra, ultimi minuti), oppure
`fra x h yy min`. Un clic su una riga seleziona il satellite. Gli orari sono locali o UTC secondo
*Impostazioni › Stazione*. In alto a destra il numero dei passaggi, con le bande del filtro se è attivo; con la
finestra stretta si accorcia o si nasconde.

**SOLO SEL.**, accanto a *Satellite*, lascia nella tabella solo i passaggi del satellite selezionato, anche se non è fra i preferiti o nelle
bande del filtro. La linea temporale resta con tutti: con un clic lì o sulla mappa si cambia satellite e la tabella lo segue. Premendolo di
nuovo tornano tutti. La scelta si ricorda alla riapertura.

**Linea temporale.** Ogni passaggio è una «campana» la cui altezza è l'elevazione (scala 0–90° a
sinistra); la linea verticale verde è l'istante attuale (o simulato). La parte in cui il satellite è in ombra è più scura.

**Satelliti che funzionano solo al Sole.** Con le batterie guaste un satellite si spegne in ombra e si riaccende tornando al Sole. Di
partenza sono segnati **AO-7** e **ITAMSAT**; altri si aggiungono in *Impostazioni › Satelliti*, scegliendoli nell'elenco e premendo **Solo al
Sole**. Auto salta i loro passaggi tutti in ombra, e non conta quel tempo per decidere se sono muti.

| Comando | Effetto |
|---|---|
| Rotella | allarga o stringe l'intervallo di tempo mostrato |
| Trascinare | scorre nel tempo |
| Doppio clic | torna ad adesso |
| Clic su un passaggio | seleziona il satellite e quel passaggio (per il grafico DRIFT) |

Sono considerati solo i passaggi sopra l'**elevazione minima** (*Impostazioni › Stazione*).

### Cascata alta: EXT

Il tasto **EXT**, in alto a destra nella scheda, dà alla cascata dell'SDR almeno il **doppio** dell'altezza: la linea temporale sparisce
e la tabella, più corta, scende in fondo. Se la cascata era chiusa la apre. Radar, rotore e dati del satellite non si spostano. Di nuovo
**EXT** rimette la vista normale; lo fanno anche **DRIFT**, che ha bisogno dell'altezza, e la chiusura dell'SDR. Vale solo per questa
scheda: nelle altre la cascata torna all'altezza solita. La scelta si ricorda alla riapertura.

### Il filtro per banda: FILTRA

![Finestra del filtro](img/pannello-filtra.png)

Il tasto **FILTRA** apre la scelta delle bande di downlink. Tabella e linea temporale mostrano solo i satelliti preferiti
che trasmettono in **almeno una** delle bande accese; accanto a ogni banda c'è il numero dei preferiti che ne fanno parte.

| Banda | Frequenze di downlink |
|---|---|
| **HF** | sotto 30 MHz |
| **VHF** | 136–146 MHz |
| **UHF** | 430–440 MHz |
| **SHF** | 1–3 GHz |
| **X** | 10–11 GHz |

Contano i soli trasmettitori **attivi** secondo SatNOGS (più quelli del file dell'utente); un transponder conta se tocca la
banda anche solo in parte. Chi trasmette soltanto fuori da queste bande, per esempio a 400 MHz o a 8 GHz, si vede solo
senza filtro. La scelta ha effetto subito e si ricorda alla riapertura; con il filtro attivo il tasto è verde. **TUTTI** lo
toglie. Mappa, radar e satellite selezionato non cambiano.

### La curva Doppler: DRIFT

![Curva Doppler di un passaggio](img/pannello-drift.png)

Il tasto **DRIFT**, in alto a destra nella scheda, apre a destra della tabella la curva Doppler del passaggio, disposta come una
cascata: la frequenza in orizzontale, il tempo dall'alto in basso.

| Elemento | Significato |
|---|---|
| Linea gialla tratteggiata | frequenza nominale del trasmettitore scelto (nei transponder quella sintonizzata nella banda, o il centro) |
| Curva verde | frequenza a cui arriva il segnale; in basso lo scostamento in kHz, con una riga più tenue a metà fra due valori |
| Numeri a sinistra | minuti dall'AOS |
| Pallino verde «AOS», pallino rosso «LOS» | inizio e fine del passaggio, con l'ora |
| Pallino bianco | il punto attuale, durante il passaggio (anche in tempo simulato) |
| Punti rossi | frequenza **misurata** con l'SDR, circa una al secondo, o una per pacchetto |
| Pallino rosso «TCA» | massimo avvicinamento (*Time of Closest Approach*) **misurato**: ora in cui il segnale ricevuto passa per il Doppler zero e frequenza in quel momento. Compare con misure prima e dopo il TCA; il suggerimento sul grafico lo confronta con quello calcolato dai TLE e dà la distanza minima |
| «scarto» in basso a sinistra | differenza costante fra misura e curva, in kHz |
| «ritardo» o «anticipo» in basso a destra | secondi di differenza fra il satellite vero e i TLE |

Il grafico mostra il passaggio in corso o il prossimo del satellite selezionato; un clic nella tabella
o sulla linea temporale ne sceglie un altro. Cambiando trasmettitore la curva si aggiorna. Lo chiudono
**CLOSE** o di nuovo DRIFT. Quando lo spazio è poco le colonne della
tabella si stringono, e con la finestra al minimo restano nome, AOS, LOS, durata ed elevazione.

**Doppler misurato.** Con l'SDR acceso e un trasmettitore a frequenza singola in vista GroundSat misura
dove arriva davvero il segnale: per il CW e le portanti non modulate (come quella di ITAMSAT) la riga della
portante, per FM, FSK e PSK il baricentro dello spettro. Se il satellite trasmette a pacchetti, ogni pacchetto dà un
punto, e uno al secondo se è lungo. Chi resta fermo mentre il Doppler cambia è un disturbo, e i suoi punti si tolgono; se il disturbo è forte e
vicino, qualche punto sbagliato può restare. Finché in Identifica è acceso **MISURA**, il DRIFT non riceve punti nuovi. La voce in SSB e i transponder non danno una portante da misurare. Lo **scarto** è l'errore
dell'oscillatore di bordo sommato a quello del *Clock* dell'SDR: se il clock è tarato (§13) resta quello
del satellite; il suggerimento sulla scritta lo dà anche in ppm. Il **ritardo** si ricava dalla pendenza
della curva e compare solo se il tratto visto basta a distinguerlo dallo scarto; un valore di qualche
secondo indica TLE da aggiornare. La FM con voce sposta il baricentro di qualche centinaio di hertz.

---

## 9. Dati del satellite, trasmettitori e Doppler

![Dati del satellite](img/pannello-dati-satellite.png)

**Riga del titolo.** Nome, numero NORAD e stato: **IN VISTA** (sopra l'elevazione minima),
**SOTTO EL. MIN.** (sopra l'orizzonte ma sotto la soglia), **SOTTO L'ORIZZONTE**.

**Trasmettitore.** La tendina elenca beacon e transponder del satellite, presi dal database SatNOGS
(lo stesso usato da SkyRoof) più quelli del file dell'utente (§17). In verde i transponder attivi, in
bianco gli altri trasmettitori attivi, in grigio i non attivi. La voce riporta downlink, uplink, se
il transponder è invertente (`inv.`), il modo e il nome. La scelta si ricorda per satellite.

**Riquadri RX e TX.** Sono le frequenze **da impostare a terra** in questo istante:

- **RX ↓ downlink** — la frequenza di ricezione, con sotto lo spostamento Doppler;
- **Δ +1,78 kHz**, in ambra nella casella RX — la sintonia è spostata di tanto rispetto alla nominale, con un clic o la rotella
  sulla cascata o con la manopola della radio, per esempio per centrare un satellite il cui oscillatore è fuori frequenza. Il
  Doppler si corregge a partire da lì. Un doppio clic torna alla nominale, e lo stesso fa il cambio di satellite o di
  trasmettitore. Nei transponder, dove si sceglie un punto della banda, non compare;
- **TX ↑ uplink** — la frequenza di trasmissione (solo per i transponder e i trasmettitori con
  uplink), con il suo Doppler.

Le cifre sono verdi quando la frequenza è corretta per il Doppler, bianche quando è ferma sulla
nominale (secondo la strategia, §10). Senza trasmettitore scelto i riquadri mostrano il Doppler a
145,9 e 435,0 MHz.

**Dati di posizione.** Azimut ed elevazione; distanza e velocità radiale (positiva in
allontanamento); quota e velocità orbitale; latitudine e longitudine del punto subsatellite; tempo
all'AOS o al LOS; diametro del footprint; illuminazione del satellite (*illuminato* o *in eclisse*);
locatore del punto subsatellite.

### Il Doppler in un passaggio

![Doppler in un passaggio](img/schema-doppler-passaggio.svg)

Lo spostamento è Δf = −f·v<sub>r</sub>/c: con il satellite in avvicinamento la frequenza ricevuta è
più alta della nominale, al TCA (massimo avvicinamento) passa per zero, in allontanamento è più
bassa. A 435 MHz un satellite a 1000 km arriva a circa ±9 kHz, a 145,9 MHz a circa ±3 kHz; la
variazione è più rapida attorno al TCA e tanto più ripida quanto più alto è il passaggio.

### Transponder invertenti

![Transponder invertente](img/schema-transponder.svg)

In un transponder lineare **invertente** (come FO-29) l'estremo basso dell'uplink esce
all'estremo alto del downlink: chi trasmette in LSB si ascolta in USB, e viceversa. GroundSat conosce
il verso dal database (`inv.`) e calcola da solo l'uplink che corrisponde al punto ascoltato; nei
transponder **diritti** il verso è lo stesso.

---

## 10. Strategie Doppler FULL, RX, TX, ISO

![Strategie Doppler](img/schema-strategie-doppler.svg)

I quattro tasti sotto il rotore scelgono **che cosa resta fermo** durante il passaggio:

| Tasto | RX a terra | TX a terra | Quando usarlo |
|---|---|---|---|
| **FULL** | corretto | corretto | uso normale: il punto del transponder resta fermo, ci si sente sulla frequenza giusta e gli altri ci trovano dove ci aspettano |
| **RX** | fisso sulla nominale | corretto | ascolto senza toccare il ricevitore (il segnale scorre), uplink sempre nello stesso punto del transponder |
| **TX** | corretto | fisso sulla nominale | radio che non accetta la scrittura del TX, o per prove |
| **ISO** | fermo dove lo sintonizzi | assorbe tutto il Doppler | isofrequenza (come UP/UP-DV di PstRotator): si resta sempre sulla stessa frequenza di ricezione; solo transponder lineari SSB/CW |

Regole automatiche:

- un trasmettitore **senza uplink** (beacon, telemetria) usa sempre FULL: si corregge solo l'RX;
- **ISO** richiesto su un trasmettitore che non lo ammette (FM, digipeater a frequenza fissa)
  diventa **RX**;
- la strategia scelta si ricorda alla chiusura.

---

## 11. Comando della radio (CAT)

Il CAT manda alla radio le frequenze dei riquadri RX e TX, riscrivendole quando cambiano di almeno
il **passo** impostato (10 Hz di predefinito). Si accende e si spegne con il tasto **CAT** del
pannello; all'avvio è sempre spento. Il tasto è:

- **verde** con il CAT attivo e la radio che risponde;
- **rosso** se la radio non risponde (porta sbagliata, radio spenta, velocità diversa);
- **grigio** se il collegamento non è abilitato in *Impostazioni › Radio*.

Il suggerimento del tasto (passandoci sopra con il mouse) riporta radio, porta e stato.

**La manopola della radio.** Con *Manopola: sintonizza nel transponder* (predefinito) girare la
manopola dell'RX sposta il punto ascoltato nel passabanda del transponder: GroundSat se ne accorge,
ricalcola il punto lato satellite, e l'uplink lo segue. In ISO la manopola fissa il nuovo RX.

**Modi.** Con *Modi: imposta USB/LSB/FM/CW* al cambio di trasmettitore la radio va nei modi del
database SatNOGS (il TS-2000 usa i modi della memoria satellite).

### Radio supportate

| Radio | Gestione | Note |
|---|---|---|
| **Icom IC-7000** | half duplex, split | RX sul VFO A, TX sul VFO B; il VFO B non si aggiorna mentre si trasmette. Il TX si riscrive a passi più larghi (*Passo TX*, 50 Hz in SSB/CW, 500 Hz in FM) perché l'IC-7000 lo scrive solo selezionandolo. CI-V 70 |
| **Kenwood TS-2000** | full duplex, modo satellite | GroundSat accende il modo satellite e spegne il TRACE; FA = downlink, FB = uplink. Porta COM in modo PC (non TNC) |
| **Icom IC-9700** | full duplex, modo satellite | MAIN = uplink, SUB = downlink; porta USB della radio, velocità uguale al menu CI-V USB. CI-V A2 |
| **Hamlib (rigctld)** | split o Main/Sub | qualunque radio dell'elenco di Hamlib, vedi sotto |

### Radio tramite Hamlib

![Impostazioni Radio con Hamlib](img/imp-radio-hamlib.png)

Scegliendo **Hamlib (rigctld)** si apre il riquadro HAMLIB:

- **Programma rigctld** — vuoto: GroundSat lo cerca da solo (Hamlib installato in Programmi, poi la
  copia di WSJT-X); oppure *Sfoglia*.
- **Modello** — l'elenco completo letto da `rigctld -l` (circa 300 radio); con la tendina aperta
  digitare il costruttore per saltarci.
- **Frequenze** — *Split VFO A/B* per le radio a un ricevitore (il TX non si tocca mentre si
  trasmette); *Main/Sub satellite* per le radio con modo satellite (IC-9700, IC-910, FT-847…):
  downlink sulla banda Sub, uplink sulla Main.
- **rigctld esterno** — spento: GroundSat avvia `rigctld` con modello, porta, velocità e indirizzo
  CI-V (facoltativo) e lo chiude all'uscita, sulla porta TCP 4534; acceso: usa un `rigctld` già in
  funzione all'indirizzo `host:porta`, anche su un altro PC.

La porta 4534 è diversa dalla 4532 del server rigctld di GroundSat (§15), così i due non si
scontrano.

---

## 12. Rotore

![Rotore e CAT](img/pannello-rotore-cat.png)

Il pannello mostra due strumenti: a sinistra la **bussola d'azimut**, a destra il **quadrante
d'elevazione** (0–90°). In **verde** la posizione del satellite, in **ambra** quella letta
dall'antenna (con il rotore collegato). Sotto ciascuno il valore numerico.

| Tasto | Effetto |
|---|---|
| **TRACK** | insegue il satellite selezionato; qualche minuto prima dell'AOS porta l'antenna sull'azimut di levata (*Anticipo sull'AOS*) |
| **PARK** | spegne TRACK e porta l'antenna nella posizione di parcheggio |
| **STOP** (rosso) | ferma subito il rotore e spegne TRACK |

Il rotore **si muove solo** con TRACK acceso o con PARK; all'avvio TRACK è sempre spento. Si muove
quando l'errore supera la **tolleranza** (3° di predefinito), così non lavora in continuazione.

**Controller.** GS-232 su porta seriale (ARCO, ERC-M, interfacce Yaesu: comandi `C`/`C2` per la
lettura, `M` o `W` per il movimento, `S` per lo stop), oppure **PstRotator** via UDP Control (porta
12000, risposte sulla 12001), che a sua volta comanda qualunque controller.

### Passaggi che attraversano il Nord

![Corsa del rotore](img/schema-rotore-corsa.svg)

Con una corsa 0–360° un passaggio che attraversa il Nord obbligherebbe il rotore a fare il giro
completo a metà passaggio. Se il rotore ha la **sovrapposizione** (corsa fino a 450°, *Fine corsa
azimut*), GroundSat sceglie per tutto il passaggio una sola rappresentazione dell'azimut (a o a+360°)
in modo che il percorso stia dentro la corsa con un unico movimento continuo, a parità il più vicino
alla posizione attuale dell'antenna.

---

## 13. Ricevitore SDR e cascata

Il tasto **SDR** dell'intestazione apre sotto la mappa la cascata del downlink del satellite
selezionato, già corretto per il Doppler; la mappa si riduce di un quarto
(circa della metà sugli schermi bassi dei portatili). Sorgenti: **Airspy R2 /
Mini** (libreria nativa `libairspy`), **RTL-SDR** (libreria nativa `librtlsdr`) oppure **Simulazione** (segnali finti, per provare senza
hardware).

![Cascata annotata](img/sdr-annotata.png)

| N. | Comando | Funzione |
|---|---|---|
| 1 | Frequenza | frequenza del cursore in kHz (verde con il satellite in vista); passandoci sopra Doppler, trasmettitore, modo e dettagli della sorgente |
| 2 | **Modo** | *Auto* usa il modo del trasmettitore SatNOGS; una scelta a mano (USB, LSB, CW, FM) vale per quel trasmettitore e si ricorda |
| 3 | **DOPPLER** | acceso: il cursore segue il Doppler e il segnale resta sotto il cursore; spento: il cursore resta sulla nominale e la traccia scorre. Si ricorda per trasmettitore |
| 4 | **Span** | larghezza della cascata: 3, 6, 12, 24, 40, 100, 250, 500 kHz, 1, 2, 3 MHz (se la sorgente ci arriva) o tutta la banda |
| 5 | **RF** | guadagno della sorgente, passi 0–21 del preset scelto |
| 6 | **AF** | volume dell'audio demodulato, 0…100 (a zero: muto) |
| 7 | **Gain** | contrasto dei colori della cascata, da ×1 (60 dB dal rumore al colore pieno) a ×5 (12 dB): a destra i segnali deboli spiccano. Agisce solo sui colori: il guadagno del ricevitore è RF |
| 8 | **Offset** | livello del nero rispetto al rumore, da −10 a +20 dB; a destra il fondo si scurisce, utile quando con molto Gain il rumore diventa un tappeto chiaro. Doppio clic: zero |
| 9 | **Clock** (ppm) | correzione dell'errore dell'oscillatore dell'SDR in ppm (vedi sotto) |
| 10 | **START / STOP** | avvia e ferma la ricezione |
| 11 | Scala | frequenze assolute in MHz |
| 12 | Barra verde | banda passante del transponder (sotto la scala) con i bordi riportati sulla cascata |
| 13 | Zona ambra | banda passante del demodulatore (USB sopra il cursore, LSB sotto) |
| 14 | Cursore | frequenza ascoltata, corretta per il Doppler se DOPPLER è acceso |
| — | Triangolo giallo | con un beacon, o un altro trasmettitore a frequenza singola, indica sul bordo superiore della cascata la **frequenza nominale**, senza Doppler: la distanza dal cursore è il Doppler del momento. Con un transponder c'è la barra verde |
| 15 | **TERRA** | ascolto terrestre: una frequenza qualsiasi, senza satellite e senza Doppler (vedi sotto) |
| — | **SOLO DOPPLER** | toglie i segnali fermi in frequenza e rallenta la cascata (vedi sotto); **Δf** nelle finestre strette |

**Sintonia con il mouse.** Un clic sulla cascata porta il cursore in quel punto; la **rotella**, sulla cascata o sulla
frequenza, regola fine:

| Rotella | USB, LSB, CW | FM |
|---|---|---|
| da sola | 10 Hz | 1 kHz |
| con **Maiusc** | 100 Hz | 10 kHz |
| con **Ctrl** | 1 kHz | 100 kHz |

Con un satellite è **come la manopola della radio**: nei transponder si sceglie il punto del passabanda e l'uplink segue
(con il CAT acceso anche la radio). La correzione Doppler continua a partire dalla frequenza nuova. Un **doppio clic sulla
frequenza** torna alla nominale.

**Spostarsi lungo la banda.** Si tiene premuto il tasto sinistro sulla **scala delle frequenze** e si trascina: verso destra
compaiono le frequenze più basse, verso sinistra le più alte, e la cascata e le linee di Candidati scorrono insieme. La
frequenza ascoltata non cambia finché resta nella finestra. Al bordo:

- con **TERRA** viene portata dietro, così si può percorrere tutta la banda;
- con un **satellite** lo spostamento si ferma, per non perderlo.

Ai lati può restare una zona scura, che l'SDR non sta ricevendo: si riempie rilasciando il tasto, quando l'Airspy si
risintonizza. Durante una registrazione non si risintonizza, perché lascerebbe un buco. Cambiando satellite o trasmettitore la
finestra torna centrata da sola; un clic semplice sulla scala sintonizza, come sulla cascata.

### SOLO DOPPLER: via i segnali fermi

Con **SOLO DOPPLER** acceso la cascata nasconde i segnali **continui** che non cambiano frequenza (beacon terrestri, portanti fisse,
spurie dell'SDR) e scorre dieci volte più lenta: mostra circa 160 secondi invece di 16. Un satellite in orbita bassa si
riconosce dalla **linea inclinata**, sempre verso le frequenze più basse e più ripida vicino al TCA.

Per ogni frequenza il programma ricorda il livello dell'ultimo minuto e toglie ciò che c'è quasi sempre. Per questo:

- i segnali fissi spariscono circa **15 secondi** dopo l'accensione; quelli comparsi dopo, in meno di un minuto;
- **restano** i segnali terrestri intermittenti: pacchetti, fonia, trasmissioni brevi;
- si può **attenuare** un satellite che deriva di pochi Hz al secondo (vicino all'orizzonte, più spesso in VHF) o con un segnale
  largo e continuo; anche un satellite geostazionario sparisce;
- sopra una portante fissa un satellite si vede solo se è più forte di lei.

Agisce solo sul disegno: audio, decoder, misure e registrazioni non cambiano. All'avvio del programma è spento.

### TERRA: ascolto terrestre

![Ascolto terrestre](img/pannello-terra.png)

Con **TERRA** acceso l'SDR lascia il satellite e ascolta una frequenza qualsiasi, senza correzione Doppler: ponti, beacon,
APRS, FT4 in VHF e UHF. La frequenza diventa una casella: si scrive e si conferma con **Invio** (**Esc** annulla). Va bene in
MHz, kHz o Hz: `144,8`, `144.800,00` e `144800` sono la stessa cosa. Il campo è 25–1700 MHz, quello dell'Airspy e delle chiavette RTL-SDR più diffuse.

- **Rotella** e clic sulla cascata sintonizzano come sopra; gli scatti cadono su multipli esatti del passo.
- **Modo**: *Auto* vale USB. Il modo e il **decoder** scelti con TERRA si ricordano, come per un trasmettitore; il decoder
  si sceglie a mano.
- **Satellite, rotore e CAT proseguono come prima**: TERRA riguarda solo l'SDR e non manda nulla alla radio. Per questo la
  trasmissione FT4 con il PTT via CAT è bloccata finché TERRA è acceso.
- Spegnendo TERRA l'SDR torna sul satellite. Lo stato e la frequenza si ritrovano alla riapertura.

**Riquadro fermo.** Come in SkyRoof, il riquadro delle frequenze resta fermo e si sposta a scatti
solo quando il cursore si avvicina al bordo; così la cascata non si sfasa.

**Livello automatico.** Il colore del rumore si regola da solo (20° percentile della riga, media
lenta), misurato dove il filtro dell'SDR è piatto: con *Gain* si sceglie quanto spazio dare ai segnali sopra il rumore, con *Offset* quanto
scuro resta il rumore. Il fondo cambia sulle righe nuove: quelle già disegnate restano come sono.

**Nome e valore.** Sopra ognuno dei cinque cursori ci sono il suo nome e il suo valore; i cursori si
dividono in parti uguali lo spazio libero. Se la finestra è stretta la riga prima si compatta (margini,
casella Clock), poi nasconde i nomi: restano i valori, e i nomi nei suggerimenti al passaggio del mouse.

### Correzione del clock (ppm)

L'oscillatore dell'SDR ha un errore di qualche ppm: a 435 MHz 1 ppm sono 435 Hz. La casella
**Clock** lo corregge a passi di 0,1 ppm (±50): **−** e **+**, oppure la rotella (con Maiusc a passi
di 1 ppm); doppio clic azzera. Il suggerimento mostra l'equivalente in Hz alla frequenza attuale.

**Taratura.** Sintonizzare un segnale di frequenza nota (beacon, ripetitore, segnale di
riferimento): se compare **più in basso** del vero, **aumentare** i ppm; se compare più in alto,
diminuirli. Il valore si salva.

### Come funziona la catena di ricezione

![Catena SDR](img/schema-catena-sdr.svg)

L'Airspy campiona a 2,5 MS/s (l'RTL-SDR a 2,4, con decimatore ×50), sintonizzato su f/(1+ppm·10⁻⁶). Per le ampiezze strette (fino a
40 kHz) un oscillatore numerico (NCO) porta il segnale del satellite a 0 Hz e un decimatore ×52 lo
riduce a circa 48 000 campioni/s, su cui gira una FFT di zoom da 2048 a 8192 punti (risoluzione fino
a circa 6 Hz). Per le ampiezze larghe si usa una FFT sull'intera banda (da 8192 a 65 536 punti). Le
FFT sono scelte in modo da avere circa una riga di colore per pixel e, se più lunghe del passo fra
le righe, si sovrappongono: la cascata scorre a 25 righe al secondo. Un secondo NCO con decimatore,
già centrato sul cursore corretto per il Doppler, alimenta il demodulatore USB/LSB/CW/FM con AGC.

**Uscita audio.** Si sceglie in *Impostazioni › SDR*. Attenzione: la *predefinita di Windows* può
essere il codec USB della radio. Per mandare l'audio a un programma di decodifica (§14) scegliere un
**cavo audio virtuale** (es. VB-Cable) e indicarlo come ingresso nel programma di decodifica.

### Registrazioni e riascolto

![Scheda Registrazioni](img/pannello-registrazioni.png)

La scheda **Registrazioni** della fascia bassa conserva i passaggi per rivederli e decodificarli con calma. I
comandi sono nella riga sotto le schede.

| Comando | Azione |
|---|---|
| **REC** | avvia e ferma la registrazione del canale sintonizzato; mentre registra la scheda è rossa |
| **AUTO** | con l'SDR acceso registra da solo il satellite selezionato, dall'AOS al LOS |
| **RIASCOLTA** (o doppio clic sulla riga) | rifà il passaggio dalla registrazione; **STOP**, *Ora* o la fine del file riportano al presente |
| **CARTELLA** | apre la cartella dei file, `Documenti\GroundSat Registrazioni` |
| **Cestino** in fondo alla riga | manda la registrazione (`.wav` e `.json`) nel Cestino di Windows, senza chiedere conferma |

Per recuperare una registrazione cancellata si ripristinano dal Cestino di Windows **tutti e due** i file, `.wav` e
`.json`; ricompare nell'elenco al riavvio di GroundSat. Quella in riascolto si cancella solo dopo **STOP**. Se la cartella
è su un disco senza Cestino (rete, chiavetta) Windows avvisa prima di cancellare definitivamente.

Si registra il canale largo circa ±24 kHz attorno al cursore, in I/Q, già corretto per il Doppler: circa
11,5 MB al minuto, 120 MB per un passaggio di 10 minuti. Ogni registrazione è un WAV stereo a 16 bit
(I a sinistra, Q a destra), leggibile da altri programmi SDR, con accanto un `.json` che contiene satellite,
trasmettitore, TLE e la frequenza sintonizzata istante per istante: senza il `.json` il riascolto in GroundSat
non è possibile. Cambiando satellite o trasmettitore la registrazione si chiude; sotto 1 GB libero sul
disco si ferma da sola.

Nel riascolto l'orologio torna all'ora della registrazione (ambra, come nel tempo simulato) e la sorgente
SDR è il file: cascata, audio, decoder e DRIFT lavorano come durante il passaggio, e si può cambiare modo o
decoder. **Rotore, CAT e trasmissione restano fermi.** Alla fine tornano satellite, trasmettitore e SDR di prima.

### Candidati: chi c'è sulla banda

![Cascata e scheda Candidati](img/pannello-candidati.png)

La scheda **Candidati** mostra tutti i satelliti del catalogo, non solo i preferiti, in vista o in arrivo entro
un'ora. Serve a **esplorare la banda** e a dare un nome ai segnali. Ognuno ha una linea verticale alla sua frequenza, sulla stessa colonna della cascata SDR che sta sopra: un
segnale nella cascata ha sotto il nome di chi può averlo prodotto.

| Colore | Satellite |
|---|---|
| Verde | in vista |
| Giallo | arriva entro 10 minuti |
| Blu | arriva entro un'ora |

- **Frequenza.** È quella che si riceve, Doppler compreso. Chi non è ancora sorto sta dove comparirà all'AOS. Un transponder ha
  la linea al centro e una fascia tenue larga quanto la banda passante.
- **Triangoli verdi** sul bordo della cascata: i satelliti in vista, sulla stessa colonna delle linee verdi. Quello giallo resta la
  frequenza nominale del satellite selezionato, senza Doppler. Compaiono solo con la scheda Candidati aperta e l'SDR acceso.
- **In UHF** la vista larga resta fra 435 e 438 MHz, dove stanno i satelliti: con RS-44 e l'RTL-SDR va da 435,0 a 437,4. Esplorando,
  il resto si raggiunge trascinando la scala, fino a 438.
- **A SDR fermo** si vede il tratto che l'SDR scelto riceverebbe in una volta, attorno al satellite selezionato; in UHF al massimo
  435–438 MHz. I numeri con la freccia ai bordi dicono quanti satelliti restano fuori, da una parte e dall'altra.
- **FILTRA** sceglie le bande, le stesse del filtro dei Passaggi (§8). Contano i soli trasmettitori attivi.
- **Nomi.** Se le linee sono fitte non ci stanno tutti: hanno la precedenza i satelliti in vista e poi i primi in arrivo. Con il mouse su
  una linea si leggono nome, orari, elevazione, frequenza e modo. Lo **Span** della cascata allarga il disegno.
- **Banda ferma.** Aprendo la scheda l'SDR lascia il satellite selezionato e si ferma sulla banda scelta con FILTRA (UHF se non ce n'è),
  con lo Span al massimo e il tasto **TERRA** acceso. Trascinando la scala delle frequenze si scorre la banda, e i nomi la seguono; con un
  clic sulla cascata si ascolta quel segnale, senza correzione Doppler.
- **Clic** su una linea o su un nome: seleziona quel satellite e quel trasmettitore, e l'SDR lo **segue** con il Doppler. **TERRA** torna a
  esplorare. Accanto a FILTRA è scritto *banda ferma* o *segue il satellite*.
- **Tornando ai Passaggi** l'SDR segue di nuovo il satellite selezionato, con lo Span di prima. Decoder, Registrazioni e Identifica
  lasciano l'SDR dov'è, per lavorare sul segnale trovato.
- **Eccezioni.** Durante una registrazione l'SDR non si sposta, e con AUTO acceso resta sulla finestra di AUTO. Mentre si esplora la
  registrazione automatica del satellite selezionato non parte.
- **Bordi.** I numeri con la freccia contano i satelliti fuori dalla finestra, sotto e sopra.

Sotto resta la linea temporale dei preferiti.

### Identifica: che satellite è?

![Scheda Identifica](img/pannello-identifica.png)

La scheda **Identifica** risponde alla domanda «che satellite ho sentito?». Cerca fra tutti i satelliti del
catalogo, non solo fra i preferiti, quelli che a quell'ora erano sopra l'orizzonte del QTH e trasmettevano
su una frequenza che, spostata dal Doppler, cade dove si è ascoltato.

| Comando | Azione |
|---|---|
| **Ora**, **MHz** | ora dell'ascolto (`21:34`, `23/12 21:34`, `23/12/2026 21:34:10`; locale o UTC come nelle impostazioni) e frequenza **letta sulla radio, senza correggere il Doppler** |
| **CERCA** (o Invio) | cerca con l'ora e la frequenza scritte |
| **ADESSO** | prende l'ora attuale e la frequenza del cursore dell'SDR, e cerca |
| **MISURA** | segue con l'SDR il segnale vicino al cursore e ne confronta la deriva con quella dei candidati |
| **SELEZIONA** (o doppio clic) | passa al satellite scelto, con quel trasmettitore, e spegne TERRA |

**Scarto** è la differenza fra il segnale ascoltato e la frequenza attesa: qualche kHz è normale, per
l'oscillatore del satellite e la taratura del ricevitore. Nei transponder si legge «in banda»: il segnale
può essere una qualunque stazione che passa di lì. **Forma** è la dispersione delle misure attorno alla
curva Doppler del satellite, in Hz: più è piccola, più la curva coincide.

Ora e frequenza spesso bastano, ma se due satelliti vicini usano la stessa frequenza decide la **curva
Doppler**. Procedimento: accendere **TERRA**, portare il cursore sul segnale, premere **MISURA** e lasciarlo
lavorare. Il momento migliore è il massimo avvicinamento, quando la frequenza cambia più in fretta: con la
portante di un beacon CW, che si misura a pochi hertz, lì bastano di solito 90 secondi; all'inizio o alla fine
del passaggio ne servono 3–5 minuti. FM, FSK e SSB si misurano molto peggio: 5 minuti, e non sempre bastano.
Funziona anche con una registrazione, durante RIASCOLTA. Agganciata una portante, la misura la segue anche
quando si indebolisce; «segnale perso» compare dopo 5 secondi senza letture e la misura riprende da sola.

**Satelliti che trasmettono a pacchetti.** Con il modo **FM** (o USB per il BPSK) GroundSat misura ogni
pacchetto da solo, da circa 0,1 secondi in su, con la sua ora esatta. Nelle pause si legge «ultimo pacchetto
N s fa», ed è normale. Per confrontare la curva servono almeno 6 pacchetti, e per il «quasi certo» anche
90 secondi: con un pacchetto ogni 30 secondi bastano di solito 2 minuti e mezzo attorno al massimo
avvicinamento, con uno al minuto ne servono 5. Un disturbo fermo in frequenza viene riconosciuto dopo circa tre
minuti e le sue letture spariscono dal conteggio; se si può, conviene comunque tenere il cursore lontano dai disturbi.

| Giudizio | Significato |
|---|---|
| **quasi certo** | la curva misurata coincide con quella di questo satellite e con nessun'altra |
| **probabile** | è l'unico candidato attivo, oppure il migliore di gran lunga, ma la deriva vista non basta a esserne certi |
| **possibile** | più satelliti spiegano il segnale altrettanto bene |
| **improbabile** | la curva non torna, oppure SatNOGS dà il trasmettitore per spento |
| **solo orbita** (ambra) | la frequenza non è fra quelle note, ma la curva coincide con l'orbita di questo satellite e di nessun altro |
| **orbita simile** | come sopra, ma più satelliti hanno una curva compatibile |

**Quando la frequenza non è in catalogo.** GroundSat cerca prima per ora e frequenza e usa la curva Doppler per
scegliere fra i candidati. Se nessuno la spiega, dopo almeno 90 secondi, 10 misure e 1 kHz di deriva la confronta con
le orbite di **tutti** i satelliti in vista, senza guardare le frequenze. Chi torna compare in cima alla lista, e nella
colonna Trasmettitore si legge la frequenza trasmessa ricavata dalle misure. Continuare a misurare restringe la
scelta: all'inizio del passaggio molte orbite si somigliano, attorno al massimo avvicinamento poche. «Solo orbita»
resta un indizio da confermare: se il satellite vero non è fra i TLE, ogni tanto un altro può somigliargli. Satelliti
dello stesso lancio, o lo stesso oggetto con due numeri, restano «orbita simile». Con **SELEZIONA** si passa al
satellite, ma il trasmettitore resta quello del catalogo.

Se il satellite non è nel catalogo, o la sua frequenza non è nota a SatNOGS, può comparire un altro al suo
posto: «probabile» non è una conferma, e anche «quasi certo» in rari casi può sbagliare. Un oggetto lanciato da poco può comparire due volte, con il
numero provvisorio e con quello definitivo. I TLE usati sono quelli in catalogo: per ascolti più lontani di
14 giorni l'identificazione non si fa.

### Auto: ascolto automatico dei passaggi

![Scheda Auto](img/pannello-auto.png)

Con **AUTO** acceso GroundSat ascolta da solo i satelliti che passano e salva il waterfall di quelli che trasmettono, come una
stazione SatNOGS ma con molti satelliti insieme. All'AOS accende l'SDR se è fermo, segue il satellite corretto per il Doppler e al LOS salva l'immagine; poi rimette
l'SDR com'era. Il nome della scheda diventa **rosso** durante l'ascolto.

| Comando | Funzione |
|---|---|
| **AUTO** | accende e spegne l'ascolto automatico; si ricorda alla riapertura. Spegnendolo a metà passaggio si salva la parte ricevuta |
| **SATELLITI** | chi ascoltare: tutti quelli delle bande scelte, tolti gli esclusi, o solo i preferiti (sotto) |
| **BANDE** | bande che la stazione riceve: HF, VHF, UHF, SHF (fino a 1,75 GHz, limite dell'Airspy). Verde se c'è una scelta; nessuna accesa: tutte |
| **− 20° +** | elevazione che il passaggio deve raggiungere per essere ascoltato |
| **A TURNO** | i passaggi che si sovrappongono si ascoltano tutti, insieme o un minuto a testa. Spento: vale la FINESTRA |
| **FINESTRA** | senza turni: il satellite al bordo inferiore di una finestra fissa dell'SDR (di serie RS-44). Verde quando è in uso; *Nessuna*: solo il passaggio più alto |
| **I/Q** | dei preferiti salva anche il canale fra le Registrazioni, da riascoltare e decodificare (circa 11,5 MB al minuto) |
| **AUDIO** | dei preferiti salva anche l'audio demodulato, un WAV accanto all'immagine (circa 5,8 MB al minuto) |
| **CARTELLA** | apre la cartella delle immagini, `Immagini\GroundSat Passaggi` |

A sinistra c'è la **coda**, fino a 150 passaggi in ordine di AOS, compresi quelli già cominciati: in **rosso** chi si sta ascoltando,
in **arancione** chi aspetta il suo turno, in **verde** chi è in vista ma non si ascolta (per esempio con AUTO spento), in bianco chi
deve ancora sorgere. Per i passaggi in corso la Durata è il tempo che manca al LOS, con il segno meno. L'intestazione dice se gli
orari sono locali o UTC (*Impostazioni › Stazione*).
A destra i passaggi **salvati**: un doppio clic apre
l'immagine, il cestino manda i file nel Cestino di Windows.

**Quali satelliti.** In **SATELLITI** si sceglie fra due modi:

- **TUTTI**: ogni satellite del catalogo con un trasmettitore attivo nelle BANDE scelte. In UHF sono circa 350, con circa 1400
  passaggi al giorno sopra 5° e fino a 28 satelliti in vista insieme (a Milano). Chi ha TLE più vecchi di due settimane resta fuori;
- **PREFERITI**: solo quelli di *Impostazioni › Satelliti*.

![Scelta dei satelliti da ascoltare](img/auto-satelliti.png)

Si toglie la spunta a chi non interessa. A destra ci sono i passaggi **con un segnale** su quelli ascoltati: 2/5 vuol dire due su
cinque. Contano i passaggi sopra 10° ascoltati almeno due minuti. Chi in cinque passaggi non ha mai dato segnali è **muto**, in rosso:

- **MUTI** elenca solo quelli, e **ESCLUDI TUTTI** li toglie dall'ascolto in un colpo;
- **ESCLUSI** elenca chi è stato tolto, e **RIAMMETTI TUTTI** lo rimette.

Un muto può essere spento, ma anche debole, attivo solo su comando o su un'altra frequenza: ogni tanto conviene riammetterli.
Dei satelliti che funzionano solo al Sole conta solo il tempo in cui erano illuminati.
Di ogni satellite si ascolta **una** frequenza: quella scelta nel suo pannello, o la prima adatta.

**Cosa si salva.** L'immagine dei passaggi ascoltati almeno due minuti in cui si vede un segnale: una **traccia** ferma al centro, o almeno quattro **pacchetti** simili fra loro e alla stessa frequenza. I
preferiti si salvano sempre. Con **SALVA TUTTO** si tengono anche i passaggi vuoti, circa 1 GB al giorno. Il giudizio è automatico
e può sbagliare, circa un passaggio su sei nella prova fatta: due satelliti sulla stessa frequenza possono confondersi, e un segnale debole o che manda pochi pacchetti può sfuggire.
Audio e I/Q, molto più ingombranti, si salvano solo per i preferiti. In altoparlante si sente un satellite solo: il preferito
più alto o, se non ce ne sono, il più alto di tutti.

**Passaggi sovrapposti.** Con **A TURNO** acceso si ascoltano tutti. La colonna **SDR** dice come:

- **I**, insieme: le frequenze stanno nella stessa finestra dell'SDR (circa 1,3 MHz a 2,5 MS/s) e i satelliti si ricevono in
  parallelo senza interruzioni, ognuno con il suo Doppler. In VHF succede quasi sempre;
- **T**, a turno: l'SDR passa dagli uni agli altri ogni minuto, prima chi aspetta da più tempo. Il minuto attorno al TCA spetta a
  chi in quel momento è al massimo. Si alternano al più 4 gruppi: oltre, restano fuori i passaggi più bassi.

Ogni satellite ha la sua immagine, con i suoi minuti nel posto giusto e le pause scure: il tempo resta quello vero e la S dei
terrestri si riconosce lo stesso. In alto è scritto quanto si è ascoltato davvero. Audio e I/Q hanno il silenzio nelle pause. Un
satellite che trasmette di rado può restare muto proprio nei suoi turni: se interessa lui, spegnere gli altri in SATELLITI.

![Waterfall di un passaggio a turno](img/passaggio-turni.png)

**Finestra fissa.** Con **A TURNO** spento l'SDR non si sposta mai: la finestra parte dal satellite scelto in **FINESTRA**, con il
margine per il suo Doppler, e sale fin dove l'SDR riceve bene; con un SDR abbastanza veloce è tutto il segmento 435–438 MHz. Chi ci sta si riceve **per tutto il passaggio**, insieme agli altri,
fino a 32 per volta. Chi è fuori non si ascolta, ma compare nella coda in **grigio**, con «fuori» nella colonna SDR. Sopra la coda è
scritto il tratto ricevuto, per esempio *Ricevo 435,585–436,880 MHz*, e quanti satelliti in vista in quel momento sono dentro e fuori.
Vale qualunque sia lo Span della cascata.

![Scelta della finestra fissa](img/auto-finestra.png)

Nell'elenco, in ordine di frequenza, è **verde** chi si riceve; sotto ci sono i limiti e la sintonia dell'SDR. La larghezza
dipende dai *Campioni I/Q*, che si scelgono qui sotto l'elenco, con effetto immediato, o in *Impostazioni › SDR* (poi **Salva**).
Un passaggio in corso si salva fino a quel punto e poi riprende. Con un Airspy R2:

| Campioni I/Q | Finestra | Note |
|---|---|---|
| 2,5 MS/s | 1,8 MHz | verso i bordi il filtro del tuner attenua e la cascata si scurisce, ma si perde al più circa 1 dB di SNR |
| 10 MS/s | 435–438 MHz | tutto il segmento, qualunque sia il satellite scelto (se è in un'altra banda: 3 MHz da lui in su). Su un i7-4770 circa 1,3 core con 13 satelliti insieme, programma compreso; la sola ricezione di 28 ne prende 1,7, senza campioni persi in una breve prova |

**Misurare la banda.** Dell'Airspy R2 la banda utile è già nota. Per un RTL-SDR o un Airspy Mini si parte da una larghezza prudente, poco
più di metà della velocità: 1,3 MHz a 2,4 MS/s. **MISURA BANDA**, sotto l'elenco di FINESTRA, la misura in una dozzina di secondi, con
l'**antenna collegata** e RF al valore di lavoro: confronta il rumore dell'antenna con il fondo dell'SDR a guadagno minimo, e si ferma dove
si perderebbe più di 1 dB. L'ascolto in corso si salva fino a lì e poi riprende. Il risultato vale per quella sorgente a quella velocità;
cambiando molto RF conviene ripetere.

La sintonia dell'SDR sta lontana dai preferiti, perché al centro c'è una riga fissa: a 10 MS/s cade a 438,115 MHz, fuori dalla
finestra; a 2,5 MS/s, se serve, la finestra scende al più di 100 kHz. Con un Airspy Mini, non misurato, si usa solo la parte
centrale della banda: 1,6 MHz a 3 MS/s, 435–438 MHz a 6 MS/s. Cambiando finestra durante un ascolto, la nuova vale subito solo
se contiene i passaggi già cominciati.

![La finestra intera nella cascata](img/auto-finestra-cascata.png)

Con lo **Span** al massimo la cascata mostra la finestra intera, con un triangolo **verde** su ogni satellite in ascolto. Più
stretto, l'SDR riceve sempre tutta la finestra e cambia solo la vista:

- **da 100 kHz in su** parte dal satellite scelto in FINESTRA. Trascinando la scala delle frequenze si sposta e resta dov'è;
- **fino a 40 kHz** ingrandisce il satellite ascoltato più alto o, nell'attesa, il prossimo in coda. Trascinata, torna da sola al
  passaggio successivo.

Con AUTO acceso l'SDR resta sulla finestra **anche nell'attesa**: un
satellite selezionato che ne è fuori non si ascolta, e al posto della frequenza si legge «finestra Auto». Per usare l'SDR
altrove: AUTO spento, o TERRA.

Per tenere d'occhio tutta la banda 435–438 MHz: TUTTI, BANDE su UHF, FINESTRA e 10 MS/s. La finestra fissa conviene anche quando i preferiti stanno vicini: nessuna pausa e nessun pacchetto perso nei turni degli altri. Conviene
A TURNO quando sono sparsi su tutta la banda o su bande diverse.

**Quale frequenza.** Il trasmettitore scelto nel pannello del satellite (§9). Se è un transponder più largo di 30 kHz, che nel
waterfall non starebbe, si ascolta il suo beacon: in CW se c'è, il più vicino al transponder. Con **BANDE** contano solo i trasmettitori nelle bande accese: se quello
scelto è in VHF e la stazione riceve solo l'UHF, si ascolta quello in UHF; se non ce n'è, il satellite non entra in coda.
BANDE vale solo per l'ascolto automatico e non cambia il FILTRA dei Passaggi.

![Waterfall di un passaggio](img/passaggio-auto.png)

**Come si legge l'immagine.** Lo zero è la frequenza calcolata del satellite e il tempo sale dal basso verso l'alto; a destra
c'è l'elevazione e le tacche arancioni segnano il TCA. Il ricevitore insegue il Doppler, quindi:

- la traccia del **satellite** resta **ferma e verticale**, vicino allo zero. Uno scostamento costante viene dal Clock (ppm) o
  dalla frequenza vera del satellite; una traccia curva da TLE vecchi;
- un segnale **terrestre** ha frequenza fissa e nell'immagine disegna una **S**.

Nell'esempio, con segnali simulati, le due tracce verticali sono del satellite e le tre a S sono terrestri.

**Traccia**, nell'elenco, è il segnale medio al centro (entro ±3 kHz) sopra il rumore; il numero di **pacchetti** se trasmette solo ogni tanto, «—» se non si distingue. Un satellite che
manda solo pochi pacchetti può restare sotto la soglia: l'immagine va comunque guardata.

**Cosa non tocca.** Il satellite selezionato resta quello scelto, e con lui rotore, CAT e trasmissione: l'antenna **non segue**
il passaggio automatico. Durante l'ascolto la sintonia dell'SDR è bloccata e il decoder resta in attesa. AUTO aspetta se è in
corso una registrazione, un riascolto, Identifica o una trasmissione FT4. Con AUTO acceso il PC non va in sospensione da solo.

### Misure: Noise Meter

La scheda **Misure** ha due pagine, che si scelgono con le linguette: **Noise Meter**, descritta qui, e **Guidata**, più sotto. Il Noise Meter legge quanto **rumore** esce dalla IF di un transverter e ne mostra le variazioni in dB. Serve a puntare la
parabola sul **Sole** e a trovare la posizione migliore dell'illuminatore: si muove, e si guarda se il numero sale.

> **Prima di collegare** controllare che il transverter **non possa andare in trasmissione** e che sul cavo della IF non ci sia
> tensione continua: l'SDR si può danneggiare. Tenere spento il bias-tee.

1. Collegare la IF del transverter all'ingresso dell'SDR e scegliere in **IF (MHz)** il centro della banda da misurare. Con una IF
   a 144–146 MHz va bene 145,000.
2. Accendere tutto e lasciar scaldare: con i circuiti freddi il guadagno cambia da solo.
3. Premere **MISURA**. L'SDR si ferma sulla IF e si prepara: guadagno fisso con **AGC spento**, preset sensibile (Airspy), bias-tee
   spento. Poi, per circa due secondi, il programma impara la forma della banda.
4. Il livello si regola da solo, in pochi secondi: non serve toccare RF. Lo si può ancora cambiare a mano nel pannello SDR, e la
   misura riparte da capo.
5. Premere **ZERO**, poi muovere la parabola o l'illuminatore.

| Voce | Significato |
|---|---|
| Numero grande | rumore rispetto allo zero: **verde** con ▲ se sale, **rosso** con ▼ se scende, bianco se è fermo |
| **Massimo**, **Dal massimo** | il valore più alto raggiunto e quanto manca per tornarci. **MAX** lo fa ripartire |
| **Incertezza** | il solo rumore statistico della media. La deriva termica di transverter e SDR si aggiunge |
| **Media** | *Rapida* (0,3 s) per muovere l'illuminatore, *Media* (1 s), *Lenta* (5 s) per le differenze piccole |

**GRANDE** avvia la misura, se è ferma, e mostra la lettura a **schermo intero**, da vedere a qualche metro mentre si muove la parabola: numero, tendenza, quanto
manca al massimo e una barra che si riempie. Quando si è sul massimo il fondo diventa **verde**. Esc o CHIUDI per tornare.

Per mettere l'**illuminatore nel fuoco**: puntare il Sole, premere GRANDE e cercare il massimo con la parabola. Poi **togliere la parabola
dal Sole**, spostare l'illuminatore di pochi millimetri, ripuntare e cercare di nuovo il massimo: se la lettura supera quello di prima la
posizione è migliore. **AZZERA IL MASSIMO**, il tasto verde, serve quando il massimo è falso, per esempio perché l'illuminatore ha visto le mani o
il terreno, che danno quasi lo stesso rumore del Sole.

> **Mai mettere mani o viso nel fuoco con la parabola puntata sul Sole**: un disco lucido vi concentra luce e calore.

Si misura una banda larga fino a 1,5 MHz (0,58 con l'RTL-SDR a 0,96 MS/s), mediando le potenze e non i dB. I segnali che
capitano nella banda si riconoscono e si scartano, e non spostano la lettura; se ne occupano troppa, una nota consiglia di cambiare
IF. Mentre si misura la scheda è in rosso, il satellite non si ascolta e l'ascolto automatico aspetta.

Con la scheda Misure aperta il pannello in basso a destra lascia il satellite e mostra **Sole e Luna**: azimut ed elevazione di adesso, i
prossimi orari di sorgere, punto più alto e tramonto, e dove puntare per il **cielo freddo**. Sono calcolati per il QTH delle
Impostazioni: misurando da un altro posto va cambiato. Valgono sempre per l'ora vera, anche se quella della mappa è stata spostata.

Spegnendo MISURA tornano il preset e il guadagno usati per i satelliti. Il **bias-tee** invece resta spento, perché la IF potrebbe
essere ancora collegata: se serve, si riaccende con STOP e START dell'SDR.

L'idea di questa pagina è del Noise Meter per tinySA di Ivan IZ0JNY.

### Misure: misura guidata

Confronta il rumore del **cielo freddo**, del **Sole** (o della **Luna**) e della **terra**, e ne ricava le prestazioni della stazione a
10 GHz. La parabola si muove a mano: il programma dice dove puntarla e aspetta.

> Valgono le precauzioni del Noise Meter. Inoltre una parabola lucida concentra sull'illuminatore anche la luce e il calore del
> Sole: non lasciarla puntata a lungo e **non mettere il viso o le mani nel fuoco**.

1. In **Guidata** scegliere **SOLE** o **LUNA**, la durata di ogni lettura e quante volte leggere la sorgente. Per il Sole bastano 2
   volte; per la Luna, che con 80 cm dà pochi decimi di dB, almeno 10.
2. Il livello dell'SDR si regola da solo alla partenza. Dalla prima lettura in poi **RF è bloccato**: cambiarlo renderebbe inutili le
   letture già fatte.
3. **AVVIA**. A ogni passo il programma dà azimut ed elevazione. Puntare, e premere **CONFERMA**: dopo 2 secondi, il tempo di
   togliere le mani, comincia la lettura. Un suono avvisa che è finita.
   Quando c'è da cercare il massimo sul Sole o sulla Luna la **lettura a schermo intero** si apre da sola: il fondo diventa verde
   sul massimo, e si conferma da lì, con il tasto grande o con Invio.
4. L'ordine è cielo, sorgente, cielo, … terra, cielo. Il cielo si rilegge ogni volta per togliere la deriva del guadagno.
5. L'ultimo passo, facoltativo, è il **fondo dell'SDR**: si stacca la IF e si misura il rumore del solo ricevitore, che poi si
   sottrae.

**RIPETI** butta l'ultima lettura e la rifà, **SALTA** passa oltre (terra e fondo), **FINE** calcola con le letture già fatte. Se il
livello si muove durante una lettura, il programma lo segnala: forse la parabola non era ferma.

| Risultato | Da dove viene |
|---|---|
| Sole / cielo, Terra / cielo | rapporti misurati, con l'incertezza |
| Ricevitore | temperatura e cifra di rumore, dal rapporto terra / cielo |
| Sistema | ricevitore più cielo e rumore raccolto dai lobi |
| G/T, Antenna | dal rapporto con il Sole e dal flusso solare; guadagno ed efficienza hanno bisogno anche della temperatura di sistema |
| *atteso* | quello che si avrebbe con i dati di TARATURA |

**TARATURA** raccoglie i dati della stazione: cifra di rumore del ricevitore (di tutta la catena, transverter e preamplificatore), perdite, diametro della parabola,
temperatura del terreno. Si possono inserire anche **dopo** la misura: ogni misura è salvata con le letture originali, e i risultati si
ricalcolano. Il flusso solare si scarica da solo dalla NOAA; senza rete si può scrivere a mano, o si aggiunge entro due giorni
riaprendo il programma collegati.

Le misure sono in `Documenti\GroundSat Misure`, una per file, con la tabella `misure.csv` che si apre in Excel (**CARTELLA**).

Per provare la procedura senza transverter scegliere la sorgente *Simulazione* in Impostazioni › SDR.

I risultati sono buoni quanto i dati: il flusso solare ha un'incertezza di qualche per cento, e il rumore raccolto dai lobi è una
stima. Edifici e alberi vicini alla direzione del cielo freddo lo scaldano e falsano tutto il resto.

### Segnale acustico di AOS

Con *Audio AOS* attivo (*Impostazioni › Stazione*) GroundSat suona un breve «plin plon» quando il
satellite seguito supera l'elevazione minima, sull'uscita audio dell'SDR. Non suona all'avvio con il
satellite già in vista, nei passaggi radenti che oscillano attorno alla soglia, né in tempo simulato.

---

## 14. Decoder e programmi esterni

![Scheda Decoder](img/pannello-decoder.png)

La scheda **Decoder** ricava i pacchetti dal segnale del satellite selezionato, senza programmi
esterni. I decoder integrati sono **AX.25 AFSK 1200** (APRS, packet 1200 bit/s), **AX.25 G3RUH 9600**
(packet 9600 bit/s in FSK/GMSK, il più usato dai CubeSat) e **BPSK 1200**, che riconosce insieme il
packet AX.25 in BPSK e la telemetria FUNcube (AO-40 FEC), **AFSK Text** per il testo ASCII senza protocollo (UO-11), **KISS AFSK 1200** e **KISS G3RUH 9600** per i dati grezzi, **CW** per i beacon in telegrafia e
**SSTV** per le immagini (la ISS, i CubeSat con fotocamera),
**FT4** per i QSO digitali sui transponder lineari, in ricezione e in trasmissione.

### Modulazioni e protocolli

![Quali combinazioni di modulazione e protocollo decodifica GroundSat](img/schema-decoder.svg)

Le prime tre colonne sono una dentro l'altra: l'APRS viaggia in pacchetti AX.25, e l'AX.25 usa le trame HDLC. *HDLC grezzo* sono i decoder KISS, che
mostrano i dati senza interpretarli. Bell 202 è l'AFSK con i toni del packet, 1200 e 2200 Hz. I Microsat come ITAMSAT ricevono in FSK Manchester e
trasmettono in BPSK: per ascoltarli basta il **BPSK 1200**. La telemetria FUNcube si legge in chiaro solo per AO-73; degli altri satelliti con lo stesso
codice si vedono i byte. La matrice vale per la versione 0.22.0.

<div style="break-before: page"></div>

### Uso

**Comandi, nella riga sotto le schede.**

| Comando | Funzione |
|---|---|
| **Decoder** | *Auto* sceglie il decoder dal modo SatNOGS del trasmettitore selezionato (AFSK, oppure FM a 1200 baud → AFSK 1200; FSK o GMSK a 9600 baud → G3RUH 9600; BPSK a 1200 baud → BPSK 1200; CW → CW; SSTV → SSTV; APRS → AFSK 1200, o G3RUH 9600 se il trasmettitore è a 9600 baud; per UO-11 AFSK → AFSK Text); *Auto · nessuno* se per quel modo non c'è ancora un decoder. Si può scegliere a mano un decoder: la scelta si ricorda per ogni trasmettitore. In fondo all'elenco i programmi esterni, come «Esterno · nome» |
| **Ingresso** | **SDR**: il canale del ricevitore SDR, già centrato sul downlink corretto per il Doppler e demodulato in FM (per BPSK e CW il canale complesso, senza demodulazione), indipendente dal modo e dal volume dell'audio; oppure una **scheda audio** (48 kHz), per esempio l'uscita dati della radio, l'audio USB per il BPSK o l'audio CW della radio |
| **ATTIVO** | accende e spegne il decoder; con un programma esterno diventa **APRI** |
| contatore | pacchetti ricevuti e scartati; con poco spazio si nasconde e si legge passando su **ATTIVO** |
| **CARTELLA** | apre la cartella del testo decodificato; con poco spazio si chiama **FILE** |

**Registro.** Ogni pacchetto è una riga: ora (locale o UTC come i passaggi), **OK** (controllo FCS corretto: le trame
con FCS errata non compaiono, sono solo contate fra le scartate), SNR in dB, testo in formato TNC2 (`SORGENTE>DESTINAZIONE,VIA:informazioni`).
I caratteri non stampabili compaiono come `<XX>`. Passando sopra una riga si leggono anche i byte
in esadecimale. Le trame che non sono UI di testo (APRS) hanno fra parentesi angolari il campo
controllo scomposto e il protocollo: per esempio `<I S4 R4 FlexNet>` è una trama dati di una
connessione, con N(S)=4 e N(R)=4, fra nodi FlexNet; `<RR R6 P>` è una conferma fino alla trama 5 con
richiesta di risposta (P nei comandi, F nelle risposte); poi `SABM`, `UA`, `DISC`, `DM`, `REJ` e gli
altri tipi di AX.25. Il contenuto compare come testo se è quasi tutto stampabile, altrimenti in esadecimale.

**Segnale.** Il diagramma a occhio mostra due periodi di bit con l'istante di decisione al centro:
verde con il clock agganciato, grigio mentre cerca il sincronismo. Con il decoder CW il
riquadro è diverso (vedi *Pannello CW*). Sotto: stato del sincronismo,
livello d'ingresso e SNR dell'ultimo pacchetto, misurato all'occhio del decisore. Con un segnale
pulito l'SNR arriva a circa 20 dB in AFSK 1200 e in BPSK 1200, e a 13–15 dB in G3RUH 9600: è il limite del
demodulatore, non del segnale. Sotto ancora è scomposto
l'**ultimo pacchetto**: sorgente, destinazione e percorso, ora, lunghezza e testo.

**Passaggio automatico.** All'AOS del satellite seguito la finestra passa da sola alla scheda Decoder,
dopo il LOS torna ai Passaggi; si disattiva in *Impostazioni › App*.

**Se non arriva nulla.** Al posto del registro vuoto c'è scritto il motivo: l'SDR sta seguendo un altro satellite per AUTO, oppure il satellite
scelto è sotto l'orizzonte. Il decoder ascolta quello che riceve l'SDR, non tutti i satelliti in vista.

**Testo salvato.** Tutto quello che si decodifica si aggiunge ai file di `Documenti\GroundSat Decodifiche` (**CARTELLA**), uno per tipo:

| File | Contenuto |
|---|---|
| `AX25.txt` | i pacchetti AX.25 con FCS corretta: AFSK 1200, G3RUH 9600 e BPSK 1200; anche quelli trasmessi dal terminale APRS |
| `FUNcube.txt` | la telemetria FUNcube |
| `CW.txt` | il testo in telegrafia, riga per riga, con la velocità |
| `AFSK-Text.txt` | il testo ASCII in AFSK, riga per riga |
| `KISS.txt` | le trame grezze dei decoder KISS; i byte sono senza la FCS |
| `FT4.txt` | i messaggi FT4, con DT e frequenza |
| `SSTV.txt` | l'elenco delle immagini ricevute, con il percorso del PNG |

Una riga per trama, con campi separati da tabulazioni: ora UTC, satellite, decoder, SNR, testo, byte in esadecimale. Si aprono con il Blocco
note o con Excel; finché Excel tiene aperto un file le righe nuove aspettano, e si scrivono quando lo si chiude. Un file cancellato o spostato ricomincia da capo alla prossima trama. Fino alla 0.17.1 c'era un file al giorno per tutti i
decoder in `%APPDATA%\GroundSat\pacchetti`: al primo avvio si copia nei file nuovi, e i vecchi restano.

**Come funziona il decoder AX.25 AFSK 1200.** Il segnale passa in un filtro passa-banda attorno a
1700 Hz, poi in due correlatori lunghi un bit per i toni mark (1200 Hz) e space (2200 Hz), ciascuno
normalizzato sul proprio inviluppo. Cinque decisori lavorano in parallelo con pesi diversi del tono
space, così la preenfasi o la deenfasi della radio non fanno perdere pacchetti; ognuno ha il proprio
anello di recupero del clock, la decodifica NRZI e il deframer HDLC (bit stuffing, controllo FCS
CRC-16). Un pacchetto ricevuto da più decisori compare una volta sola. Sensibilità misurata: 48 trame
su 50 con 8 dB di SNR in 3 kHz, tutte da 10 dB in su; nessuna trama falsa sul solo rumore.

**Terminale APRS.** Con il decoder **AX.25 AFSK 1200** la scheda diventa un terminale per i messaggi via digipeater: la ISS, SONATE-2 e gli
altri satelliti con APRS a 145,825 MHz. Non c'è un collegamento come nel packet «connected» né una sequenza automatica come nell'FT4: ogni
trama parte da sola, il satellite la ripete, e chi la sente risponde. Per questo GroundSat trasmette **solo quando si preme un tasto**.

| Comando | Effetto |
|---|---|
| **A** | destinatario: un nominativo, o CQ. Un clic su un messaggio dell'elenco lo scrive da solo |
| **Via** | digipeater del satellite: `DP0SNX` per SONATE-2, `ARISS` per la ISS e come punto di partenza per gli altri. Si ricorda per ogni satellite |
| **TESTO** | spento: messaggi in formato APRS, che i programmi APRS riconoscono. Acceso: testo semplice |
| riga del messaggio e **INVIA** (o Invio) | testo libero, al più 67 caratteri, senza accenti |
| sei tasti, o **F1–F6** | messaggi pronti: di serie CQ con il locatore, rapporto, R e rapporto, R73, 73, richiesta di ripetere |
| **POSIZIONE** | trasmette la posizione del QTH, che compare sulle mappe APRS |
| **LOG QSO** | scrive in `groundsat_aprs.adi` il QSO con la stazione in **A**: modo PKT, rapporti 599, locatore letto nei suoi messaggi |
| **TASTI…** | cambia nome e testo dei sei messaggi; `<LOC>` è il proprio locatore, `<MIO>` il proprio nominativo, `<A>` il destinatario |
| **HALT TX** | ferma subito |
| **Livello TX** | audio verso la radio: se è troppo alto il segnale distorce e il satellite non lo ripete |
| **SOLO QSO** | nell'elenco restano i CQ, i messaggi per sé e i propri |
| **SEGNALE** | torna al diagramma a occhio; **TERMINALE** riapre il terminale |

Nell'elenco, **A ME** in rosso è un messaggio per il proprio nominativo, **CQ** in verde una chiamata, **TX** in ambra quello che si è trasmesso,
**DIGI** in azzurro la propria trama riascoltata dal satellite, con i secondi dalla fine della trasmissione: è la conferma che è passata. Senza
DIGI, di solito, non l'ha sentita nessuno: si ripete a mano, senza insistere, perché il canale è di tutti. Prima di trasmettere GroundSat aspetta
che il canale sia libero, al più 3 secondi.

Un QSO tipico: `CQ JN45` · l'altro risponde `JN72 599` · `R JN45 599` · `R73` · `73 TU`.

PTT e uscita audio si scelgono in *Impostazioni › Radio*, gli stessi dell'FT4; la radio va in FM. A 145,825 MHz salita e discesa sono sulla
stessa frequenza, e una radio in **modo satellite** (TS-2000, IC-9700, Hamlib Main/Sub) non può tenerle insieme: in quel caso GroundSat non
trasmette finché CAT è acceso. Si spegne CAT, si mette la radio a mano su 145,825 MHz in FM e si usa RTS, DTR o VOX. In VHF il Doppler è al più
di 3,5 kHz. Con la sorgente **SIM** tutto è simulato: il satellite ripete e PA9XYZ risponde, senza PTT né audio.

**I decoder KISS.** Usano gli stessi modem dell'AX.25 (AFSK 1200 e G3RUH 9600) e le stesse trame HDLC con la FCS, ma non guardano che cosa
c'è dentro: come un TNC in modo KISS, danno i dati come sono arrivati. Servono per i satelliti che usano il modem del packet con un formato
proprio. Una trama quasi tutta stampabile si legge come testo; le altre come byte in esadecimale e, dopo una barra, gli stessi byte come
caratteri (un punto per quelli non stampabili). Si ricevono trame da 4 a 2048 byte, contro i 338 dei decoder AX.25. Anche i pacchetti AX.25
compaiono, con gli indirizzi non decodificati. Si scelgono a mano: *Auto* non li usa mai. Un satellite che non usa le trame HDLC resta fuori.

**Come funziona il decoder AFSK Text.** È il modo dei primi satelliti dell'Università del Surrey, UO-9 e UO-11: caratteri ASCII uno dopo
l'altro a 1200 bit/s, senza pacchetti né nominativi. Ogni carattere ha un bit di start, 7 bit di dati, la parità pari e due bit di stop (uno
solo va bene lo stesso); i toni sono 1200 e 2400 Hz, ma vanno bene anche quelli del packet (1200 e 2200 Hz). Due correlatori lunghi un bit misurano i toni; quale dei due sia l'«1» il decoder lo
trova da solo, provando entrambi i versi. Il testo comincia dopo sei caratteri validi di fila, così sul rumore e sul packet non esce nulla.
Ogni riga ricevuta è una riga del registro. Non c'è un controllo d'errore come la FCS, solo la parità: un carattere sbagliato compare come `·`
e la riga è segnata **~** invece di **OK**; due errori nello stesso carattere passano inosservati. Sensibilità misurata su segnali simulati, non
ancora su UO-11: tutte le righe giuste da 10 dB di SNR in 3 kHz, il 96 % a 8 dB, metà a 6 dB. I blocchi di dati binari non si decodificano.

**Come funziona il decoder AX.25 G3RUH 9600.** Il G3RUH è una FSK diretta: la banda base filtrata
modula in frequenza la portante (deviazione circa ±3 kHz), con i dati in NRZI e mescolati dallo
scrambler 1 + x¹² + x¹⁷. Il decoder lavora sull'uscita piatta del discriminatore FM: quello di
GroundSat con l'ingresso SDR (canale allargato a ±12 kHz), oppure l'uscita dati «9600» della radio con
l'ingresso da scheda audio; l'uscita altoparlante, con la deenfasi e il filtro audio, non va bene.
Un passa-basso a 0,75 × baud precede la soglia, che sta a metà fra il picco positivo e quello
negativo del segnale: un errore di frequenza residuo diventa una continua e non sposta la decisione.
Cinque decisori con soglie leggermente spostate lavorano in parallelo, ognuno con anello del clock
(con interpolazione fra i circa 5 campioni per bit), descrambler, NRZI e HDLC. La polarità del
discriminatore è indifferente. Sensibilità misurata: metà delle trame (circa 700 bit) a 8,7 dB di
Eb/N0, 47 su 50 a 11 dB; nessuna trama falsa sul solo rumore.

Molti CubeSat in GMSK 9600 non usano AX.25 ma un formato proprio (per esempio CSP): con quelli la
scelta automatica propone comunque il G3RUH, che però non trova trame.

**Come funziona il decoder BPSK 1200.** La BPSK ha la portante soppressa e i dati nella fase, quindi
serve un demodulatore coerente: dall'SDR arriva il canale complesso, già corretto per il Doppler,
senza discriminatore; dalla scheda audio arriva l'uscita USB della radio, con la portante attorno a
1500 Hz (un filtro complesso tiene solo le frequenze positive, poi si scende in banda base). Il
segnale si decima a circa 8 campioni per bit. Per agganciarsi, finché non c'è portante, una FFT del
segnale al quadrato cerca la riga a 2·Δf entro ±1500 Hz dal valore atteso: l'oscillatore parte da lì e
un anello di Costas del secondo ordine (banda circa 30 Hz) insegue la fase, anche con una deriva di 60 Hz/s.
Dopo un passa-basso a 0,8 × baud il ramo in fase va a un decisore con il clock interpolato e a due
catene in parallelo: NRZI + HDLC (l'AX.25 BPSK classico) e descrambler G3RUH + NRZI + HDLC (le
varianti «BPSK G3RUH»); l'ambiguità di 180° del Costas non conta, perché NRZI e scrambler la
assorbono. Sensibilità misurata in AX.25: metà delle trame a 8 dB di Eb/N0, 48 su 50 a 10 dB, tutte a 11 dB.

**Telemetria FUNcube (AO-40 FEC).** Sugli stessi simboli, in parallelo alle catene AX.25, lavora il
decodificatore della telemetria FUNcube (AO-73, UKube-1/FUNcube-2, JY1SAT e gli altri con lo stesso
formato), scritto da zero dalla specifica di Phil Karn KA9Q. La modulazione è DBPSK a 1200 bit/s,
continua: ogni simbolo è il prodotto di due decisioni successive del ramo in fase (stessa fase = 1),
con il suo valore soffice. Una trama è di 5200 simboli (4,3 s): 256 byte di dati in due parole
Reed-Solomon (160,128) intercalate, uno scrambler CCSDS, un codice convoluzionale r = 1/2, K = 7
(171/133 ottale) e un interleaver 80 × 65 la cui prima riga è il sincronismo di 65 bit, sparso un
bit ogni 80 simboli. A ogni simbolo il decoder controlla il sincronismo sugli ultimi 5200: con almeno
57 bit su 65 giusti (in una delle due polarità) toglie l'interleaver, decodifica con un Viterbi a
decisioni soffici, toglie lo scrambler e corregge con il Reed-Solomon fino a 16 byte errati per
parola. Per il FUNcube-1 (AO-73) la riga del registro comincia con `[FUNcube-1 · WO3 · RS n corr.]` (tipo
di trama e byte corretti dal Reed-Solomon) e segue la telemetria in chiaro: tensione e temperatura della
batteria, corrente dei pannelli e consumo, potenza e temperatura del PA, eclisse e *safe mode*. Il suggerimento
sulla riga dà tutti i valori: tensioni dei pannelli, temperature delle facce, bus, correnti di RX e TX,
riavvii e comandi. WO sono le trame con i dati dell'orbita intera, HR quelle ad alta risoluzione, FM i messaggi di
testo; di WO e HR si legge per ora la sola parte in tempo reale. Formato e calibrazioni sono quelli pubblicati da
AMSAT-UK. Gli altri satelliti della famiglia hanno campi diversi: la riga comincia con
`[FUNcube AO-40 FEC · 256 byte · RS n corr.]` e segue la trama in esadecimale. Sensibilità misurata: metà delle trame a circa 2 dB di Es/N0 per simbolo di
canale (circa 6 dB di Eb/N0 per bit d'informazione), 19 su 20 a 4 dB: il codice correttore guadagna
circa 2 dB sull'AX.25. Durante la telemetria FUNcube i dati casuali formano ogni tanto dei falsi flag
HDLC: quelle non sono contate fra le trame AX.25 scartate.

![Scheda Decoder con l'FT4, durante un QSO simulato](img/pannello-ft4.png)

**FT4.** Con il decoder FT4 la scheda cambia aspetto. A sinistra i messaggi come in WSJT-X, con una linea fra un
periodo e l'altro: ora d'inizio del periodo, SNR in 2500 Hz, **DT** (ritardo in secondi rispetto all'inizio nominale),
frequenza audio, testo. I CQ sono in verde, i messaggi con il proprio nominativo in rosso. A destra la **cascata** audio
da 0 a 3000 Hz (le linee verdi segnano l'inizio dei periodi), l'avanzamento del periodo e i tasti:

| Tasto | Funzione |
|---|---|
| **MONITOR** | ascolto acceso o spento, lo stesso di ATTIVO |
| **ERASE** | cancella i messaggi dallo schermo; il registro su disco resta |
| **DECODE** | ridecodifica l'ultimo periodo con più passate: escono solo i messaggi nuovi (tutti, dopo ERASE) |
| **SOLO CQ** | mostra solo i CQ e le chiamate al proprio nominativo |

I colori seguono da soli il rumore, quindi non cambiano con il volume in ingresso: il livello vero è il numero in dB sopra la
cascata. La **rotella** sulla cascata rende il fondo più scuro (indietro) o più chiaro (avanti); la scelta si ricorda.

Un clic sulla cascata, o su un messaggio, sposta il segno **Rx** su quella frequenza (è solo un riferimento: si decodifica
sempre tutta la banda). Dall'SDR mettere il modo **USB** e il cursore sulla frequenza di chiamata: l'audio è quello sopra
il cursore; in **LSB** quello sotto. L'**orologio del PC** deve essere giusto entro mezzo secondo: se tutte le stazioni
hanno lo stesso DT, è l'orologio a essere sbagliato.

**Trasmettere in FT4.** Prima, in *Impostazioni › Radio › Trasmissione FT4 e APRS*, si scelgono il PTT e l'uscita audio verso la
radio (di solito il suo codec USB); servono anche il nominativo e il QTH. I comandi stanno sotto la cascata:

| Comando | Funzione |
|---|---|
| **messaggio** | il prossimo da trasmettere: avanza da solo, oppure si sceglie dall'elenco. L'ultimo, il CQ, chiude il QSO in corso |
| **1° / 2°** | periodo di trasmissione: 1° dai secondi 0, 15, 30, 45; 2° dai secondi 7,5, 22,5, 37,5, 52,5 |
| **cursore** | livello dell'audio verso la radio, da −40 a 0 dB; si regola anche mentre trasmette |
| **ENABLE TX** | trasmette nel proprio periodo e porta avanti il QSO. Verde: pronto; rosso: in aria. Spegnendolo, il messaggio in corso arriva in fondo |
| **HALT TX** | ferma subito la trasmissione |
| **TUNE** | portante per regolare il livello, al massimo 8 s |
| **LOG QSO** | mette a log il QSO, scambiati i rapporti; a QSO completato succede da solo |

- **Rispondere**: doppio clic sul messaggio di una stazione. GroundSat sceglie il periodo opposto al suo e trasmette.
- **Chiamare**: messaggio CQ e ENABLE TX. Al primo che risponde si continua da soli: rapporto, RR73.
- **Frequenza di trasmissione**: la staffa rossa sulla cascata; si sposta con Maiusc+clic o con il tasto destro. Rispondendo
  non cambia.
- I propri messaggi compaiono in arancio fra quelli ricevuti.

ENABLE TX si spegne da solo a QSO finito, dopo 5 minuti di CQ o 8 trasmissioni dello stesso messaggio senza risposta, e se
la stazione chiamata risponde a un altro. Ogni trasmissione è limitata a 7 secondi. Con il PTT via CAT servono il tasto CAT
acceso, un trasmettitore con uplink e il satellite sopra l'orizzonte; con RTS, DTR o VOX questi controlli non ci sono, e la
frequenza è quella della radio. Con **TERRA** acceso il PTT via CAT è bloccato, perché la radio è sul satellite. Se il PC si blocca con il PTT via CAT acceso la radio può restare in trasmissione: conviene
attivare anche il suo limite di tempo (TOT). La trasmissione va sempre sorvegliata dall'operatore.

La prima volta: carico fittizio, TUNE, e il cursore al livello massimo a cui l'ALC non interviene. Su un transponder
lineare usare la potenza minima: il segnale FT4 è continuo. Con la sorgente **SIM** tutto è simulato, senza PTT né audio, e
una stazione finta risponde: serve per imparare i comandi.

Non si possono usare come proprio nominativo quelli con prefisso o suffisso aggiunto (PJ4/K1ABC).


Il decoder cerca i segnali nello spettro medio del periodo e con i quattro sincronismi di Costas, somma in coerenza fino a
4 simboli, corregge gli errori con il codice LDPC (174,91) e controlla il CRC a 14 bit; poi sottrae i segnali letti e
ricomincia, fino a tre volte. A −16 dB legge 35 messaggi su 36, a −17 dB 31, a −18 dB 14 (jt9 di WSJT-X sugli stessi file:
36, 32, 18).

**Pannello CW.** A sinistra **tutto il testo di seguito**, senza ora, OK e dB, con in coda in verde quello che sta arrivando
(punti e linee della lettera ancora incompleta compresi): scorre da solo finché si è in fondo, e si può selezionare e copiare.

![Pannello del decoder CW](img/pannello-cw.png)

A destra, sullo stesso asse dei tempi (circa 5 s, il più recente a destra), così ogni punto e ogni linea sta sotto la sua onda:

- sopra, l'**onda quadra**: l'inviluppo della nota con la soglia tratteggiata; verde quando la nota è agganciata, grigia
  mentre il decoder cerca;
- sotto, la **cascata a scorrimento orizzontale** della banda in cui il decoder cerca la nota. La scala è la
  **nota che si sente**: in CW 700 Hz con il segnale esattamente sul cursore (linea arancio tratteggiata), ±800 Hz attorno;
  in USB e LSB da −300 a 2700 Hz, con il cursore a zero. Con la scheda audio da 400 a 1400 Hz. Il triangolo arancio a destra è la nota seguita. Un segnale che non si
  vede qui è fuori dalla portata del decoder: spostare il cursore (con la rotella, §13).

Di fianco **Velocità**, **Nota** (quella che si sente), **SNR** (tono sul rumore nel filtro di 80 Hz) e **Livello** d'ingresso, aggiornati di
continuo; quando la nota manca restano gli ultimi valori, in grigio.

**Come funziona il decoder CW.** Il segnale scende in banda base a circa 4000 campioni/s: dall'SDR il
canale complesso, con la nota cercata **dove la si ascolta** secondo il modo scelto per l'SDR (USB: da
300 Hz sotto a 2700 Hz sopra il cursore; LSB: il contrario; CW e FM: entro ±800 Hz), dalla scheda audio la nota della radio
in CW o USB fra 400 e 1400 Hz. Ogni 0,25 s una FFT dell'ultimo secondo (risoluzione 1 Hz) cerca la
nota, in tutto il campo finché non c'è e poi entro ±40 Hz da quella seguita, così segue il Doppler
residuo (provato con 15 Hz/s). Un oscillatore porta la nota a zero, un passa-basso a 40 Hz (banda
80 Hz) la isola e l'inviluppo si legge a 500 campioni/s, con un secondo di ritardo: quando la nota si
aggancia, anche il primo secondo di manipolazione è ancora da decodificare. Livello del tono e del
rumore sono seguiti separatamente, la soglia sta a metà con un po' di isteresi e le transizioni più
corte di un quarto di punto non contano. La velocità si adatta da sola: le durate dei segni si dividono
in punti e linee, e il punto stimato si media con le pause dentro le lettere (il filtro accorcia i
primi e allunga le seconde della stessa quantità); provato da 12 a 40 wpm e con tempi irregolari del
±20 %, come un tasto a mano. Una pausa di 1,5 s (o 60 caratteri) chiude la riga del registro, che si
ridecodifica tutta con la velocità stimata alla fine: anche le prime lettere, lette quando la velocità
non era ancora nota, escono giuste. Il registro su disco resta riga per riga, con ora, SNR e velocità (`[20 wpm]`);
`*` è un carattere non riconosciuto; i segnali di servizio senza carattere proprio compaiono come
`<SK>`, `<HH>`, `<SN>` (AR è `+`, BT è `=`, KN è `(`). Sensibilità misurata a 20 wpm: 5 % di caratteri
sbagliati con 4 dB di SNR in 500 Hz (circa −3 dB in 2,5 kHz), sotto l'1 % da 6 dB. Una riga si scarta
se i tempi sono troppo irregolari per essere CW (una portante che sfarfalla per QSB rapido o disturbi
dà segni e pause sparsi, non raggruppati attorno a 1 e 3 punti) o se più di metà dei caratteri non è
riconosciuta: sul solo rumore non esce testo, e le righe scartate non contano fra gli «scartati».

**Come funziona il decoder SSTV.** Modi riconosciuti dal codice VIS: **PD50, PD90, PD120, PD160,
PD180, PD240, PD290** (la ISS trasmette in PD120 e PD180), **Martin M1, M2**, **Scottie S1, S2, DX**,
**Robot 36, 72**. L'audio (dall'SDR il discriminatore FM, dalla scheda audio la radio in FM) scende in
banda base attorno a 1700 Hz a 12 kHz di campionamento; due discriminatori a quadratura, con filtro di
±1500 e ±1000 Hz, ne danno la frequenza istantanea. Il VIS (leader a 1900 Hz, bit a 1100/1300 Hz con
parità) dice il modo, l'istante d'inizio e il rumore: con meno di 28 dB di SNR video i pixel si leggono
dal discriminatore stretto (3,5 dB di rumore in meno, a scapito di un po' di dettaglio). Per ogni riga si
cerca il fronte del sincronismo a 1200 Hz; una retta ai minimi quadrati sui fronti trovati dà fase e
periodo reali delle righe: corregge l'inclinazione dovuta al clock del trasmettitore (provato con
±500 ppm) e copre i sincronismi persi nel rumore. Ogni pixel è la media della frequenza nel suo
intervallo. L'immagine si disegna riga per riga **a sinistra**, mentre il riquadro
dell'ultimo pacchetto diventa **IN RICEZIONE · PD120**, con **Modo**, **Righe** ricevute, **SNR** video e secondi
trascorsi (a immagine finita **ULTIMA IMMAGINE**, con gli stessi campi al posto di Da, A · via e Byte dell'AX.25); il riquadro
SEGNALE mostra la frequenza istantanea (1100…2300 Hz dal basso in alto). Finita l'immagine la si
ridisegna con la retta finale e la si salva in PNG nella cartella **Immagini\GroundSat SSTV**
(modificabile in Impostazioni › App › Decoder › Immagini SSTV), con nome `AAAA-MM-GG_hhmmss_satellite_modo.png`
(data e ora UTC della fine ricezione); il registro di testo dei pacchetti ne annota il percorso. Al posto
del registro, accanto all'immagine in arrivo, ci sono le **miniature delle ultime 9 immagini** della
cartella (3 × 3, la più recente in alto a sinistra, anche di sessioni precedenti). SNR video: escursione
nero-bianco di 800 Hz sul rumore di frequenza nei sincronismi (40 dB con un segnale pulito). Un clic su
una miniatura apre quel PNG, un clic sull'immagine grande l'ultimo salvato. Se il segnale si perde per 20
righe l'immagine si chiude con le righe ricevute (almeno 16). Misure in PD120 con rumore bianco: PSNR 19 dB con 15 dB di SNR in 3 kHz, 14,5 dB con
10 dB (immagine ancora leggibile).

**Parametri SSTV.** Con il decoder SSTV, sopra l'immagine c'è una barra di parametri, sul modello di
MMSSTV; le scelte si ricordano.

| Parametro | Effetto |
|---|---|
| **Modo** | **Auto (VIS)**: il modo si legge dal VIS all'inizio della trasmissione, e senza VIS non parte nulla. Con un **modo scelto a mano** l'immagine parte anche senza VIS, appena arrivano 4 sincronismi consecutivi alla cadenza di riga di quel modo: serve per agganciare una trasmissione già cominciata (le righe prima sono perse; l'immagine salvata ha solo quelle ricevute). Un VIS ricevuto vale comunque. Per la ISS conviene **PD120** (o PD180 quando l'evento lo annuncia) |
| **Filtro** | Da quale discriminatore si leggono i pixel. **Largo** (±1500 Hz): tutto il dettaglio, per segnali forti. **Stretto** (±1000 Hz): 3,5 dB di rumore in meno, un po' meno nitido. **Auto**: stretto se l'SNR video misurato all'inizio dell'immagine è sotto 28 dB. Si può cambiare a immagine in corso: le righe successive usano il nuovo filtro |
| **ANTI-SLANT** | Acceso (verde): il periodo di riga si misura sui sincronismi e l'immagine resta dritta anche con il clock del trasmettitore fuori di qualche centinaio di ppm. Spento: periodo nominale del modo (a 500 ppm un'immagine PD120 esce storta e illeggibile) |
| **SALVA ORA** | Chiude subito l'immagine in ricezione e la salva con le righe arrivate (almeno 16), per esempio quando il satellite sta per tramontare |

Il registro a video mostra solo le righe del decoder in uso: passando ad SSTV il registro lascia il
posto alle miniature, e le righe APRS tornano ripassando ad AX.25 (il registro su disco le ha tutte); il
contatore a destra di ATTIVO conta le immagini.

**Satellite di prova APRS 144.800.** Nell'elenco dei satelliti c'è **APRS 144.800 (prova)**, NORAD
330144: un satellite geostazionario fittizio, rifatto a ogni avvio sopra la longitudine del QTH (circa
38° di elevazione verso Sud dall'Italia, Doppler nullo, sempre in vista). Il suo trasmettitore è la
frequenza APRS terrestre, 144,800 MHz in FM: serve a provare il decoder AFSK 1200 e tutta la catena
(SDR o radio, Doppler, CAT, scheda Decoder) con il traffico APRS locale, quando non passa nessun
satellite. Al primo avvio entra fra i preferiti; si può togliere come gli altri.

### Programmi esterni

Per i modi non ancora integrati il selettore Decoder elenca i programmi esterni configurati in
*Impostazioni › App*. Scelto un programma, il tasto **APRI** lo avvia; finché è in esecuzione un
nuovo clic ne porta avanti la finestra invece di aprirne un'altra copia. Chiudendo GroundSat i
programmi aperti restano aperti. L'audio arriva loro da un cavo audio virtuale scelto come *Uscita
audio* in *Impostazioni › SDR*, oppure dalla scheda audio della radio.

![Impostazioni App](img/imp-app.png)

**Riga di comando.** Si scrive come nei collegamenti di Windows: percorso del programma (fra
virgolette se contiene spazi) seguito dagli argomenti. Vanno bene anche file `.bat`, `.cmd`, `.py` e
`.lnk`. Negli argomenti questi segnaposto diventano il satellite e il trasmettitore selezionati:

| Segnaposto | Valore | Esempio |
|---|---|---|
| `{sat}` | nome del satellite | `JAS-2 (FO-29)` |
| `{norad}` | numero NORAD | `24278` |
| `{freq}` | downlink nominale in Hz | `435850000` |
| `{modo}` | modo del trasmettitore (SatNOGS) | `USB` |

Il nome del satellite contiene spazi: scriverlo fra virgolette, per esempio
`"C:\Decoder\dec.exe" --sat "{sat}" --freq {freq}`.

Con TERRA acceso `{freq}` e `{modo}` sono quelli ascoltati, `{sat}` e `{norad}` restano vuoti.

Al primo avvio GroundSat cerca da solo **WSJT-X** (FT4), **MMSSTV** (SSTV), **Direwolf** e
**SoundModem** (AX.25) nelle cartelle d'installazione abituali. Una riga vuota non compare nel
selettore.

---

## 15. Server per altri programmi

![Impostazioni Rete](img/imp-rete.png)

GroundSat può fare da «radio» e da «rotore» per altri programmi:

| Server | Porta | Uso |
|---|---|---|
| **rigctld** (Hamlib NET rigctl) | 4532 | SDR++, SDR Console, WSJT-X… leggono la frequenza RX già corretta per il Doppler; sintonizzando scelgono dove ascoltare nel transponder (come la manopola) |
| **rotctld** (Hamlib NET rotctl) | 4533 | Gpredict, Look4Sat… leggono e muovono il rotore di GroundSat (un movimento da fuori spegne TRACK) |
| **UDP come PstRotator** | 12000 (risposte 12001) | i programmi che comandano PstRotator comandano il rotore di GroundSat: AZIMUTH, ELEVATION, STOP, PARK, TRACK, AZ?, EL?, MODE? |

I server sono **spenti di predefinito**. *Accesso: solo da questo PC* li limita a 127.0.0.1; spento,
sono raggiungibili dalla rete locale (Windows può chiedere il permesso del firewall). La
**trasmissione (PTT) e l'uplink non si comandano da fuori**.

---

## 16. Impostazioni, scheda per scheda

Le impostazioni si applicano con **Salva**; **Annulla** le scarta. Radio, rotore, server e SDR
ripartono subito con i nuovi valori.

### Stazione

![Stazione](img/imp-stazione.png)

| Campo | Significato |
|---|---|
| Nominativo | scritto sulla mappa accanto al QTH |
| Locatore | Maidenhead a 6 caratteri; aggiorna latitudine e longitudine |
| Latitudine, longitudine | gradi decimali, Nord ed Est positivi |
| Quota | metri sul livello del mare |
| Elevazione minima | soglia per «in vista», per i passaggi e per l'AOS (0–60°) |
| Aggiorna TLE dopo | ore dopo le quali TLE e trasmettitori si riscaricano all'avvio |
| Passaggi e grafico in | ora locale o UTC (l'orologio mostra sempre entrambe) |
| Audio AOS | segnale acustico all'AOS; **Prova** lo fa sentire sull'uscita audio scelta nella scheda SDR |

### Satelliti

![Satelliti](img/imp-satelliti.png)

Elenco di tutti i satelliti del catalogo (in alto il numero dei preferiti e il totale). La spunta
rende un satellite **preferito**; la riga selezionata diventa il satellite seguito. **★ Preferiti**
mostra solo i preferiti; la casella di ricerca filtra per nome o numero NORAD. **Aggiorna TLE**
scarica i TLE da CelesTrak (gruppi amateur, cubesat, weather, stations) e da SatNOGS, in tutto oltre
1700 satelliti, e i trasmettitori da SatNOGS;
**Trasmettitori** apre il file dell'utente (§17).

**AMSAT** mostra solo i satelliti sentiti negli ultimi tre giorni, secondo le segnalazioni su status.amsat.org: un buon punto di partenza per
scegliere i preferiti. Accanto a ogni satellite c'è il numero delle segnalazioni, con gli stessi simboli della tabella dei passaggi.

**Consigliati** mostra una sessantina di satelliti che vale la pena seguire: ripetitori FM, transponder lineari, digipeater, SSTV e
telemetria. L'elenco è quello di **OscarWatch**, curato da Peter Goodhall MM9SQL, copiato l'1/1/2027: si aggiorna con le versioni di
GroundSat. GroundSat vi aggiunge **ITAMSAT (IO-26)**. Al primo avvio 46 entrano fra i **preferiti**, una volta
sola: quelli tolti non tornano. Restano fuori, ma nell'elenco, i nove TEVEL2, quelli con le sole immagini SSDV a 9k6 e QO-100,
geostazionario. **★ Aggiungi ai preferiti** aggiunge
tutti quelli che mancano, **Togli gli aggiunti** toglie solo quelli e lascia i propri; come ogni
spunta valgono con **Salva**. Con tanti preferiti mappa e passaggi si affollano, e Auto salva l'immagine di tutti, anche senza segnale: può
convenire toglierne. Essere nell'elenco non garantisce che un satellite trasmetta adesso.

### Rotore

![Rotore](img/imp-rotore.png)

| Campo | Significato |
|---|---|
| Collegamento attivo | abilita il rotore |
| Controller | GS-232 su seriale, oppure PstRotator (UDP Control) |
| Porta, velocità | porta COM; la velocità è irrilevante sulle porte USB CDC come l'ARCO |
| PstRotator (host : porta) | PC dove gira PstRotator e porta UDP Control (12000); in PstRotator attivare *Setup › UDP Control* |
| Elevazione | il rotore muove anche l'elevazione (ERC-M, G-5500: comandi `W`/`C2`); spento per i rotori solo azimut (comandi `M`/`C`) |
| Fine corsa azimut | 360, o fino a 450 con la sovrapposizione oltre il Nord |
| Tolleranza | errore oltre il quale il rotore si muove (0,5–20°) |
| Anticipo sull'AOS | minuti prima dell'AOS in cui, con TRACK, si va sull'azimut di levata |
| Parcheggio AZ / EL | posizione del tasto PARK |

### Radio

![Radio, parte alta](img/imp-radio-hamlib.png) ![Radio, parte bassa](img/imp-radio-doppler.png)

| Campo | Significato |
|---|---|
| Collegamento attivo | abilita il CAT (che poi si accende con il tasto CAT) |
| Radio | IC-7000, TS-2000, IC-9700 o Hamlib (rigctld) |
| Porta, velocità | porta COM e velocità impostate nella radio (CI-V, menu PC) |
| Indirizzo CI-V | solo Icom, esadecimale: 70 per l'IC-7000, A2 per l'IC-9700; per Hamlib facoltativo |
| Riquadro HAMLIB | vedi §11 |
| Passo | variazione minima prima di riscrivere le frequenze (10 Hz per SSB/CW) |
| Manopola | la manopola dell'RX sceglie il punto del transponder |
| Modi | imposta USB/LSB/FM/CW al cambio di trasmettitore |
| Passo TX IC-7000 | passo più largo per il VFO B dell'IC-7000 |
| PTT (trasmissione FT4 e APRS) | CAT, RTS o DTR di una porta seriale, oppure VOX (§14) |
| Audio verso la radio | uscita audio per FT4 e APRS; con «Nessuna» non si trasmette. Se la scheda scelta manca GroundSat non ne usa un'altra |

La scheda scorre: le ultime righe e il testo d'aiuto si vedono con la rotella.

### Rete

Vedi §15.

### SDR

![SDR](img/imp-sdr.png)

| Campo | Significato |
|---|---|
| Sorgente | Airspy R2 / Mini, RTL-SDR oppure Simulazione |
| Campioni I/Q | R2: 2,5 o 10 MS/s; Mini: 3 o 6 MS/s. Per un satellite basta la più bassa; con 10 la FINESTRA della scheda Auto copre 435–438 MHz. RTL-SDR: 2,4, 1,92 o 0,96 MS/s |
| Preset di guadagno | solo Airspy: *Linearity* con segnali forti vicini, *Sensitivity* per il minimo rumore. Con l'RTL-SDR il cursore RF va dal minimo al massimo guadagno del tuner |
| Bias-tee | 4,5 V sul connettore d'antenna, solo per alimentare un LNA. RTL-SDR: solo le chiavette che ce l'hanno (RTL-SDR Blog) |
| Uscita audio | scheda su cui suona l'audio demodulato e il segnale di AOS |

### App

In alto la casella del passaggio automatico alla scheda Decoder all'AOS; sotto i **programmi
esterni** (nome e riga di comando). Vedi §14.

### Info

![Info](img/imp-info.png)

Versione, autore, licenza e crediti dei dati e delle librerie usate.

---

## 17. File e cartelle

| File | Contenuto |
|---|---|
| `%APPDATA%\GroundSat\settings.json` | tutte le impostazioni, compresa la vista della mappa e le scelte per trasmettitore |
| `%APPDATA%\GroundSat\transmitters-user.json` | trasmettitori dell'utente: aggiunte e correzioni al database SatNOGS, nello stesso formato; si apre con *Impostazioni › Satelliti › Trasmettitori* e si rilegge con *Aggiorna TLE* o al riavvio |
| `%APPDATA%\GroundSat\tle.txt`, `transmitters.json` | copie locali di TLE e trasmettitori SatNOGS, usate anche senza rete |
| `%APPDATA%\GroundSat\errore.txt` | c'è solo se il programma si è chiuso per un errore: dice quale, e va mandato a chi lo corregge |
| `%APPDATA%\GroundSat\amsat.json` | ultime segnalazioni scaricate da status.amsat.org, senza i nominativi di chi le ha mandate |
| `Documenti\GroundSat Decodifiche\*.txt` | testo decodificato, un file per tipo di decoder (§14); la cartella si cambia con `DecodeFolder` in `settings.json`, a programma chiuso |
| `%APPDATA%\GroundSat\groundsat_ft4.adi` | log ADIF dei QSO in FT4, da importare nel proprio programma di log. Satellite e frequenze ci sono solo se il satellite scelto era in vista |
| `%APPDATA%\GroundSat\groundsat_aprs.adi` | log ADIF dei QSO fatti con il terminale APRS |
| `Immagini\GroundSat Passaggi\*_auto.png`, `*_auto.json`, `*_auto_audio.wav` | passaggi dell'ascolto automatico (§13); la cartella si cambia con `AutoFolder` in `settings.json`, a programma chiuso |
| `Documenti\GroundSat Registrazioni\*.wav`, `*.json` | registrazioni del canale SDR (§13); la cartella si cambia con `RecordFolder` in `settings.json`, a programma chiuso |
| `%APPDATA%\GroundSat\save-error.txt` | compare solo se le impostazioni non si sono potute salvare |

Al primo avvio senza copia propria dei trasmettitori, GroundSat usa quella di SkyRoof se presente.

---

## 18. Problemi frequenti

| Sintomo | Causa e rimedio |
|---|---|
| Tasto **CAT** rosso | la radio non risponde: controllare porta, velocità, indirizzo CI-V, che nessun altro programma tenga aperta la porta |
| La radio salta fra VFO durante la trasmissione (IC-7000) | normale in split: il VFO B si riscrive solo a passi di *Passo TX*; non si tocca mentre si trasmette |
| Hamlib: «rigctld non trovato» | installare Hamlib o indicare `rigctld.exe` con *Sfoglia* (va bene anche quello di WSJT-X) |
| Hamlib: «rigctld non risponde» | `rigctld` è partito ma non riesce a parlare con la radio: controllare che radio e interfaccia siano accese e che porta COM, velocità e modello siano giusti |
| Hamlib: «rigctld non apre la porta» | `rigctld` non ha aperto la sua porta TCP entro 6 secondi; non dipende dalla radio. Fino alla 0.8.11 poteva comparire anche solo perché il PC era molto occupato: aggiornare GroundSat |
| Hamlib Main/Sub rifiutato | la radio non ha il modo satellite in Hamlib: usare *Split VFO A/B* |
| Rotore fermo con TRACK acceso | il satellite è sotto l'orizzonte e manca più dell'*Anticipo* all'AOS, oppure l'errore è sotto la *Tolleranza* |
| SDR: «manca il driver WinUSB» | installare il driver della chiavetta RTL-SDR con Zadig (*Bulk-In, Interface 0*) |
| SDR: «chiavetta già in uso» | chiudere SDR# o l'altro programma che la sta usando |
| SDR: «airspy.dll non trovata» | copiare `airspy.dll` accanto a `GroundSat.exe` |
| Nessun audio dall'SDR | AF a zero, oppure uscita audio sbagliata (*Impostazioni › SDR*); la predefinita di Windows può essere il codec della radio |
| Il segnale non è sotto il cursore | tarare il **Clock** in ppm su un segnale noto; controllare che DOPPLER sia acceso |
| Server non avviati | la porta è già usata da un altro programma (es. un altro rigctld sulla 4532): cambiarla in *Impostazioni › Rete* |
| TLE vecchi | *Impostazioni › Satelliti › Aggiorna TLE*; senza rete si usa la copia locale |
| Identifica: nessun candidato | la frequenza va scritta come letta, senza togliere il Doppler; controllare l'ora (locale o UTC) e l'età dei TLE. Il satellite può anche non essere noto a SatNOGS |
| Decoder: «Auto · nessuno» | per il modo del trasmettitore non c'è ancora un decoder integrato: sceglierne uno a mano o usare un programma esterno |
| G3RUH 9600 dalla scheda audio: nessun pacchetto | serve l'uscita dati 9600 della radio (discriminatore senza deenfasi), non quella dell'altoparlante; la radio in FM larga |
| SSTV: nessuna immagine | in Auto serve il VIS all'inizio: per un'immagine presa a metà scegliere il modo a mano (Modo › PD120 per la ISS); dalla scheda audio la radio in FM con l'audio non filtrato (niente filtri stretti o deenfasi esagerata) |
| CW dall'SDR: niente testo | nella cascata il segnale deve cadere nella zona ascoltata: in USB da 300 Hz sotto a 2700 Hz sopra il cursore, in CW entro 800 Hz. La cascata del pannello CW (§14) mostra proprio quella zona; finché non c'è una nota l'onda quadra resta piatta e grigia |
| FT4: nessun messaggio | orologio del PC (entro mezzo secondo), modo USB con il cursore sotto i segnali, traccia visibile nella cascata a destra; dalla scheda audio la radio in USB con filtro largo |
| FT4: ENABLE TX non resta acceso | sopra la cascata compare il motivo per 8 secondi (uscita audio non scelta, CAT spento, nessun uplink, satellite sotto l'orizzonte…) |
| FT4: la porta del PTT è occupata | RTS e DTR vogliono una porta diversa da quella del CAT, non usata da altri programmi |
| CW dalla scheda audio: niente testo | la nota deve stare fra 400 e 1400 Hz (pitch della radio); il riquadro SEGNALE dice se la nota è agganciata |
| BPSK 1200 dalla scheda audio: nessun pacchetto | la radio in USB, il segnale fra circa 700 e 2300 Hz d'audio; per la FUNcube serve il segnale continuo per almeno 5 s (una trama intera) |
| Decoder acceso ma nessun pacchetto | controllare che la cascata SDR sia aperta (ingresso SDR) e che DOPPLER sia acceso; con la scheda audio, il livello d'ingresso (accanto al diagramma a occhio) |
| Le etichette dei comandi SDR non si vedono | la finestra è stretta: allargarla, oppure leggere i suggerimenti passando sopra i comandi |

---

## 19. Licenza e crediti

GroundSat è software libero, distribuito con licenza **GNU Affero General Public License v3.0 o
successiva**. Sorgenti: <https://github.com/azagni/GroundSat>. Per il codice di identificazione dei satelliti, Doppler sulla
cascata e identificazione multipla valgono i termini aggiuntivi di [NOTICE.md](../../NOTICE.md): conservare l'indicazione
dell'autore e segnalare le versioni modificate.

- SGP4/SDP4: porting del codice di David Vallado (AIAA 2006-6753), verificato sui 33 casi ufficiali.
- TLE: CelesTrak (T.S. Kelso) e SatNOGS. Trasmettitori: database SatNOGS (Libre Space Foundation, CC BY-SA 4.0).
- Foto della Terra: NASA Earth Observatory, Blue Marble e Black Marble.
- Tabelle del protocollo FT4: ft8_lib di Kārlis Goba (MIT).
- Interfaccia: Avalonia UI (MIT). Audio: NAudio. Airspy: libairspy (BSD). RTL-SDR: librtlsdr (GPL-2.0 o successiva). Hamlib (LGPL), usato come
  programma esterno.

Dettagli completi in [CREDITS.md](../../CREDITS.md).
