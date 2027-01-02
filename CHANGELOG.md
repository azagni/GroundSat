# Changelog

## 0.22.1 — 2/1/2027

- Corretta la chiusura all'avvio quando il programma riparte con la scheda **Decoder** aperta: il diagramma a occhio si disegnava prima di avere
  una dimensione.
- Se il programma si chiude per un errore, il motivo resta scritto in `%APPDATA%\GroundSat\errore.txt`.
- La compilazione su GitHub ora avvia il programma con ognuna delle schede e si ferma se si chiude da solo.

## 0.22.0 — 2/1/2027

- Passaggi: colonna **AMSAT**, le segnalazioni dei radioamatori su status.amsat.org nelle ultime 24 ore: sentito, solo telemetria, non sentito.
- *Impostazioni › Satelliti*: tasto **AMSAT**, solo i satelliti sentiti negli ultimi tre giorni. Si aggiorna ogni mezz'ora.

## 0.21.1 — 1/1/2027

- Decoder: quando non può arrivare nulla dice il motivo (l'SDR impegnato da AUTO, il satellite sotto l'orizzonte) invece di "in ascolto".
- Sorgente simulata: con AUTO in ascolto non si sentono più i pacchetti di prova, che nessuno decodificava.

## 0.21.0 — 1/1/2027

- **Terminale APRS** con il decoder AX.25 AFSK 1200: sei messaggi pronti (F1–F6, modificabili), testo libero, posizione, log ADIF. Riconosce i
  messaggi per il proprio nominativo, i CQ e la propria trama ripetuta dal satellite. PTT e uscita audio sono quelli dell'FT4.

## 0.20.0 — 1/1/2027

- Decoder **KISS AFSK 1200** e **KISS G3RUH 9600**: gli stessi modem dell'AX.25, ma mostrano i dati di ogni trama HDLC come arrivano, senza
  cercarvi nominativi e protocollo. Trame da 4 a 2048 byte; i dati vanno in `KISS.txt`.

## 0.19.0 — 1/1/2027

- Decoder **AFSK Text**: testo ASCII in AFSK 1200 senza protocollo (toni 1200 e 2400 Hz, 7 bit con parità pari), come i messaggi di UO-11.
  Per UO-11 lo sceglie da solo *Auto*; il testo va in `AFSK-Text.txt`.

## 0.18.0 — 1/1/2027

- Decoder: il testo decodificato va in `Documenti\GroundSat Decodifiche`, un file per tipo: `AX25.txt`, `FUNcube.txt`, `CW.txt`, `SSTV.txt`,
  `FT4.txt`. Il registro precedente, un file al giorno per tutti, si copia da solo nei file nuovi; i vecchi restano dove sono.
- Tasto **CARTELLA** nella scheda Decoder (**FILE** se lo spazio è poco).

## 0.17.1 — 1/1/2027

- Mappa: con il tasto **◯** spento si vedono i footprint del selezionato e di tutti i satelliti in vista, non più del solo selezionato.

## 0.17.0 — 1/1/2027

- Passaggi: tasto **SOLO SEL.** accanto a "Satellite". La tabella mostra solo i passaggi del satellite selezionato e lo segue quando si
  cambia; la linea temporale resta con tutti i preferiti.

## 0.16.2 — 1/1/2027

- Mappa: il verde vuol dire solo **in vista**, anche per il satellite selezionato. Il selezionato si riconosce dall'anello giallo, come la
  sua traccia; sotto l'orizzonte pallino e footprint sono azzurri e il nome è giallo.

## 0.16.1 — 1/1/2027

- Passaggi: la colonna **Sole** resta anche con DRIFT aperto e la tabella stretta; via l'intestazione "Stato" quando la colonna non c'è.

## 0.16.0 — 1/1/2027

- Passaggi: colonna **Sole**. ● al Sole, ○ in ombra, come sulla mappa, con l'ora se cambia durante il passaggio. Sulla linea temporale la
  parte in ombra è più scura.
- **Solo al Sole**, in *Impostazioni › Satelliti*: i satelliti con le batterie guaste, di partenza AO-7 e ITAMSAT. Auto salta i loro
  passaggi in ombra e non conta come silenzio il tempo in cui sono spenti.

## 0.15.2 — 1/1/2027

- Fra i preferiti entrano **46** consigliati: restano fuori i nove TEVEL2, quelli con le sole immagini SSDV a 9k6 (Geoscan, InnoSat,
  239Alferov) e QO-100, geostazionario. Si possono sempre aggiungere da *Consigliati*.
- **ITAMSAT (IO-26)** è sempre fra i consigliati e fra i preferiti di partenza.

## 0.15.1 — 1/1/2027

- I satelliti consigliati entrano da soli fra i **preferiti** al primo avvio di questa versione, una volta sola e in coda ai propri. Quelli
  che si tolgono non tornano; in *Impostazioni › Satelliti › Consigliati* **Togli gli aggiunti** li toglie tutti.

## 0.15.0 — 1/1/2027

- Impostazioni › Satelliti: **Consigliati**, 64 satelliti che vale la pena seguire, dall'elenco di OscarWatch di Peter Goodhall MM9SQL. Si
  aggiungono ai preferiti uno per uno o tutti insieme, e quelli aggiunti insieme si tolgono con un tasto.
- Nello stesso elenco accanto al nome del catalogo c'è quello d'uso, per esempio «RADFXSAT (FOX-1B) · AO-91», e si cerca anche con quello.

## 0.14.0 — 31/12/2026

- Auto, con la finestra fissa: sopra la coda c'è scritto **che tratto riceve l'SDR** e quanti satelliti in vista restano fuori. Quelli fuori
  ora compaiono nella coda, in **grigio** e con «fuori» nella colonna SDR; prima non c'erano.
- FINESTRA: **MISURA BANDA** misura fin dove l'SDR riceve bene, per l'RTL-SDR e l'Airspy Mini, e allarga la finestra di conseguenza. Finché
  non si misura resta la larghezza prudente di prima.

## 0.13.0 — 31/12/2026

- **Candidati serve a esplorare la banda**: aprendo la scheda l'SDR si ferma sulla banda del filtro, con lo Span al massimo, e cascata e
  nomi restano sempre allineati. Trascinando la scala si scorre la banda, con un clic sulla cascata si ascolta un segnale.
- L'SDR segue un satellite solo nei **Passaggi**, o dopo un clic su un candidato; il tasto **TERRA** torna a esplorare.
- Tornando ai Passaggi si rimettono Span e frequenza di TERRA di prima.

## 0.12.9 — 31/12/2026

- Candidati: **comanda il filtro**. Con UHF scelto e l'SDR su un satellite in VHF la scheda restava vuota, sull'asse della cascata; ora
  mostra la banda del filtro, e accanto a FILTRA è scritto dove sta l'SDR. Un clic su un candidato ci porta l'SDR.

## 0.12.8 — 31/12/2026

- Misure: **Noise Meter** e **Guidata** sono due linguette sottolineate, non più tasti verdi che sembravano accesi. Il verde resta a
  MISURA, mentre misura davvero.

## 0.12.7 — 31/12/2026

- Noise Meter: **GRANDE** avvia da solo la misura, per puntare o spostare l'illuminatore guardando lo schermo da lontano. Il tasto verde
  **AZZERA IL MASSIMO** lo fa ripartire dal livello di adesso, e lo sfondo diventa verde anche se si parte già puntati sul Sole.

## 0.12.6 — 30/12/2026

- Passaggi: tasto **EXT**, cascata alta almeno il doppio. La linea temporale sparisce e la tabella scende in fondo. Di nuovo EXT, o DRIFT, per
  tornare alla vista normale; la scelta si ricorda alla riapertura.

## 0.12.5 — 30/12/2026

- Cascata e Candidati, con un satellite in UHF: la vista larga **non scende sotto 435 MHz** e non supera 438. Vicino a 435 MHz lo spazio
  che avanza va verso l'alto: RS-44 con l'RTL-SDR si vede da 435,0 a 437,4 invece che da 434,2 a 436,6.
- Con l'Airspy a 10 MS/s lo Span al massimo mostra 435–438 MHz invece di 10 MHz.

## 0.12.4 — 30/12/2026

