# GroundSat

Programma open source di inseguimento satellitare per radioamatori: tracking, rotore,
Doppler/CAT, ricezione SDR e decodifica in un'unica applicazione.
Nasce come sintesi di Orbitron, SkyRoof, OscarWatch e PstRotator
(confronto e specifiche in [docs/01_Confronto_e_Specifiche.md](docs/01_Confronto_e_Specifiche.md)).

*Open-source satellite tracking for radio amateurs: tracking, rotator, Doppler/CAT,
SDR reception and decoding in a single application. Documentation is in Italian for now.*

Autore: Alberto Zagni, I2KBD.

## Stato

**Fase 0, struttura del progetto (v0.0.1).**

- Nucleo orbitale `GroundSat.Core`: SGP4/SDP4 (port di Vallado), lettura TLE, data giuliana,
  tempo siderale.
- Verifica automatica contro i 33 casi ufficiali di Vallado (`SGP4-VER.TLE` / `tcppver.out`):
  666 stati confrontati, scarto massimo 1,2·10⁻⁷ km, codici d'errore identici.
- Applicazione `GroundSat.App` (Avalonia): finestra minima con ora UTC, JD e tempo siderale.

| Fase | Contenuto |
|---|---|
| 0 | Repository, struttura, SGP4 verificato, CI |
| 1 | Tracker visuale: TLE, mappa, radar, dati, passaggi |
| 2 | Rotore: GS-232, SPID, EasyComm, flip, park |
| 3 | Doppler + CAT, database transponder |
| 4 | Server rigctld/rotctld, UDP compatibile PstRotator |
| 5 | SDR (SoapySDR), waterfall con Doppler corretto |
| 6 | Doppler ad anello chiuso, decoder come plugin |
| 7 | HEO, EME, microonde, telemetria |

## Compilazione

Serve l'SDK [.NET 10](https://dotnet.microsoft.com/download).

```powershell
.\build.ps1            # compila ed esegue i test
.\build.ps1 run        # avvia l'applicazione
.\build.ps1 publish    # crea un unico GroundSat.exe autosufficiente (win-x64)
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
