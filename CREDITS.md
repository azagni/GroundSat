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

### Libreria nativa dell'RTL-SDR
`lib/win-x64/rtlsdr.dll`: **librtlsdr** di Osmocom nel ramo di RTL-SDR Blog
(<https://github.com/rtlsdrblog/rtl-sdr-blog>), licenza GPL-2.0 o successiva, Copyright (C) 2012-2014 Steve Markgraf,
Dimitri Stolnikov e altri. Versione, sorgenti e modo di compilarla in `lib/win-x64/README.md`.

### Flusso solare
Osservazioni della rete RSTN dell'aeronautica degli Stati Uniti, pubblicate da NOAA / Space Weather Prediction Center
(<https://services.swpc.noaa.gov>).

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
- **Noise Meter per tinySA**: Ivan De Cesaris IZ0JNY, DC-Lab (GPL-3.0, <https://github.com/IZ0JNY/noise-meter-tinysa>):
  ha ispirato la pagina Noise Meter della scheda Misure. Nessuna riga del suo codice è usata in GroundSat.

Da **OscarWatch** viene l'elenco dei satelliti consigliati (numero NORAD e nome) in
`src/GroundSat.Core/Tracking/RecommendedSatellites.cs`, ricavato da `satellite_database.json`, commit 8e740a6 dell'1/1/2027:
Copyright (c) 2026 Peter Goodhall (MM9SQL), AGPL-3.0-or-later, <https://github.com/magicbug/OscarWatch-Tracker>.
GroundSat è un programma indipendente, non affiliato a OscarWatch né approvato dal suo autore, e non usa i suoi server.

**Satellite status data: AMSAT, <https://status.amsat.org>** (CC BY 4.0): le segnalazioni dei radioamatori sullo stato dei satelliti, riassunte per
satellite e modo. L'idea di usarle viene da **OrbitHub** di Christian Henkel DL7AG (MIT, <https://github.com/OrbitHubApp/orbithub>); nessuna riga del suo
codice è usata in GroundSat.

Altro codice ripreso o adattato da SkyRoof o OscarWatch, se e quando avverrà, sarà indicato
qui e nell'intestazione dei file interessati, come richiesto dalla licenza AGPL-3.0.

## ft8_lib (tabelle del protocollo FT4)

Da ft8_lib (https://github.com/kgoba/ft8_lib) vengono le tabelle costanti del protocollo FT4 in
`src/GroundSat.Core/Decoders/Ft4Codec.cs`: controlli di parità LDPC (174,91), sincronismi di Costas, codice di Gray e
sequenza di mascheramento. Il resto del decoder è scritto per GroundSat.

MIT License

Copyright (c) 2018 Kārlis Goba

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation
files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy,
modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the
Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