- Candidati, a SDR fermo: il tratto di frequenze è quello che l'SDR scelto riceve davvero (2,4 MHz con l'RTL-SDR) attorno al satellite
  selezionato, e in UHF mai oltre **435–438 MHz**. Prima mostrava sempre 430–440 MHz, per metà vuoti.

## 0.12.3 — 29/12/2026

- Misure: con la scheda aperta, il pannello in basso a destra mostra **azimut ed elevazione di Sole e Luna** al posto del satellite, con
  gli orari di sorgere, tramonto e punto più alto, e la direzione del cielo freddo. Cambiando scheda torna il satellite.

## 0.12.2 — 29/12/2026

- Misure: premendo MISURA o AVVIA l'SDR **si prepara da solo**. Guadagno fisso (AGC spento), preset sensibile dell'Airspy, bias-tee
  spento, livello portato al valore giusto in pochi secondi. Dalla prima lettura della misura guidata RF è bloccato.
- Alla fine tornano preset e guadagno usati per i satelliti; il bias-tee resta spento finché non si riavvia l'SDR.

## 0.12.1 — 29/12/2026

- Misure: **lettura a schermo intero**, da vedere a qualche metro mentre si muove la parabola. Si apre da sola quando c'è da
  cercare il massimo su Sole o Luna, o con il tasto **GRANDE**; il fondo diventa verde sul massimo e si conferma da lì, anche con il dito.
- TARATURA ha il tasto CHIUDI, si apre anche dal Noise Meter e la prima voce è la cifra di rumore di tutto il ricevitore.
- Risultati con tre decimali: l'incertezza non è più «0,00».
- Tasti della mappa su due colonne quando la mappa è bassa: gli ultimi restavano tagliati.

## 0.12.0 — 29/12/2026

- **Misura guidata** nella scheda Misure, per i 10 GHz: cielo freddo, Sole o Luna, terra, con la parabola mossa a mano. Il
  programma dice dove puntare, aspetta CONFERMA e avvisa con un suono a lettura finita. Dal metodo Y ricava temperatura e cifra di
  rumore, G/T, guadagno ed efficienza dell'antenna; il cielo riletto fra una lettura e l'altra toglie la deriva del guadagno.
- **TARATURA**: dati di preamplificatore, antenna e sorgenti, anche inseriti dopo; i risultati delle misure salvate si ricalcolano.
- Flusso solare a 10 GHz interpolato dalle osservazioni a 8,8 e 15,4 GHz pubblicate dalla NOAA.
- Con la sorgente *Simulazione* si può provare tutta la procedura senza transverter.

## 0.11.0 — 29/12/2026

- Nuova scheda **Misure**, con il **Noise Meter**: rumore della IF di un transverter in dB rispetto a uno zero, con tendenza,
  massimo e grafico, per portare al massimo il rumore del Sole muovendo la parabola o l'illuminatore. L'SDR resta fermo sulla
  IF, si misurano fino a 1,5 MHz e i segnali presenti nella banda si scartano. L'idea è del Noise Meter per tinySA di Ivan IZ0JNY.
- `NOTICE.md`: termini aggiuntivi (sezione 7(b) e 7(c) della AGPL-3.0) per il codice originale di identificazione dei satelliti,
  Doppler sulla cascata e identificazione multipla. Il programma non cambia.

## 0.10.1 — 28/12/2026

- **Cascata SDR** sugli schermi bassi (portatili): non si vedeva, perché il pannello era troppo stretto in altezza. Ora ha
  un'altezza minima e la mappa si riduce di più. Sugli schermi grandi non cambia niente.

## 0.10.0 — 28/12/2026

- Ricezione con le chiavette **RTL-SDR** (RTL2832U con R820T, R828D, E4000…), compresa la RTL-SDR Blog V4: si sceglie in
  Impostazioni, SDR, *Sorgente*. Velocità 0,96, 1,92 e 2,4 MS/s; il cursore RF copre tutti i guadagni del tuner. Serve il driver
  WinUSB (Zadig), lo stesso di SDR#.

## 0.9.9 — 28/12/2026

- **Mappa** sugli schermi ingranditi (150%, 200%: molti portatili): lo sfondo era tagliato e non combaciava con reticolo, QTH e satelliti.
- La **finestra** non supera più lo schermo: sui portatili la barra del titolo restava fuori, in alto.

## 0.9.8 — 26/12/2026

- **Auto**, coda: l'intestazione dice se gli orari sono **locali o UTC**; un passaggio in corso e non ascoltato è **verde**, e per quelli
  in corso la Durata diventa il tempo che manca al LOS (−8:12).
- **Auto**, coda: il suggerimento di una riga non elenca più decine di satelliti ricevuti insieme, ma dice quanti sono.

## 0.9.7 — 26/12/2026

- **Auto** ascolta **tutta la banda**, non più solo i preferiti: ogni satellite del catalogo con un trasmettitore attivo nelle BANDE
  scelte. In SATELLITI si tolgono quelli che non interessano; con PREFERITI resta come prima.
- Fino a **32 satelliti insieme** (prima 6): la ricezione di ogni canale costa circa un terzo.
- Per ogni satellite si conta in quanti passaggi si è visto un segnale. **MUTI** elenca chi non ne ha dati in cinque passaggi, e si possono
  escludere tutti insieme.
- Si salva l'immagine dei passaggi con un segnale (traccia o pacchetti) e quelle dei preferiti; con SALVA TUTTO, tutte. Audio e I/Q solo
  dei preferiti.
- La scheda **Multi RX** si chiama **Candidati**.
- **FINESTRA** con lo **Span** da 100 kHz in su: la cascata parte dal satellite scelto come bordo inferiore e resta lì, o dove la si
  trascina. Prima si centrava sul satellite ascoltato o sul prossimo in coda, e quello scelto poteva restare fuori dalla vista (non
  dalla ricezione). Fino a 40 kHz continua a ingrandire il satellite ascoltato.

## 0.9.6 — 26/12/2026

- **FINESTRA** a 10 MS/s: copre tutto il segmento **435–438 MHz**, qualunque sia il satellite scelto. L'SDR si sintonizza
  poco sopra 438 MHz, così la riga fissa al centro della sua banda resta fuori.
- **FINESTRA**: i *Campioni I/Q* dell'SDR si scelgono anche nel suo pannello, con effetto immediato. Un passaggio automatico in
  corso si salva fino a quel punto e poi riprende.

## 0.9.5 — 26/12/2026

- **FINESTRA** più larga, sulla base di misure su un Airspy R2: **1,8 MHz** a 2,5 MS/s (prima 1,35), con circa 1 dB di SNR in meno
  al bordo; a **10 MS/s** almeno 2 MHz, e di più se serve per arrivare all'ultimo preferito, senza perdite ai bordi.
- Cascata SDR: Span anche da **2** e **3 MHz**; lo slider finisce sempre su tutta la banda della sorgente.
- **FINESTRA**: lo **Span** agisce sempre. Al massimo si vede la finestra intera; più stretto, la cascata si ingrandisce sul
  satellite ascoltato o, nell'attesa, sul prossimo in coda. Prima, nell'attesa, restava fissa sulla finestra intera.
- **FINESTRA**: trascinando la scala delle frequenze si sposta la vista dentro la finestra, anche durante un passaggio
  automatico; l'SDR resta fermo.
- Rete: fermando un server rigctld o rotctld, in rari casi il programma poteva chiudersi di colpo.

## 0.9.4 — 26/12/2026

- **FINESTRA**: la cascata mostra la finestra intera, dal satellite scelto al bordo superiore, con un triangolo verde su ogni
  satellite in ascolto. Prima si centrava sul satellite ascoltato. Con lo Span sotto 500 kHz si ingrandisce quello, come prima.
- **FINESTRA**: con AUTO acceso l'SDR resta sulla finestra anche fra un passaggio e l'altro. Prima, nell'attesa, seguiva il
  satellite selezionato. Torna libero con AUTO spento, TERRA, una registrazione, Identifica o un riascolto.

## 0.9.3 — 26/12/2026

- Scheda **Auto**, tasto **FINESTRA**: senza turni l'SDR resta fermo su una finestra che parte dal satellite scelto (di serie
  RS-44) ed è larga quanto la banda piatta, 1,35 MHz a 2,5 MS/s. Chi ci sta si riceve insieme agli altri, fino a 6 per volta e senza
  mai risintonizzare; gli altri non entrano in coda. In uso con A TURNO spento, al posto del solo passaggio più alto.
