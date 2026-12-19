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

### Foto della Terra
`src/GroundSat.App/Assets/Maps/earth-day.jpg` e `earth-night.jpg`: **NASA Earth Observatory**,
Blue Marble Next Generation con topografia e batimetria (agosto 2004) e Black Marble, Night Lights 2012.
Immagini NASA di libero uso con citazione della fonte; non implicano alcuna approvazione della NASA.
Le riduzioni a 8192×4096 di partenza sono quelle preparate per il progetto Aurora (vedi sotto),
ridotte ancora a 4096×2048 per GroundSat.

### Librerie native dell'Airspy
`lib/win-x64/airspy.dll`: **libairspy** (airspyone_host, <https://github.com/airspy/airspyone_host>),
licenza BSD a 3 clausole, Copyright (c) 2013 Michael Ossmann, (c) 2012 Jared Boone,
(c) 2014 Youssef Touil, (c) 2014 Benjamin Vernoux, (c) 2015 Ian Gilmour.
`libusb-1.0.dll` (libusb, LGPL-2.1) e `pthreadVC2.dll` (pthreads-win32, LGPL-2.1), collegate
dinamicamente. Dettagli in `lib/win-x64/README.md`.

### Uscita audio
**NAudio** (NAudio.Core e NAudio.WinMM, <https://github.com/naudio/NAudio>), licenza MIT,
Copyright (c) 2020 Mark Heath: riproduzione dell'audio demodulato su Windows.

## Programmi di riferimento

GroundSat nasce dal confronto con questi programmi, che ne hanno ispirato le funzioni
(vedi `docs/01_Confronto_e_Specifiche.md`):

- **Orbitron**: Sebastian Stoff
- **SkyRoof**: Alex Shovkoplyas VE3NEA (AGPL-3.0)
- **OscarWatch**: Peter Goodhall MM9SQL (AGPL-3.0)
- **PstRotator**: Codrut Buda YO3DMU
- **Aurora**: Tiziano Cassone IU3WJQ (GPL-3.0, <https://github.com/wifi75/Aurora>): la sua mappa dei
  satelliti, segnalata da Ivo I6IBE, ha ispirato la mappa trascinabile con la notte illuminata.
  Nessuna riga del suo codice è usata in GroundSat.

Il codice ripreso o adattato da SkyRoof o OscarWatch, se e quando avverrà, sarà indicato
qui e nell'intestazione dei file interessati, come richiesto dalla licenza AGPL-3.0.
