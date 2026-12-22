# GroundSat - genera il PDF del manuale utente da docs/manuale/MANUALE.md
# Uso:  python tools/manuale_pdf.py
# Serve: pip install markdown pymupdf; Microsoft Edge (stampa headless).
# La copertina si stampa a parte (pagina senza margini) e si unisce davanti al testo.
import os, re, shutil, subprocess, sys, tempfile, time, markdown, pymupdf

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DOC = os.path.join(ROOT, "docs", "manuale")
SRC = os.path.join(DOC, "MANUALE.md")
TMP = tempfile.gettempdir()
HTML = os.path.join(TMP, "groundsat_manuale_stampa.html")
PDF = os.path.join(DOC, "GroundSat_Manuale.pdf")
EDGE = [r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        r"C:\Program Files\Microsoft\Edge\Application\msedge.exe"]

CSS = """
@page { size: A4; margin: 16mm 14mm 18mm 14mm;
        @bottom-center { content: "GroundSat · Manuale utente · pagina " counter(page) " di " counter(pages);
                         font: 8.5pt Bahnschrift, 'Segoe UI', sans-serif; color: #6b7785; } }
html { -webkit-print-color-adjust: exact; print-color-adjust: exact; }
body { margin: 0; font: 10pt/1.45 'Segoe UI', Bahnschrift, Arial, sans-serif; color: #1b1f24; }
h1, h2, h3 { font-family: Bahnschrift, 'Segoe UI', sans-serif; color: #0f5d0f; }
h1 { font-size: 24pt; margin: 0 0 4pt; border-bottom: 3px solid #39ff14; padding-bottom: 4pt; }
h2 { font-size: 15pt; break-before: page; border-bottom: 1.5px solid #39ff14; padding-bottom: 3pt; margin-top: 0; }
h3 { font-size: 12pt; margin: 14pt 0 4pt; break-after: avoid; }
p, li { orphans: 3; widows: 3; }
img { max-width: 100%; border-radius: 6px; break-inside: avoid; display: block; margin: 6pt auto 10pt; }
table { border-collapse: collapse; width: 100%; margin: 6pt 0 10pt; font-size: 9pt; break-inside: auto; }
tr { break-inside: avoid; }
th { background: #111318; color: #39ff14; text-align: left; font-family: Bahnschrift, sans-serif; font-weight: 600; }
th, td { border: 1px solid #c9d1d9; padding: 3pt 5pt; vertical-align: top; }
tr:nth-child(even) td { background: #f3f6f8; }
code { font: 9pt Consolas, monospace; background: #eef2f5; padding: 0 3px; border-radius: 3px; }
blockquote { border-left: 4px solid #ff9500; margin: 8pt 0; padding: 2pt 10pt; color: #444; background: #fff6ea; }
hr { border: 0; border-top: 1px solid #c9d1d9; margin: 12pt 0; }
a { color: #0f5d0f; text-decoration: none; }
/* copertina: stampata a parte, pagina senza margini */
.copertina { height: 297mm; overflow: hidden; box-sizing: border-box; background: #0b0c0f; color: #e6edf3;
             text-align: center; padding-top: 38mm;
             font-family: Bahnschrift, 'Segoe UI', sans-serif; }
.copertina img { width: 95mm; margin: 0 auto 6mm; border-radius: 0; }
.copertina .cop-titolo { font-size: 46pt; color: #39ff14; border: 0; margin: 0; padding: 0; letter-spacing: 1pt; }
.copertina .cop-sotto { font-size: 22pt; color: #e6edf3; margin: 2mm 0 10mm; }
.copertina .cop-desc { font-size: 12pt; color: #9aa7b4; line-height: 1.5; margin: 0 0 22mm; }
.copertina .cop-ver { font-size: 15pt; color: #39ff14; margin: 0 0 3mm; }
.copertina .cop-autore { font-size: 14pt; margin: 0 0 18mm; }
.copertina .cop-lic { font-size: 10.5pt; color: #9aa7b4; line-height: 1.6; }
/* seconda pagina: la descrizione in alto, l'indice al centro del foglio (area utile 297 - 16 - 18 mm) */
.pag-indice { height: 262mm; display: grid; grid-template-rows: 1fr auto 1fr; overflow: hidden; }
.pag-indice h2 { break-before: avoid; }
.pag-indice .indice { width: 120mm; margin: 0 auto; }
.pag-indice .indice h2 { text-align: center; }
.pag-indice .indice ol { margin: 5mm 0 0; padding-left: 9mm; font-size: 11pt; line-height: 1.75; }
.pag-indice .indice a { display: flex; align-items: baseline; gap: 2mm; }
.pag-indice .indice a i { flex: 1; border-bottom: 1px dotted #9aa7b4; }
.pag-indice .indice a b { font-weight: 400; color: #1b1f24; min-width: 6mm; text-align: right; font-variant-numeric: tabular-nums; }
"""


def wait_pdf(path, seconds=60):
    """Il processo lanciato può finire prima della stampa: aspetta che il PDF ci sia e si apra."""
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        try:
            with pymupdf.open(path) as d:
                if d.page_count > 0:
                    return
        except Exception:
            pass
        time.sleep(0.3)
    sys.exit(f"Edge non ha scritto {path} in {seconds} s")