- Corretto il trasmettitore dei satelliti con un transponder largo: si ascolta il beacon CW più vicino al transponder. Di RS-44
  si ascoltava Doka-B a 435,215 MHz invece del beacon a 435,605.

## 0.9.2 — 26/12/2026

- Scheda **Auto**, tasto **A TURNO** (acceso di serie): i passaggi che si sovrappongono si ascoltano tutti. Quelli nella stessa
  finestra dell'SDR si ricevono **insieme**, senza interruzioni; gli altri **un minuto a testa**, e il minuto attorno al TCA spetta
  a chi è al massimo. Al più 4 gruppi alla volta, i più alti. Spento: solo il più alto, come prima.
- Un'immagine per satellite con tutti i suoi minuti, nel posto giusto: le pause restano scure. Audio e I/Q hanno il silenzio nelle
  pause, così durata e Doppler nel riascolto sono quelli veri.
- Corretto lo scostamento della «Traccia» con i segnali forti: si leggeva sul bordo della riga invece che al centro.

## 0.9.1 — 26/12/2026

- Scheda **Auto**, tasto **BANDE**: si ascoltano solo le bande per cui c'è l'antenna (HF, VHF, UHF, SHF fino a 1,75 GHz). Se un
  satellite trasmette su più bande si ascolta quella ricevibile; nessuna banda accesa: tutte. È indipendente da FILTRA.

## 0.9.0 — 26/12/2026

- Nuova scheda **Auto**: ascolto automatico dei passaggi, come una stazione SatNOGS. I preferiti scelti si ascoltano da soli, uno
  alla volta (se si sovrappongono vince il più alto), corretti per il Doppler; per ognuno si salva l'immagine del waterfall, con il
  satellite fermo al centro e i segnali terrestri a forma di S. A richiesta anche il canale I/Q e l'audio.
- Usa solo l'SDR, che si accende e si spegne da solo: satellite selezionato, rotore, CAT e trasmissione non cambiano.
- «Traccia» dice se al centro c'è davvero un segnale: media nel tempo, a cui un terrestre che attraversa il centro non contribuisce.

## 0.8.21 — 25/12/2026

- Cascata SDR: tasto **SOLO DOPPLER** (**Δf** nelle finestre strette). Toglie i segnali continui fermi in frequenza e rallenta la
  cascata di dieci volte (circa 160 s invece di 16), così la deriva Doppler si vede come una linea inclinata. Agisce solo sul
  disegno: audio, decoder e registrazioni non cambiano.

## 0.8.20 — 25/12/2026

- Cascata SDR: trascinando la scala con uno Span largo la finestra finiva dove il filtro dell'Airspy taglia: buio da una parte e
  saturazione dall'altra. Ora il centro si risintonizza prima (banda piatta ±0,27 della velocità, misurata su un R2 a 2,5 MS/s).
- Cascata SDR: il livello automatico misura il rumore solo nella banda piatta, anche con lo Span a banda intera.

## 0.8.19 — 25/12/2026

- Cascata SDR: **trascinando la scala delle frequenze** a destra o a sinistra la finestra si sposta lungo la banda, e le righe già
  disegnate scorrono con lei. La frequenza ascoltata resta ferma; con TERRA, arrivata al bordo, viene portata dietro.
- Cascata SDR: quando il Doppler fa saltare il riquadro, le righe già disegnate non si cancellano più.

## 0.8.18 — 24/12/2026

- Dati del satellite, casella RX: se la sintonia è stata spostata a mano dalla nominale lo scostamento compare in ambra, per esempio
  «Δ +1,78 kHz»; un doppio clic lo azzera.

## 0.8.17 — 24/12/2026

- Multi RX: sulla cascata un **triangolo verde** indica ogni satellite in vista, sulla sua frequenza con il Doppler, come quello giallo
  della frequenza nominale.

## 0.8.16 — 24/12/2026

- **Nuova scheda Multi RX**: al posto della tabella dei passaggi, una linea verticale per ogni downlink dei satelliti dell'intero catalogo
  in vista (verde), in arrivo entro 10 minuti (giallo) o entro un'ora (blu), nelle bande scelte con FILTRA. L'asse di frequenza è quello
  della cascata SDR che sta sopra e le frequenze hanno il Doppler; un clic seleziona il satellite.

## 0.8.15 — 24/12/2026

- **Passaggi, tasto FILTRA**: mostra solo i preferiti che trasmettono nelle bande di downlink scelte: HF (sotto 30 MHz), VHF (136–146 MHz),
  UHF (430–440 MHz), SHF (1–3 GHz), X (10–11 GHz). Contano i trasmettitori attivi; la scelta si ricorda.
- Passaggi: il numero dei passaggi e il tasto DRIFT sono ora sotto le schede, nell'angolo in alto a destra.

## 0.8.14 — 24/12/2026

- Decoder e Identifica: i comandi sono ora nella riga sotto le schede, come nelle Registrazioni.

## 0.8.13 — 24/12/2026

- **Registrazioni, cestino su ogni riga**: manda la registrazione (`.wav` e `.json`) nel Cestino di Windows, da cui si può ripristinare.
  Quella in riascolto è protetta, e un doppio clic ne cancella una sola.
- Registrazioni: REC, AUTO, RIASCOLTA e CARTELLA sono ora nella riga sotto le schede.
- Passaggi: tolta la dicitura «Prossimi passaggi · preferiti · 24 ore», che si confondeva con i nomi delle schede.

## 0.8.12 — 24/12/2026

- **Hamlib, avvio di rigctld**: con il PC molto occupato GroundSat poteva dire «rigctld non apre la porta» o «rigctld non risponde»
  anche se rigctld era pronto. Il collegamento ora non dipende più dal carico del PC.
- Hamlib, elenco delle radio nelle Impostazioni: per lo stesso motivo poteva restare vuoto.
- Hamlib: con l'indirizzo `localhost` il collegamento è immediato (prima circa 2 secondi).

## 0.8.11 — 24/12/2026

- **Identifica, ricerca dalla sola orbita**: se nessuna frequenza in catalogo spiega la curva Doppler misurata, GroundSat la confronta
  con tutti i satelliti in vista e mostra in ambra quello che torna, con la frequenza trasmessa ricavata dalle misure. Serve quando
  SatNOGS non conosce il trasmettitore o ne riporta una frequenza sbagliata; occorrono almeno 90 secondi e 1 kHz di deriva.

## 0.8.10 — 24/12/2026

- **Satelliti che trasmettono a pacchetti** (Identifica e DRIFT): GroundSat misura la frequenza di ogni pacchetto, da circa 0,1 s in su,
  con la sua ora esatta, e ritrova il segnale anche dopo pause di un minuto. Anche i segnali FM, FSK e PSK continui si misurano ora
  quando sono più deboli.
- I disturbi fermi in frequenza vengono riconosciuti e le loro letture tolte: nel DRIFT quando il Doppler ha
  spostato il canale di almeno 250 Hz, in Identifica dopo tre minuti, per non scartare un satellite vero che sui 2 m a inizio passaggio si
  sposta poco.
- Identifica: con i pacchetti bastano 6 letture invece di 10 per confrontare la curva Doppler.

## 0.8.9 — 24/12/2026

- **Misura della portante più sensibile** (Identifica e DRIFT, segnali CW): agganciato il segnale, GroundSat lo segue anche quando si
  indebolisce, cercandolo dove lo porta la sua deriva. Su un passaggio vero di ITAMSAT a 10° di elevazione le letture passano dal 65%
  al 95% dei secondi, senza letture false quando il segnale sparisce. Se aveva agganciato un disturbo, passa da solo a un segnale
  nettamente più forte.
- La portante non modulata di ITAMSAT, che SatNOGS elenca come BPSK, nel DRIFT si misura ora come una riga stretta.
- **DRIFT**: punti misurati, TCA, scarto e ritardo in rosso, più leggibili sulla curva verde.

## 0.8.8 — 24/12/2026

- **Identifica**, nuova scheda in basso: quale satellite si sta ascoltando, o si è ascoltato. Con l'ora e la frequenza elenca i
  satelliti che erano in vista con un downlink compatibile, Doppler compreso. MISURA segue il segnale con l'SDR (anche in TERRA e nei
  riascolti) e confronta la sua deriva con quella di ogni candidato, per distinguere i satelliti sulla stessa frequenza. SELEZIONA o
  un doppio clic passa al satellite trovato.
