# Changelog

## 0.0.1 — 19/12/2026 — Fase 0

- Struttura della soluzione: `GroundSat.Core`, `GroundSat.App` (Avalonia 11.3), `GroundSat.Core.Tests`.
- SGP4/SDP4 di Vallado portato in C#, con lettura dei TLE, data giuliana e tempo siderale IAU-82.
- Test di verifica sui 33 casi ufficiali (SGP4-VER.TLE / tcppver.out): 666 stati, scarto massimo 1,2e-7 km.
- Finestra iniziale con ora UTC, JD e tempo siderale nello stile grafico dei programmi I2KBD.
- Pubblicazione come singolo `GroundSat.exe` autosufficiente; GitHub Actions con test e artefatto.
- Licenza AGPL-3.0.
