# Librerie native (Windows x64)

Copiate dagli «airspy host tools» v1.0.9 x64 ufficiali (airspy_host_tools_win32_x86_x64_v1_0_9).
Vengono messe accanto a `GroundSat.exe` e caricate solo quando si usa l'Airspy.

| File | Progetto | Licenza |
|---|---|---|
| `airspy.dll` | [airspyone_host](https://github.com/airspy/airspyone_host) (libairspy) | BSD a 3 clausole. Copyright (c) 2013 Michael Ossmann, (c) 2012 Jared Boone, (c) 2014 Youssef Touil, (c) 2014 Benjamin Vernoux, (c) 2015 Ian Gilmour |
| `libusb-1.0.dll` | [libusb](https://libusb.info) | LGPL-2.1 |
| `pthreadVC2.dll` | [pthreads-win32](https://sourceware.org/pthreads-win32/) | LGPL-2.1 |

Le due LGPL sono collegate dinamicamente e si possono sostituire con altre versioni compatibili.

## rtlsdr.dll (RTL-SDR)

`librtlsdr`, licenza GPL-2.0 o successiva, dal ramo di RTL-SDR Blog, <https://github.com/rtlsdrblog/rtl-sdr-blog>, tag
**v1.3.6** (commit `240bd0e1e6d9f64361b6949047468958cd08aa31`), senza modifiche ai sorgenti. Usa la stessa `libusb-1.0.dll` di
sopra e viene caricata solo quando si usa l'RTL-SDR. Compilata con MinGW-w64 (GCC 13):

```sh
gendef libusb-1.0.dll && x86_64-w64-mingw32-dlltool -d libusb-1.0.def -l libusb.a
# rtlsdr.def: "LIBRARY rtlsdr.dll", "EXPORTS" e le funzioni RTLSDR_API di include/rtl-sdr.h
x86_64-w64-mingw32-gcc -O2 -shared -s -static-libgcc -Drtlsdr_EXPORTS -I<cartella di libusb.h> -Iinclude \
  -Wl,--dynamicbase,--nxcompat,--high-entropy-va,--no-insert-timestamp \
  -o rtlsdr.dll src/librtlsdr.c src/tuner_*.c rtlsdr.def libusb.a
```