- **Catalogo più grande**: ai TLE di CelesTrak si aggiungono quelli di SatNOGS, da circa 240 a oltre 1700 satelliti, compresi i lanci
  recenti che hanno ancora un numero provvisorio.
- Se una sorgente di TLE non risponde, i suoi satelliti restano nella copia locale invece di sparire al riavvio.

## 0.8.7 — 24/12/2026

- **DRIFT**: **TCA misurato** (Time of Closest Approach), con un pallino azzurro: l'ora al secondo in cui il segnale ricevuto passa per il
  Doppler zero e la sua frequenza in quel momento. Compare quando l'SDR ha misurato il segnale prima e dopo il massimo avvicinamento.
  Il suggerimento sul grafico lo confronta con il TCA calcolato dai TLE e dà la distanza minima.

## 0.8.6 — 24/12/2026

- **Doppler misurato** nel grafico DRIFT: punti azzurri con la frequenza vera del segnale, una misura al secondo dall'SDR (portante per
  il CW, baricentro dello spettro per FM, FSK e PSK). Sotto, lo scarto costante in kHz (oscillatori) e il ritardo o l'anticipo del
  satellite in secondi (TLE vecchi), quando la parte di passaggio vista basta a separarli.
- **Registrazioni**, al posto della scheda *Altro*: REC salva il canale sintonizzato (±24 kHz, I/Q, WAV a 16 bit, circa 11,5 MB al
  minuto), AUTO il passaggio del satellite selezionato dall'AOS al LOS. RIASCOLTA rifà il passaggio dal file: orologio, mappa,
  cascata, audio, decoder e DRIFT, con i TLE di allora; rotore, CAT e trasmissione restano fermi.
- **Telemetria FUNcube in chiaro** (AO-73): batteria, pannelli, consumi, temperature, potenza del PA, stato di bordo e messaggi, con le
  calibrazioni ufficiali di AMSAT-UK.
- Linea temporale: con un satellite sempre in vista fra i preferiti si può di nuovo cliccare la collina degli altri.
- I nomi lunghi (RS-44) non finiscono più sotto «SOTTO L'ORIZZONTE»; con il DRIFT aperto le colonne dei passaggi si stringono invece
  di finire coperte.

## 0.8.5 — 22/12/2026

- **DRIFT**, nella scheda Passaggi: a destra della tabella il grafico della curva Doppler del passaggio, con la frequenza nominale
  tratteggiata al centro, i minuti in verticale, un pallino verde all'AOS e uno rosso al LOS. Durante il passaggio un pallino bianco
  segna il punto attuale. CLOSE lo chiude.
- Un clic su un passaggio della linea temporale sceglie quel passaggio, non solo il satellite.
- Elenchi (passaggi, registro del decoder, satelliti): la barra di scorrimento resta sempre visibile.
- Manuale: titolo alla descrizione iniziale, indice centrato con numeri di pagina e voci cliccabili, segnalibri dei capitoli.

## 0.8.4 — 22/12/2026

- Cascata SDR: con un beacon, o un altro trasmettitore a frequenza singola, un triangolo giallo sul bordo superiore segna la
  frequenza nominale; il cursore, corretto per il Doppler, gli si muove attorno.

## 0.8.3 — 22/12/2026

- **Pannello CW**: sotto l'onda quadra una cascata a scorrimento orizzontale della banda in cui il decoder cerca la nota, sullo
  stesso asse dei tempi, con la scala nella nota che si sente (in CW 700 Hz sul cursore). Velocità, nota, SNR e livello compatti a destra e aggiornati di continuo; tolti «sincronismo» e il
  testo decodificato, già nel riquadro grande.
- Primo CW vero letto dall'Airspy R2: il beacon IQ2MI/B a 144,414 MHz, con la telemetria.

## 0.8.2 — 22/12/2026

- **Sintonia fine con la rotella** sulla cascata SDR o sulla frequenza: 10 Hz (FM 1 kHz), Maiusc ×10, Ctrl ×100. Con un
  satellite è come la manopola della radio; doppio clic sulla frequenza: di nuovo la nominale.
- **TERRA**: l'SDR ascolta una frequenza qualsiasi fra 25 e 1700 MHz, scritta a mano, senza satellite e senza Doppler, con
  tutti i decoder. Satellite, rotore e CAT proseguono come prima.
- Il clic sulla cascata porta il cursore esattamente lì anche con DOPPLER spento o con la strategia RX; il modo *Auto* mostra
  subito quello del nuovo trasmettitore.
- Cascate (SDR e FT4) senza sfarfallio: ogni riga occupa un pixel intero dello schermo e, una volta scritta, scende senza
  più cambiare; prima una linea sottile appariva e spariva a ogni scatto. Disegno con doppio buffer.

## 0.8.1 — 22/12/2026

- Cascata FT4: fondo più scuro con l'audio della radio (il livello si prendeva sul fianco del filtro SSB). La rotella sulla
  cascata lo regola ancora; dopo una trasmissione i colori tornano subito giusti.

## 0.8.0 — 22/12/2026

- **Trasmissione FT4**: messaggi, sequenza automatica del QSO e tasti come in WSJT-X (ENABLE TX, HALT TX, TUNE, LOG QSO).
  Il doppio clic su un messaggio risponde a chi lo ha trasmesso, nel periodo opposto; chiamando CQ si risponde da soli al
  primo che chiama. L'audio generato è letto correttamente da jt9 di WSJT-X.
- PTT via CAT (IC-7000, TS-2000, IC-9700, Hamlib), RTS o DTR di una porta seriale, o VOX; uscita audio e PTT in
  *Impostazioni › Radio*. Finché non si sceglie l'uscita audio non si trasmette.
- Protezioni: il trasmettitore si ferma dopo 7 s (TUNE 8 s), a QSO finito, dopo 5 minuti di CQ o 8 chiamate senza
  risposta; con il PTT via CAT anche se il satellite tramonta o la radio si scollega.
- Log ADIF dei QSO completati, `groundsat_ft4.adi`, con satellite e frequenze.
- Il decoder FT4 legge i messaggi anche a 6 s dall'inizio del periodo, in tempo per rispondere nel seguente.
- Sorgente SIM: la trasmissione è simulata (né PTT né audio) e un corrispondente finto risponde fino al 73.

## 0.7.0 — 22/12/2026

- **Decoder FT4** (ricezione), scritto da zero: periodi di 7,5 s allineati all'UTC, audio da 100 a 2900 Hz, dall'SDR
  (USB o LSB) o dalla scheda audio. Tre passate con sottrazione dei segnali già letti. Sensibilità misurata sugli stessi
  file quasi pari a jt9 di WSJT-X: a −17 dB 31 messaggi su 36 contro 32, a −18 dB 14 contro 18; nessun falso su 120
  periodi di solo rumore.
- Scheda Decoder con l'FT4: a sinistra i messaggi come in WSJT-X (ora, dB, DT, frequenza, testo; CQ in verde, chiamate
  al proprio nominativo in rosso), a destra la cascata audio 0–3000 Hz con i periodi segnati e i tasti MONITOR, ERASE,
  DECODE e SOLO CQ. La trasmissione non c'è.
- Sorgente SIM: con il decoder FT4 trasmette un QSO e dei CQ di prova.

## 0.6.9 — 21/12/2026

- Corretto: decoder CW dall'SDR con il ricevitore in USB o LSB. Cercava la nota solo entro ±800 Hz dal cursore,
  che in banda laterale è la portante soppressa: un beacon ascoltato a 1000 Hz non si leggeva mai. Ora la
  cerca in tutta la banda ascoltata (USB da −300 a +2700 Hz, LSB il contrario; CW e FM ±800 Hz come prima).
- CW: al posto del registro a righe, tutto il testo decodificato di seguito, senza ora, OK e dB; quello che sta
  arrivando è in coda, in verde. Si può selezionare e copiare. Il registro su disco resta riga per riga.
- CW: riquadro «Ultima riga» con Velocità, Nota e SNR al posto dei campi AX.25 (Da, A · via, Byte); il messaggio
  d'attesa dice dove si cerca la nota e se per ora non ce n'è; il contatore conta le righe.
