# GroundSat - genera il PDF del manuale utente da docs/manuale/MANUALE.md
# Uso:  python tools/manuale_pdf.py
# Serve: pip install markdown; Microsoft Edge (stampa headless).
import os, subprocess, sys, markdown

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DOC = os.path.join(ROOT, "docs", "manuale")
SRC = os.path.join(DOC, "MANUALE.md")
HTML = os.path.join(DOC, "_manuale_stampa.html")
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
/* copertina: pagina a sé, scura, senza piè di pagina */
@page :first { margin: 0; @bottom-center { content: none; } }
.copertina { height: 290mm; overflow: hidden; box-sizing: border-box; background: #0b0c0f; box-shadow: 0 20mm 0 #0b0c0f; color: #e6edf3;
             text-align: center; padding-top: 38mm; break-after: page;
             font-family: Bahnschrift, 'Segoe UI', sans-serif; }
.copertina img { width: 95mm; margin: 0 auto 6mm; border-radius: 0; }
.copertina .cop-titolo { font-size: 46pt; color: #39ff14; border: 0; margin: 0; padding: 0; letter-spacing: 1pt; }
.copertina .cop-sotto { font-size: 22pt; color: #e6edf3; margin: 2mm 0 10mm; }
.copertina .cop-desc { font-size: 12pt; color: #9aa7b4; line-height: 1.5; margin: 0 0 22mm; }
.copertina .cop-ver { font-size: 15pt; color: #39ff14; margin: 0 0 3mm; }
.copertina .cop-autore { font-size: 14pt; margin: 0 0 18mm; }
.copertina .cop-lic { font-size: 10.5pt; color: #9aa7b4; line-height: 1.6; }
/* la descrizione e l'indice stanno nella seconda pagina */
h2#indice { break-before: avoid; }
"""


def main():
    md = open(SRC, encoding="utf-8").read()
    body = markdown.markdown(md, extensions=["tables", "toc", "sane_lists", "attr_list"])
    html = (f'<!DOCTYPE html><html lang="it"><head><meta charset="utf-8"><title>GroundSat — Manuale utente</title>'
            f'<style>{CSS}</style></head><body>{body}</body></html>')
    open(HTML, "w", encoding="utf-8").write(html)
    edge = next((e for e in EDGE if os.path.exists(e)), None)
    if edge is None:
        sys.exit("Microsoft Edge non trovato")
    url = "file:///" + HTML.replace("\\", "/")
    subprocess.run([edge, "--headless=new", "--disable-gpu", "--no-pdf-header-footer",
                    f"--print-to-pdf={PDF}", url], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    os.remove(HTML)
    print(PDF, os.path.getsize(PDF) // 1024, "kB")


if __name__ == "__main__":
    main()
