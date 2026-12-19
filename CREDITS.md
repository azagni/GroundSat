# Crediti

## Codice e dati di terzi

### SGP4 / SDP4
`src/GroundSat.Core/Orbit/Sgp4.cs` è un port in C# del propagatore di **David Vallado**,
codice di accompagnamento di *Fundamentals of Astrodynamics and Applications* e dell'articolo
Vallado, Crawford, Hujsak, Kelso, *Revisiting Spacetrack Report #3*, AIAA 2006-6753.
Il port segue anche la traduzione Python di **Brandon Rhodes**
([python-sgp4](https://github.com/brandon-rhodes/python-sgp4), licenza MIT,
Copyright © 2012–2016 Brandon Rhodes).

### Casi di verifica
`tests/GroundSat.Core.Tests/Data/SGP4-VER.TLE` e `tcppver.out` sono i file di verifica
ufficiali pubblicati con l'articolo AIAA 2006-6753 (distribuiti anche da CelesTrak e da
python-sgp4), riprodotti senza modifiche.

## Programmi di riferimento

GroundSat nasce dal confronto con questi programmi, che ne hanno ispirato le funzioni
(vedi `docs/01_Confronto_e_Specifiche.md`):

- **Orbitron**: Sebastian Stoff
- **SkyRoof**: Alex Shovkoplyas VE3NEA (AGPL-3.0)
- **OscarWatch**: Peter Goodhall MM9SQL (AGPL-3.0)
- **PstRotator**: Codrut Buda YO3DMU

Il codice ripreso o adattato da SkyRoof o OscarWatch, se e quando avverrà, sarà indicato
qui e nell'intestazione dei file interessati, come richiesto dalla licenza AGPL-3.0.