def chapters(path):
    """Pagina di ogni capitolo nel PDF del testo: {numero: (indice della pagina da 0, titolo)}, dai titoli in corpo grande."""
    found = {}
    with pymupdf.open(path) as d:
        for p in d.pages(1):
            for b in p.get_text("dict")["blocks"]:
                for ln in b.get("lines", []):
                    t = "".join(x["text"] for x in ln["spans"]).strip()
                    m = re.match(r"(\d+)\. (.+)", t)
                    if m and ln["spans"][0]["size"] > 14:
                        found.setdefault(int(m[1]), (p.number, m[2]))
    return found


def main():
    md = open(SRC, encoding="utf-8").read()
    body = markdown.markdown(md, extensions=["tables", "toc", "sane_lists", "attr_list"])
    edge = next((e for e in EDGE if os.path.exists(e)), None)
    if edge is None:
        sys.exit("Microsoft Edge non trovato")
    # separa la copertina dal testo
    m = re.search(r'<div class="copertina".*?</div>', body, re.S)
    cover, text = m.group(0), body[:m.start()] + body[m.end():]
    # descrizione e indice, fino alla riga che precede il capitolo 1, in una pagina propria
    m = re.match(r'\s*(?P<desc>.*?)<hr />\s*(?P<ind><h2 id="indice">.*?</ol>)\s*<hr />', text, re.S)
    if m is None:
        sys.exit("Pagina dell'indice non trovata: struttura di MANUALE.md cambiata")
    entries = m["ind"].count("<li>")
    rest = text[m.end():]

    def with_index(pages):
        """Il testo con l'indice completo di numeri di pagina (al primo giro non si sanno ancora)."""
        n = iter(range(1, entries + 1))
        ind = re.sub(r'(<a href="#[^"]+">)(.*?)</a>',
                     lambda a: f'{a[1]}<span>{a[2]}</span><i></i><b>{pages.get(next(n), (0,))[0] + 1}</b></a>', m["ind"])
        return f'<div class="pag-indice"><div>{m["desc"]}</div><div class="indice">{ind}</div><div></div></div>' + rest

    base = "file:///" + DOC.replace("\\", "/") + "/"
    head = f'<!DOCTYPE html><html lang="it"><head><meta charset="utf-8"><base href="{base}"><title>GroundSat — Manuale utente</title><style>{CSS}'
    parts = [(cover, "@page { margin: 0; @bottom-center { content: none; } }"), (None, ""), (None, "")]
    pdfs = []
    pages = {}
    # profilo a parte: con Edge già aperto sul profilo normale la stampa headless può uscire senza scrivere il PDF
    profile = tempfile.mkdtemp(prefix="groundsat_edge_")
    for i, (content, extra) in enumerate(parts):
        if content is None:
            content = with_index(pages)
        html = f"{head}{extra}</style></head><body>{content}</body></html>"
        open(HTML, "w", encoding="utf-8").write(html)
        out = os.path.join(TMP, f"groundsat_manuale_{i}.pdf")
        if os.path.exists(out):
            os.remove(out)
        subprocess.run([edge, "--headless=new", "--disable-gpu", "--no-pdf-header-footer",
                        f"--user-data-dir={profile}",
                        f"--print-to-pdf={out}", "file:///" + HTML.replace("\\", "/")],
                       check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        wait_pdf(out)
        pdfs.append(out)
        if i > 0:
            before, pages = pages, chapters(out)
            if sorted(pages) != list(range(1, entries + 1)):
                sys.exit(f"Capitoli trovati nel PDF: {sorted(pages)}, voci dell'indice: {entries}")
    if pages != before:
        sys.exit("I capitoli hanno cambiato pagina fra i due giri di stampa")
    shutil.rmtree(profile, ignore_errors=True)
    os.remove(HTML)
    doc = pymupdf.open(pdfs[0])
    if doc.page_count > 1:
        doc.delete_pages(1, doc.page_count - 1)
    with pymupdf.open(pdfs[-1]) as t:
        doc.insert_pdf(t)
    # collegamenti dell'indice (la stampa di Edge non li conserva) e segnalibri; davanti c'è la copertina
    ip = doc[1]
    for x0, y0, x1, y1, w, *_ in ip.get_text("words"):
        k = re.fullmatch(r"(\d+)\.", w)
        if k and int(k[1]) in pages and y0 > 200:
            right = ip.rect.width / 2 + 60 / 25.4 * 72
            ip.insert_link({"kind": pymupdf.LINK_GOTO, "from": pymupdf.Rect(x0, y0, right, y1),
                            "page": pages[int(k[1])][0] + 1, "to": pymupdf.Point(0, 0)})
    doc.set_toc([[1, "Indice", 2]] + [[1, f"{n}. {t}", p + 2] for n, (p, t) in sorted(pages.items())])
    tmp = os.path.join(TMP, "groundsat_manuale_nuovo.pdf")
    doc.save(tmp, garbage=3, deflate=True)
    doc.close()
    with pymupdf.open(tmp) as d:
        if (n := len(d[1].get_links())) != entries:       # si contano solo nel file riaperto
            sys.exit(f"Collegamenti nell'indice: {n} invece di {entries}")
    for f in pdfs:
        os.remove(f)
    try:
        os.replace(tmp, PDF)
    except PermissionError:
        sys.exit(f"{PDF} è aperto in un altro programma: chiuderlo e rilanciare (nuova versione in {tmp})")
    print(PDF, os.path.getsize(PDF) // 1024, "kB")


if __name__ == "__main__":
    main()
