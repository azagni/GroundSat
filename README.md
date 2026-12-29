<img src="src/GroundSat.App/Assets/Icon/groundsat-256.png" alt="GroundSat" width="128" align="right">

# GroundSat

Programma open source di inseguimento satellitare per radioamatori: tracking, rotore,
Doppler/CAT, ricezione SDR e decodifica in un'unica applicazione.
Nasce come sintesi di Orbitron, SkyRoof, OscarWatch e PstRotator
(confronto e specifiche in [docs/01_Confronto_e_Specifiche.md](docs/01_Confronto_e_Specifiche.md)).

*Open-source satellite tracking for radio amateurs: tracking, rotator, Doppler/CAT,
SDR reception and decoding in a single application. Documentation is in Italian for now.*

Autore: Alberto Zagni, I2KBD.

**Manuale utente:** [docs/manuale/MANUALE.md](docs/manuale/MANUALE.md) · PDF da stampare:
[GroundSat_Manuale.pdf](docs/manuale/GroundSat_Manuale.pdf).

## Stato

**Fase 5, SDR (v0.5.0).**

- Mappa del mondo trascinabile in ogni direzione, che si avvolge su se stessa, con zoom,
  inseguimento del satellite e giorno/notte dalle foto NASA.
- Footprint e traccia al suolo, radar del cielo dal QTH, pannello dati, tabella e grafico dei
  passaggi, tempo simulato, ora locale o UTC.
- Ascolto automatico con l'SDR di tutti i satelliti della banda, fino a 32 insieme, con l'immagine del waterfall corretta per il Doppler di quelli che trasmettono.
- Misure a 10 GHz sulla IF di un transverter: Noise Meter per puntare parabola e illuminatore, e misura guidata di Sole e Luna
  (cifra di rumore, G/T, guadagno ed efficienza).
- Beacon e transponder di ogni satellite dal database SatNOGS, più un file dell'utente;
  strategia Doppler FULL / RX / TX / ISO (isofrequenza).
- Rotore GS-232 (ARCO, ERC-M) con TRACK, PARK e STOP.
- CAT per Icom IC-7000 (half duplex, split VFO A/B), Kenwood TS-2000 e Icom IC-9700
  (modo satellite, full duplex); la manopola della radio sceglie dove ascoltare nel transponder.
- Server compatibili rigctld e rotctld di Hamlib e UDP di PstRotator per gli altri programmi;
  rotore pilotabile anche attraverso PstRotator.
- Cascata SDR sotto la mappa con Airspy R2 / Mini (libairspy nativa) o chiavetta RTL-SDR (librtlsdr nativa): segnale del satellite
  come cursore che segue il Doppler su un riquadro di frequenze fermo (come SkyRoof); ampiezza
  da 3 kHz a tutta la banda; un clic sintonizza come la manopola della radio. Demodulatore
  USB/LSB/CW/FM con AGC sul downlink corretto per il Doppler e audio sulla scheda predefinita.
  Sorgente simulata per provare senza hardware.
- Nucleo `GroundSat.Core`: SGP4/SDP4 verificato sui 33 casi ufficiali di Vallado
  (scarto massimo 1,2·10⁻⁷ km), coordinate, Sole e Luna, passaggi, locatore, Doppler, rotore, CAT, DSP;
  73 test automatici.

| Fase | Contenuto |
|---|---|
| 0 | Repository, struttura, SGP4 verificato, CI |
| 1 | Tracker visuale: TLE, mappa, radar, dati, passaggi |
| 2 | Rotore: GS-232, SPID, EasyComm, flip, park |
| 3 | Doppler + CAT, database transponder |
| 4 | Server rigctld/rotctld, UDP compatibile PstRotator |
| 5 | SDR (Airspy nativo, poi SoapySDR), waterfall con Doppler corretto |
| 6 | Doppler ad anello chiuso, decoder come plugin |
| 7 | HEO, EME, microonde, telemetria |

## Compilazione

Serve l'SDK [.NET 10](https://dotnet.microsoft.com/download).

```powershell
.\build.ps1            # compila ed esegue i test
.\build.ps1 run        # avvia l'applicazione
.\build.ps1 publish    # crea un unico GroundSat.exe autosufficiente (win-x64)
```

Se Windows rifiuta lo script («l'esecuzione di script è disabilitata»):

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1 publish
```

Oppure direttamente:

```powershell
dotnet test GroundSat.slnx "-p:Platform=Any CPU"
```

Il parametro `Platform` evita il fallimento della compilazione sui PC in cui la variabile
d'ambiente `PLATFORM` ha un valore non standard. Se i sorgenti stanno in Dropbox o OneDrive,
`bin` e `obj` vengono messi in `%USERPROFILE%\build\GroundSat`.

Ogni push su `main` compila, esegue i test e produce `GroundSat.exe` come artefatto
di GitHub Actions.

## Struttura

```
src/GroundSat.Core     nucleo: orbita, tempo (poi Doppler, passaggi, database)
src/GroundSat.App      interfaccia Avalonia
tests/                 test automatici e dati di verifica
docs/                  specifiche e documentazione
```

## Licenza

[GNU Affero General Public License v3.0 o successiva](LICENSE). Crediti in [CREDITS.md](CREDITS.md).

Per il codice originale di identificazione dei satelliti, Doppler sulla cascata e identificazione multipla valgono i termini
aggiuntivi di [NOTICE.md](NOTICE.md): conservare l'indicazione dell'autore e segnalare le versioni modificate.
