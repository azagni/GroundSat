# Avviso sul codice originale di GroundSat

Copyright © 2026 Alberto Zagni, I2KBD

GroundSat è distribuito con licenza [GNU Affero General Public License v3.0 o successiva](LICENSE) (AGPL-3.0-or-later).
Questo avviso contiene i **termini aggiuntivi** previsti dalla sezione 7, lettere (b) e (c), della licenza. Non toglie nessuno
dei diritti che la licenza concede.

## A che cosa si applica

Al codice originale, sviluppato per GroundSat da Alberto Zagni I2KBD, delle funzioni seguenti:

| Funzione | File |
|---|---|
| **Identificazione dei satelliti** da ora, frequenza e curva Doppler (scheda Identifica) | `src/GroundSat.Core/Tracking/SatIdentifier.cs`, `src/GroundSat.Core/Tracking/DriftFit.cs`, `src/GroundSat.App/MainWindow.Identify.cs` |
| **Doppler sulla cascata**: waterfall con il Doppler cancellato e SOLO DOPPLER, che toglie i segnali fermi in frequenza | `src/GroundSat.Core/Sdr/PassWaterfall.cs`, `src/GroundSat.Core/Sdr/FixedSignalFilter.cs` |
| **Identificazione multipla** dei satelliti presenti sulla banda (scheda Candidati) | `src/GroundSat.Core/Tracking/BandWatch.cs`, `src/GroundSat.App/Controls/BandWatchView.cs`, `src/GroundSat.App/MainWindow.Multi.cs` |

L'intestazione di ognuno di questi file rimanda qui. I programmi che hanno ispirato GroundSat e le librerie di terzi, che
conservano le loro licenze, sono in [CREDITS.md](CREDITS.md).

## Termini aggiuntivi

Chi distribuisce questo codice, o un programma che ne contiene una parte, anche modificata:

1. **conserva l'indicazione dell'autore** (sezione 7(b)): le intestazioni dei file, questo avviso e, nelle note legali mostrate dal
   programma, se ne ha, la dicitura
   «Contiene codice di GroundSat, © 2026 Alberto Zagni I2KBD, https://github.com/azagni/GroundSat»;
2. **non ne travisa l'origine** e **indica le versioni modificate come tali** (sezione 7(c)), in modo che non si confondano con
   l'originale.

## Che cosa chiede già la licenza

In breve, e senza sostituire il testo di [LICENSE](LICENSE): chi distribuisce un programma che contiene questo codice, o ne offre in
rete una versione modificata, deve renderne disponibili i sorgenti con la stessa licenza.

Per usi non compatibili con la AGPL-3.0 occorre un accordo scritto con l'autore.

---

## Notice (English)

GroundSat is licensed under the GNU AGPL, version 3 or later. For the original code listed in the table above (satellite
identification, Doppler processing on the waterfall, identification of multiple satellites on a band), developed for GroundSat by
Alberto Zagni I2KBD, the following **additional terms under section 7(b) and 7(c)** apply. Anyone conveying this code, or a work
containing any part of it, modified or not, must:

1. preserve the author attribution: the file headers, this notice and, in the Appropriate Legal Notices displayed by the work, if any,
   the text "Contains code from GroundSat, © 2026 Alberto Zagni I2KBD, https://github.com/azagni/GroundSat";
2. not misrepresent the origin of the code, and mark modified versions as different from the original.

These terms do not remove any right granted by the license. Uses not compatible with the AGPL-3.0 require a written agreement with the
author.