- Riga dei comandi dell'SDR: modo e DOPPLER accanto alla frequenza; cinque cursori larghi uguali (Span, RF, AF,
  Gain, Offset) con nome e valore attaccati, sopra il cursore. «Contrasto» diventa **Gain** (×1…×5) e
  «Floor» diventa **Offset** (dB).

## 0.6.8 — 21/12/2026

- SSTV, parametri di ricezione sopra l'immagine (come in MMSSTV): **Modo** (Auto dal VIS, oppure un modo
  scelto a mano: l'immagine parte anche senza VIS, su 4 sincronismi alla cadenza di riga del modo, per
  agganciare una trasmissione già cominciata), **Filtro** (Auto, Largo ±1500 Hz, Stretto ±1000 Hz, anche a
  immagine in corso), **ANTI-SLANT** (correzione automatica dell'inclinazione, spegnibile) e **SALVA ORA**
  (chiude e salva subito l'immagine in ricezione). Si ricordano fra una sessione e l'altra.
- SSTV: un sincronismo vale solo se la frequenza al suo interno è ferma a 1200 Hz; nel rumore senza
  segnale l'immagine non si allunga più con righe spurie dopo la fine della trasmissione.
- Il registro a video mostra solo i pacchetti del decoder in uso (passando ad SSTV spariscono le righe
  APRS, che tornano ripassando ad AX.25; il registro su disco resta completo); il contatore conta quelli
  del decoder in uso, per l'SSTV «immagini».
- SSTV: il riquadro dell'ultimo pacchetto diventa «Ultima immagine» con Modo, Righe e SNR al posto dei campi
  AX.25 (Da, A · via, Byte); in ricezione anche i secondi trascorsi sulla durata del modo.
- SSTV: le immagini si salvano in Immagini\GroundSat SSTV (prima nella cartella nascosta
  AppData\Roaming\GroundSat\pacchetti\sstv), cartella modificabile in Impostazioni › App › Decoder.
- SSTV: accanto all'immagine in arrivo, al posto del registro, le miniature delle ultime 9 immagini della
  cartella (3 × 3, la più recente in alto a sinistra); clic su una miniatura per aprirla.
- Riga dei comandi dell'SDR: al posto della didascalia solo la frequenza del cursore (in verde con il
  satellite in vista; Doppler e dettagli nel suggerimento); selettore del modo più stretto; «Ampiezza»
  diventa **Span**, «Fondo» diventa **Floor**; accanto ad AF, Contrasto e Floor il valore (0…100, dB di
  gamma, dB sul rumore). Con la finestra stretta la riga si riduce a gradi misurando lo spazio (prima le
  etichette, poi i cursori, infine i valori), senza soglie fisse.

## 0.6.7 — 21/12/2026

- Decoder SSTV integrato, scritto da zero: PD50, PD90, PD120, PD160, PD180, PD240, PD290, Martin M1 e M2,
  Scottie S1, S2 e DX, Robot 36 e 72, riconosciuti dal VIS. Frequenza istantanea da due discriminatori a
  quadratura (±1500 Hz e, con segnale debole, ±1000 Hz); sincronismi di riga con retta ai minimi quadrati
  (correzione dell'inclinazione per il clock del trasmettitore, sincronismi persi coperti); immagine
  ridisegnata alla fine con la retta finale. Scelta automatica per i trasmettitori SSTV.
- L'immagine si disegna riga per riga a sinistra del registro; «In ricezione · modo» con righe e SNR video.
- Immagini salvate in PNG (encoder scritto da zero) nella cartella pacchetti\sstv; clic sull'immagine o
  doppio clic sulla riga del registro per aprirle.
- Sorgente simulata: immagine di prova in Robot 36.

## 0.6.6 — 21/12/2026

- Corretto: con l'RX portato sotto il centro dell'SDR (per esempio con un clic sulla cascata lontano dal
  downlink nominale) l'SDR veniva risintonizzato sulla stessa frequenza ogni 50 ms, all'infinito; la
  raffica di comandi bloccava l'Airspy R2, che andava spento e riacceso, e la cascata restava nera. Ora
  il centro segue l'RX quando esce dalla banda utile, non si risintonizza mai sullo stesso centro e al
  più una volta ogni 0,5 s.
- Decoder CW: niente più righe spazzatura («[50 wpm] E E I E…») da una portante che sfarfalla o dai
  disturbi: una riga si pubblica solo se i tempi sono regolari come nel CW (scarto medio sotto 0,22,
  contro 0,10 di un tasto a mano e 0,3 dello sfarfallio) e se almeno metà dei caratteri è riconosciuta.

## 0.6.5 — 21/12/2026

- Decoder CW integrato, scritto da zero, per i beacon in telegrafia: dall'SDR (canale complesso, nota
  entro ±800 Hz) o dalla scheda audio (nota fra 400 e 1400 Hz). Aggancio della nota con FFT di 1 s e
  inseguimento del Doppler residuo, filtro di 80 Hz, soglia adattiva con isteresi, velocità adattiva
  (punti, linee e pause interne, 5…50 wpm), riga ridecodificata alla fine con la velocità stimata.
  Provato da 12 a 40 wpm, con tempi irregolari del ±20 % e 15 Hz/s di deriva; 5 % di caratteri sbagliati
  a 4 dB di SNR in 500 Hz. Scelta automatica per i trasmettitori CW.
- Testo CW in ricezione lettera per lettera nel riquadro «In ricezione · N wpm», con i punti e le linee
  della lettera ancora incompleta; a fine riga torna l'ultimo pacchetto.
- Riquadro SEGNALE: con il CW un oscilloscopio dell'inviluppo al posto del diagramma a occhio.
- Sorgente simulata: beacon CW a 20 wpm.

## 0.6.4 — 21/12/2026

- Telemetria FUNcube: il decoder BPSK 1200 (ora chiamato solo «BPSK 1200») decodifica, in parallelo
  all'AX.25, le trame AO-40 FEC di AO-73, UKube-1, JY1SAT e simili, scritte da zero dalla specifica di
  Karn: DBPSK con decisioni soffici, sincronismo distribuito di 65 bit, interleaver 80 × 65, Viterbi
  soffice K = 7, scrambler CCSDS, due Reed-Solomon (160,128). Metà delle trame a circa 2 dB di Es/N0 per
  simbolo; riga del registro con i byte corretti dal RS e la trama in esadecimale (lettura dei campi più avanti).
- Clock del BPSK con guadagni più bassi (0,05/0,15): sotto i 6 dB di Es/N0 il jitter faceva perdere le
  trame FUNcube; l'AX.25 BPSK resta uguale. I falsi flag HDLC dentro la telemetria FUNcube non contano
  più fra le trame scartate.
- Cascata: nuovo cursore **Fondo** accanto al Contrasto, sposta il livello del nero rispetto al rumore
  da −10 a +20 dB (doppio clic: zero): con molto contrasto il rumore non diventa più un tappeto chiaro.
- Sorgente simulata: tre trame FUNcube di seguito più tre trame AX.25 BPSK ogni 30 s.

## 0.6.3 — 21/12/2026

- Registro del decoder: le trame AX.25 non APRS (connessioni, nodi FlexNet, NET/ROM, IP) mostrano il
  campo controllo scomposto (`I S4 R4`, `RR R6 P`, `SABM`, `UA`, …) e il nome del protocollo invece di
  `<controllo 0x88 PID 0xCE>`; il contenuto è testo se quasi tutto stampabile, altrimenti esadecimale.
  Primo traffico reale ricevuto: una connessione FlexNet IQ2LB > IW2OHX-4 su 144,824 MHz.

## 0.6.2 — 21/12/2026

- Terzo decoder integrato: AX.25 BPSK 1200, coerente, scritto da zero. Dall'SDR lavora sul canale
  complesso (nuova interfaccia per i decoder di fase, senza discriminatore), dalla scheda audio
  sull'audio USB con portante attorno a 1500 Hz. Aggancio con FFT del segnale al quadrato (±1500 Hz),
  anello di Costas di secondo ordine a 30 Hz (segue 60 Hz/s di deriva), passa-basso 0,8 × baud,
  clock interpolato, due catene in parallelo: NRZI + HDLC e G3RUH + NRZI + HDLC. Sensibilità misurata:
  metà delle trame a 8,1 dB di Eb/N0, 48/50 a 10 dB; nessuna trama falsa sul solo rumore.
- Scelta automatica: BPSK a 1200 baud → BPSK 1200; nuovo modo APRS, sempre AX.25 (AFSK 1200, o
  G3RUH 9600 se il trasmettitore è a 9600 baud). La telemetria FUNcube (BPSK con FEC AO-40) resta da fare.
- Satellite di prova «APRS 144.800 (prova)», NORAD 330144: geostazionario fittizio sopra la longitudine
  del QTH, sempre in vista e senza Doppler, con il trasmettitore APRS 144,800 MHz FM, per provare
  decoder e catena di ricezione sul traffico APRS terrestre. Al primo avvio entra fra i preferiti.
- Sorgente simulata: BPSK a portante soppressa per il nuovo decoder.
- Velocità radiale e Doppler non mostrano più «−+0,000» quando il valore arrotondato è zero.
- Interno: decisore con clock interpolato e catena descrambler/NRZI/HDLC comuni al G3RUH e al BPSK.

## 0.6.1 — 21/12/2026

- Secondo decoder integrato: AX.25 G3RUH 9600 (FSK/GMSK 9600 bit/s, scrambler 1 + x¹² + x¹⁷), scritto
  da zero. Passa-basso a 0,75 × baud, soglia a metà fra i picchi (insensibile all'errore di frequenza
  residuo e alla polarità), cinque decisori con soglie spostate, clock con interpolazione fra i ~5
  campioni per bit, descrambler, NRZI, HDLC. Sensibilità misurata: metà delle trame a 8,7 dB di Eb/N0,
  47/50 a 11 dB; nessuna trama falsa sul solo rumore.
- Scelta automatica per i trasmettitori SatNOGS FSK/GMSK a 9600 baud. Con l'ingresso SDR il canale
  davanti al discriminatore si allarga a ±12 kHz; con la scheda audio serve l'uscita dati 9600 della radio.
- Diagramma a occhio comune a tutti i decoder; sorgente simulata con trame G3RUH di prova.
- Manuale: §14 con il nuovo decoder.

## 0.6.0 — 21/12/2026

- Via la colonna «APP» con i sei pulsanti: la finestra parte da 1440 px (minimo 1180) e la mappa
  non è più troppo larga. In basso a sinistra tre schede: Passaggi · Decoder · Altro (vuota).
- Decoder integrato, primo della serie: AX.25 AFSK 1200 (APRS, packet), scritto da zero. Passa-banda,
  correlatori mark/space lunghi un bit, cinque decisori con pesi diversi del tono space (regge la
  preenfasi), PLL del clock, NRZI, HDLC con bit stuffing, FCS CRC-16/X.25. Sensibilità misurata:
  48/50 trame a 8 dB di SNR in 3 kHz, 50/50 da 10 dB; nessuna trama e nessuno scarto su solo rumore.
- Scheda Decoder: selettore (Auto dal modo SatNOGS del trasmettitore, scelta manuale ricordata per
  trasmettitore, oppure «Esterno · nome» con il tasto APRI), ingresso SDR (canale A già corretto per
  il Doppler, discriminatore FM) o scheda audio, pillola ATTIVO, contatore pacchetti/scartati.
  Registro dei pacchetti in formato TNC2 con ora, controllo e SNR; riquadro SEGNALE con diagramma
  a occhio, aggancio, livello e SNR; ultimo pacchetto scomposto.
- Pacchetti salvati in %APPDATA%\GroundSat\pacchetti\AAAA-MM-GG.txt (testo ed esadecimale); doppio
  clic sul contatore apre la cartella.
- All'AOS la finestra passa da sola alla scheda Decoder, dopo il LOS torna ai Passaggi
  (disattivabile in Impostazioni › App, ora «Programmi esterni»).
- Titolo del radar non più sovrapposto alla didascalia; riga SDR compattata sotto i 1440 px.
- Sorgente simulata: modulazione FM di pacchetti AX.25 di prova per collaudare il decoder.

## 0.5.13 — 20/12/2026

- Cascata SDR fluida: si fermava per 110–150 ms ogni mezzo secondo (lo «scatto»), perché a ogni
  aggiornamento dei satelliti la mappa riscalava in alta qualità le due foto della Terra con la maschera
  della notte. Ora lo sfondo della mappa è composto una volta in un'immagine alla misura della mappa e
  rifatto solo quando cambia la vista o il terminatore (circa ogni 24 s); ogni 500 ms se ne fa una copia 1:1.

## 0.5.12 — 20/12/2026

- Colonna «APP» a destra della finestra principale: sei pulsanti che aprono i programmi esterni
  (predefiniti FT4, Telemetria, Deep CW, SSTV, AX.25, CubeSat 10 GHz). Nome e riga di comando in
  Impostazioni › App, come nei collegamenti di Windows, con i segnaposto {sat}, {norad}, {freq} (Hz,
  downlink nominale) e {modo} del satellite e del trasmettitore selezionati; anche .bat e .py.
- WSJT-X, MMSSTV, Direwolf e SoundModem si trovano da soli nelle cartelle abituali. Il pulsante è
  verde finché il programma aperto è in esecuzione e un nuovo clic ne porta avanti la finestra; un
  pulsante vuoto apre la scheda App.
- Intestazione della cascata SDR: se non c'è posto, le etichette dei comandi diventano suggerimenti
  (i comandi restano tutti visibili). Finestra delle impostazioni a 540 px: le otto schede in una riga.

## 0.5.11 — 20/12/2026

- Radio tramite Hamlib: nuova voce «Hamlib (rigctld)» in Impostazioni › Radio, per qualunque radio
  dell'elenco di Hamlib. GroundSat avvia rigctld (modello, porta COM, velocità, CI-V facoltativo; porta
  TCP 4534 per non scontrarsi col proprio server rigctld su 4532) e lo chiude all'uscita, oppure usa un
  rigctld già in funzione (anche su un altro PC). rigctld si trova da solo (Hamlib installato in
  Programmi, poi la copia di WSJT-X) o si indica con «Sfoglia»; l'elenco dei modelli è letto da
  `rigctld -l`.
- Due gestioni delle frequenze: «Split VFO A/B» (half duplex, come l'IC-7000: il TX non si tocca in
  trasmissione) e «Main/Sub satellite» (full duplex: modo satellite se previsto, downlink Sub, uplink Main).
- Protocollo esteso di rigctld (ogni risposta chiusa da RPRT), errori di Hamlib tradotti in italiano;
  la manopola della radio sposta la frequenza nel transponder come con i driver nativi.

## 0.5.10 — 20/12/2026

- Cascata SDR a risoluzione più alta: la FFT si adatta all'ampiezza per avere circa 1024 righe
  sul riquadro (almeno una per pixel). Zoom fino a 8192 punti (5,9 Hz a 3–6 kHz, 11,7 Hz a 12 kHz;
  prima 23,5 Hz), spettro largo fino a 65536 punti (76 Hz a 100 kHz, 152 Hz a 250 kHz; prima 305 Hz).
- Le FFT più lunghe del passo fra le righe si sovrappongono (fino al 77%): restano 25 righe al
  secondo anche con finestre da 170 ms. Lo spettro largo usa le FFT grandi solo quando è mostrato.

## 0.5.9 — 20/12/2026

- Cascata SDR: casella «Clock» per correggere l'errore dell'oscillatore dell'SDR in ppm (passo 0,1,
  ±50, salvata). L'Airspy si sintonizza a f/(1+ppm·10⁻⁶) così che l'oscillatore reale cada sulla
  frequenza voluta; tasti − / +, rotella (Maiusc: passo 1), doppio clic per azzerare; il tooltip
  mostra l'equivalente in Hz alla frequenza attuale.
- Cascata SDR: barra verde sotto la scala con la banda passante del transponder (estremi SatNOGS
  downlink_low/high) e bordi tenui sulla cascata; corretta per il Doppler come il cursore (tasto
  DOPPLER acceso), sui valori nominali a DOPPLER spento.

## 0.5.8 — 20/12/2026

- Cascata SDR: slider «Contrasto» (gamma dei colori sopra il rumore da 60 a 12 dB, salvata);
  il rumore resta al 12% della scala. Predefinito 32 dB, più contrastato di prima (45 dB).

## 0.5.7 — 20/12/2026

- Segnale acustico «plin plon» all'acquisizione del satellite seguito (supera l'elevazione minima),
  sull'uscita audio dell'SDR; una volta per passaggio, solo in tempo reale, mai all'avvio o al cambio
  di satellite già in vista. Si attiva e si prova in Impostazioni › Stazione › Passaggi › «Audio AOS».

## 0.5.6 — 20/12/2026

- Pannello del satellite: frequenze RX e TX con due decimali (passo di 10 Hz).

## 0.5.5 — 20/12/2026

- Impostazioni: scheda «Info» con icona, versione, autore, licenza, link al repository e crediti.
  Nella scheda «Info» un solo pulsante «Chiudi» al centro.
- Icona: antenna verticale dal centro della faccia superiore del CubeSat.

## 0.5.4 — 19/12/2026

- Impostazioni › Satelliti: caselle dei preferiti compatte nello stile (quadratino verde da 14 px),
  prima tagliate in basso; il pulsante «File» dei trasmettitori dell'utente passa qui come
  «Trasmettitori», accanto ad «Aggiorna TLE».
- Finestra principale: il selettore dei trasmettitori occupa tutta la larghezza del pannello.
- Pannello del satellite: RX e TX in due riquadri grandi sotto il selettore del trasmettitore, con
  il Doppler sulle due frequenze del satellite; righe dei dati compattate (25 px).
- Cascata SDR: tasto «DOPPLER», per trasmettitore. Spento, il cursore resta sulla frequenza nominale
  e la traccia del segnale scorre (es. beacon), mentre la radio continua a inseguire col Doppler.
- Pannello del satellite: cifre a larghezza fissa (tnum di Bahnschrift) e locatore in carattere
  monospaziato, i valori non ballano più.
- Pannello del satellite: «AOS/LOS fra» al posto del locatore, il locatore accanto a «Sole».
- Icona: i due pannelli solari del CubeSat sullo stesso asse.

## 0.5.3 — 19/12/2026

- Slider ridisegnati nello stile GroundSat: binario sottile, parte attiva in verde sfumato,
  cursore a pallino verde con alone (tema proprio al posto di quello Fluent).

## 0.5.2 — 19/12/2026

- Demodulatore SDR USB/LSB/CW/FM: canale audio separato a 48 kS/s sul downlink corretto per il
  Doppler (indipendente dal riquadro della cascata), filtro complesso a 255 prese che tiene una
  sola banda laterale (USB/LSB 300…2700 Hz, CW ±250 Hz attorno alla nota di 700 Hz), AGC di picco;
  FM con discriminatore a quadratura e deenfasi. Ricampionamento a 48 kHz e uscita sulla scheda
  audio predefinita (NAudio, WinMM). Il modo è quello del selettore del pannello.
- Impostazioni › SDR: scelta dell'uscita audio (la predefinita di Windows può essere il codec USB
  della radio); l'SDR acceso riparte subito con le nuove impostazioni.
- Pannello SDR: slider «AF» (volume, a zero muto); «Guadagno» diventa «RF».

## 0.5.1 — 19/12/2026

- Cascata SDR nella finestra principale, fra mappa e prossimi passaggi: il tasto «SDR» la apre
  (la mappa cede il 25% dell'altezza) e avvia il ricevitore. Una sola cascata, con l'ampiezza
  scelta da uno slider fra 3 kHz e tutta la banda: fino a 40 kHz dallo zoom corretto per il
  Doppler, oltre dal ritaglio dello spettro largo centrato sul downlink. Guadagno e START/STOP
  sul pannello; sorgente, velocità, preset e bias-tee nella nuova scheda Impostazioni › SDR.
  La finestra SDR separata non c'è più.
- Cascata come in SkyRoof: il riquadro di frequenze resta fermo, centrato sul downlink nominale,
  e il Doppler muove il cursore del downlink; scala sempre in MHz assoluti (100 Hz nelle ampiezze
  strette). Se il cursore arriva al 40% dal centro (ampiezze sotto il Doppler) il riquadro salta
  una volta, lasciandolo dal lato da cui la deriva lo farà riattraversare.
- Pannello SDR: selettore del modo (Auto, USB, LSB, CW, FM). Auto segue il modo SatNOGS del
  trasmettitore; una scelta a mano vale per quel trasmettitore e si ricorda. Il modo, con la sua
  banda e la provenienza, è scritto nella riga del pannello e regola la banda grigia della cascata.
- Prossimi passaggi più compatti: 11,5 pt, righe da 18 px.
- Tolto il piede: i messaggi compaiono per 10 s in basso a sinistra sulla mappa, al posto del
  suggerimento d'uso; lo stato del catalogo TLE è anche nel suggerimento della versione.
- Slider nel verde dello stile.
- IC-7000: il display saltava ogni pochi secondi fra RX e TX. Il TX (VFO B) si scrive solo
  selezionandolo, perché la radio non accetta il comando 25 (letto: FA); ora si riscrive a
  passi più larghi, 50 Hz in SSB/CW (regolabile in Impostazioni › Radio) e 500 Hz in FM,
  mentre l'RX resta al passo normale.
- Mappa: allo zoom minimo il mondo riempie la larghezza una volta sola; con la cascata aperta
  (vista più larga di 2:1) non compaiono più due copie affiancate.
- Mappa: tolta la linea verticale spuria sui footprint che contengono un polo (era la chiusura
  del poligono, ora usata solo per il riempimento).

## 0.5.0 — 19/12/2026

Fase 5: SDR.

- Sorgente SDR astratta (`ISdrSource`): waterfall, Doppler e i futuri decoder lavorano solo su
  quella. Prima implementazione: Airspy R2 / Mini con libairspy 1.0.9 (I/Q float32, campioni
  impacchettati a 12 bit, preset di guadagno Linearity / Sensitivity 0…21, bias-tee).
  Sorgente simulata per provare senza hardware.
- DSP: oscillatore numerico a fase continua, decimatore FIR (Blackman-Harris, prodotto scalare
  vettoriale), FFT radix-2, analizzatore di spettro in dBFS con media esponenziale.
- Finestra SDR (tasto «SDR»): banda intera con il centro fisso poco sotto il downlink nominale e
  zoom di 48 kHz con il segnale del satellite tenuto fermo al centro; il Doppler è ricalcolato ogni
  50 ms dalla posizione del satellite, nella strategia FULL / RX / TX / ISO in uso. Banda passante
  disegnata secondo il modo (USB sopra, LSB sotto). Clic su banda o zoom = manopola della radio.
- Carico misurato su i7-4770: circa 12% di un core a 2,5 MS/s, 45% a 10 MS/s.
- `airspy.dll`, `libusb-1.0.dll`, `pthreadVC2.dll` in `lib/win-x64` (licenze in quel README).

## 0.4.2 — 19/12/2026

- Riga dei valori del pannello ROTORE · CAT: «AZ» ed «EL» alla stessa altezza del valore (14 pt),
  staccati di 6 px, tutto allineato sulla linea di base insieme ad «ant».

## 0.4.1 — 19/12/2026

- Pannello ROTORE · CAT senza sovrapposizioni: fascia riservata alla riga di stato in alto e ai
  valori in basso, bussola dimensionata sulla propria metà (prima usciva a sinistra e finiva sotto
  lo stato nelle finestre alte), quarto di cerchio dell'elevazione centrato nella sua metà e sulla
  stessa linea mediana, margini fissi di 6 px.

## 0.4.0 — 19/12/2026 · fase 4: server e PstRotator

- Server compatibile **rigctld** di Hamlib (TCP 4532): gli altri programmi leggono la frequenza RX
  già corretta per il Doppler, il modo, lo split e il TX; sintonizzando da fuori (`F`) si sceglie
  dove ascoltare nel transponder, come con la manopola. PTT e uplink non si comandano da fuori.
  Risposte ricalcate su rigctld 4.7 e provate con il client Hamlib vero (`rigctld -m 2`,
  NET rigctl), compreso il `dump_state` con la chiusura `done`.
- Server compatibile **rotctld** (TCP 4533): `p`, `P`, `S`, `K` con i limiti del rotore;
  un movimento chiesto da fuori spegne TRACK.
- Server **UDP come PstRotator** (porta 12000, risposte sulla 12001): AZIMUTH, ELEVATION, STOP,
  PARK, TRACK, AZ?, EL?, MODE?, dal manuale di PstRotator («UDP Control»).
- Rotore **attraverso PstRotator**: nuovo controller nella scheda Rotore, GroundSat manda azimut ed
  elevazione all'UDP Control di PstRotator e legge la posizione con AZ?/EL?, così pilota ogni
  rotore che PstRotator conosce.
- Nuova scheda «Rete» nelle Impostazioni (server spenti di predefinito, accesso solo da questo PC
  o dalla rete locale); avviso se una porta è già occupata.

## 0.3.0 — 19/12/2026 · fase 3: CAT

- Controllo della radio con scelta fra Icom IC-7000 (predefinita), Kenwood TS-2000 e Icom IC-9700,
  scheda «Radio» nelle Impostazioni (porta, velocità, indirizzo CI-V, passo, manopola, modi) e tasto
  CAT nel pannello, sempre spento all'avvio e sospeso col tempo simulato.
- IC-7000: half duplex, RX sul VFO A e TX sul VFO B in split (07 00/01, 0F 01); mentre trasmette
  (1C 00) GroundSat non legge e non scrive.
- IC-9700: modo satellite (16 5A 01), MAIN = uplink, SUB = downlink (07 D0/D1 + 05).
- TS-2000: modo satellite acceso con TRACE spento (comando SA), FA = downlink, FB = uplink come da
  manuale; i modi restano quelli della memoria satellite.
- Frequenze RX/TX dalla strategia Doppler, arrotondate al passo e riscritte solo quando cambiano.
  Girando la manopola dell'RX si sceglie dove ascoltare nel passabanda e il TX segue; in ISO la
  manopola fissa il nuovo RX. Il servizio non riscrive la frequenza appena cambiata dall'operatore
  finché l'applicazione non l'ha recepita.
- Modi USB/LSB/FM/CW ricavati dal database SatNOGS (transponder invertente: salita nella banda
  laterale opposta).
- Messaggi delle porte seriali in italiano (porta non trovata, porta occupata).

## 0.2.0 — 19/12/2026 · fase 2: rotore

- Rotore Yaesu GS-232 (A e B) su porta seriale: ARCO (solo azimut, provato sul rotore vero su COM3:
  lettura, movimento e STOP) ed ERC-M o simili per azimut ed elevazione (comandi `W`/`C2`).
- Lettura della posizione ogni secondo in un thread proprio, ricollegamento automatico;
  lancetta ambra dell'antenna nella bussola e nel quarto di cerchio.
- TRACK insegue il satellite selezionato e, pochi minuti prima dell'AOS, porta l'antenna
  sull'azimut di levata; per ogni passaggio sceglie da che parte del Nord stare (fine corsa 360°
  o fino a 450° con la sovrapposizione), muove solo oltre la tolleranza, è sospeso col tempo
  simulato ed è sempre spento all'avvio. PARK porta in parcheggio, STOP ferma subito.
- Scheda «Rotore» nelle Impostazioni: porta, velocità, elevazione sì/no, fine corsa, tolleranza,
  anticipo sull'AOS, parcheggio.

## 0.1.3 — 19/12/2026

- Pannello ROTORE · CAT al posto dell'elenco satelliti: bussola dell'azimut e quarto di cerchio
  dell'elevazione (verde il satellite, ambra l'antenna quando il rotore sarà collegato) e i tasti
  della strategia Doppler FULL / RX / TX / ISO, con i criteri proposti per OscarWatch (PR #351):
  ISO solo sui transponder lineari SSB/CW, RX fermo dove si trova all'ingresso in ISO e TX che
  assorbe tutto il Doppler; la scelta è salvata solo quando la fa l'operatore. La riga RX/TX del
  pannello dati segue la strategia ("RX fisso" / "TX fisso" dove non si corregge).
- Satelliti e preferiti (ricerca, ★, «Aggiorna TLE», satellite seguito) spostati nella nuova scheda
  «Satelliti» delle Impostazioni; le modifiche valgono con «Salva».
- Linea temporale: 2 ore di predefinito, 90° sul bordo superiore, grafico più alto, tratti più sottili.
- Beacon, transceiver e transponder di ogni satellite dal database SatNOGS (lo stesso di SkyRoof),
  scaricati con i TLE in `%APPDATA%\GroundSat\transmitters.json`; al primo avvio, se c'è,
  si usa la copia di SkyRoof.
- File separato dell'utente `transmitters-user.json` (pulsante «File»), stesso formato: aggiunge
  trasmettitori o sostituisce quelli di SatNOGS con lo stesso uuid.
- Menu a tendina nel pannello del satellite (transponder attivi in verde, non attivi in grigio);
  la scelta è ricordata per ogni satellite. La riga Doppler mostra RX ↓ e TX ↑ già corretti
  per il trasmettitore scelto.
- Tabella dei passaggi: nome del satellite selezionato in verde grassetto.

## 0.1.2 — 19/12/2026

- Ora locale predefinita per tabella dei passaggi, linea temporale e radar; si torna all'UTC
  con l'opzione nelle Impostazioni (l'orologio in alto mostra sempre entrambe).
- Icona del programma: la Terra in basso, un CubeSat in cielo, stelle e onde radio
  (disegnata da `tools/make_icon.py`), su eseguibile, finestre e README.

## 0.1.1 — 19/12/2026

- Linea temporale dei passaggi sotto la tabella (idea di SkyRoof): una collina per passaggio con
  l'elevazione nel tempo e il nome al culmine, colori fissi per satellite, linea dell'ora attuale;
  rotella per l'intervallo (30 min – 24 h), trascinamento nel tempo, doppio clic per tornare
  all'ora attuale, clic per selezionare il satellite.
- Corretto: il propagatore SGP4 usava campi interni come appoggio, e il calcolo dei passaggi in
  background poteva corrompere i risultati mostrati in tempo reale; ora ogni satellite è protetto.
- Finestra iniziale 1560×1000; radar 280 px; pannello dati su tutta l'altezza disponibile.

## 0.1.0 — 19/12/2026 — Fase 1, tracker visuale

- Mappa del mondo che si avvolge su se stessa: trascinamento in ogni direzione, zoom con la rotella
  attorno al cursore, tasti +/−, tutto il mondo, centra sul QTH, segui il satellite; la vista è
  ritrovata alla riapertura (richiesta di Ivo I6IBE).
- Giorno e notte con le foto NASA (Blue Marble, Black Marble) mascherate dall'altezza del Sole,
  crepuscolo sfumato; Sole e Luna sulla mappa; reticolo con etichette.
- Footprint di tutti i preferiti o del solo selezionato, disegnati attraverso l'antimeridiano e
  attorno ai poli; traccia al suolo (mezza orbita passata, un'orbita futura).
- Radar del cielo dal QTH con il passaggio in corso o il prossimo del satellite selezionato.
- Pannello dati: azimut, elevazione, distanza, velocità radiale, Doppler a 145,9 e 435 MHz, quota,
  velocità, sottopunto e locatore, footprint, eclisse, conto alla rovescia AOS/LOS.
- Tabella dei passaggi dei preferiti nelle 24 ore (UTC o ora locale) con stato in tempo reale.
- Catalogo TLE da CelesTrak (amateur, cubesat, weather, stations) con copia locale e
  aggiornamento automatico; elenco satelliti con ricerca e preferiti.
- Tempo simulato (±1, ±10 minuti) indicato in ambra.
- Impostazioni: nominativo, QTH da locatore o coordinate, quota, elevazione minima.
- Nucleo: conversioni TEME/ECEF/geodetiche WGS-84, angoli di vista con velocità radiale,
  Sole e Luna, locatore Maidenhead, geometria del footprint, previsione dei passaggi; 24 test.

## 0.0.1 — 19/12/2026 — Fase 0

- Struttura della soluzione: `GroundSat.Core`, `GroundSat.App` (Avalonia 11.3), `GroundSat.Core.Tests`.
- SGP4/SDP4 di Vallado portato in C#, con lettura dei TLE, data giuliana e tempo siderale IAU-82.
- Test di verifica sui 33 casi ufficiali (SGP4-VER.TLE / tcppver.out): 666 stati, scarto massimo 1,2e-7 km.
- Finestra iniziale con ora UTC, JD e tempo siderale nello stile grafico dei programmi I2KBD.
- Pubblicazione come singolo `GroundSat.exe` autosufficiente; GitHub Actions con test e artefatto.
- Licenza AGPL-3.0.
