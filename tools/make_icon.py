# GroundSat - satellite tracking for radio amateurs
# Copyright (C) 2026 Alberto Zagni I2KBD
# SPDX-License-Identifier: AGPL-3.0-or-later
"""
Disegna l'icona di GroundSat: la Terra in basso, un CubeSat in cielo, qualche stella.
Uso:  python tools/make_icon.py <cartella di uscita>
Produce groundsat.ico (16-256 px), groundsat-256.png e groundsat-1024.png.
Richiede Pillow.
"""
import math
import random
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

S = 1024          # lato di lavoro
SS = 2            # sovracampionamento per bordi puliti
W = S * SS
R_CORNER = 200 * SS


def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))


def hexc(h, a=255):
    h = h.lstrip('#')
    return (int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16), a)


def vertical_gradient(size, top, bottom):
    img = Image.new('RGBA', size)
    d = ImageDraw.Draw(img)
    for y in range(size[1]):
        d.line([(0, y), (size[0], y)], fill=lerp(top, bottom, y / (size[1] - 1)))
    return img


def p(x, y):
    return (x * SS, y * SS)


def main(out_dir: Path):
    out_dir.mkdir(parents=True, exist_ok=True)

    # ---------- cielo ----------
    img = vertical_gradient((W, W), hexc('#050b18'), hexc('#10254a'))

    # stelle (posizioni fisse), solo nella parte alta, lontane dal satellite
    rnd = random.Random(1993)  # anno di ITAMSAT
    d = ImageDraw.Draw(img)
    stars = []
    while len(stars) < 34:
        x, y = rnd.uniform(70, 954), rnd.uniform(70, 600)
        if 330 < x < 820 and 170 < y < 560:
            continue
        stars.append((x, y, rnd.choice([2.2, 2.8, 3.5, 4.5])))
    for x, y, r in stars:
        d.ellipse([p(x - r, y - r), p(x + r, y + r)], fill=hexc('#ffffff', 235))
    # tre stelle brillanti a quattro punte
    for x, y, r in [(180, 190, 26), (885, 470, 20), (120, 560, 16)]:
        for ang in (0, 90):
            a = math.radians(ang)
            dx, dy = math.cos(a), math.sin(a)
            d.polygon([p(x + dx * r, y + dy * r), p(x - dy * r * 0.14, y + dx * r * 0.14),
                       p(x - dx * r, y - dy * r), p(x + dy * r * 0.14, y - dx * r * 0.14)],
                      fill=hexc('#ffffff'))
        d.ellipse([p(x - r * .22, y - r * .22), p(x + r * .22, y + r * .22)], fill=hexc('#ffffff'))

    # ---------- Terra ----------
    cx, cy, rad = 512, 1530, 860          # cerchio grande: si vede solo la calotta in basso
    glow = Image.new('RGBA', (W, W), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.ellipse([p(cx - rad - 46, cy - rad - 46), p(cx + rad + 46, cy + rad + 46)], fill=hexc('#2fb4ff', 150))
    glow = glow.filter(ImageFilter.GaussianBlur(30 * SS))
    img = Image.alpha_composite(img, glow)

    earth = vertical_gradient((W, W), hexc('#2a8be0'), hexc('#0a2f6e'))
    mask = Image.new('L', (W, W), 0)
    ImageDraw.Draw(mask).ellipse([p(cx - rad, cy - rad), p(cx + rad, cy + rad)], fill=255)
    land = Image.new('RGBA', (W, W), (0, 0, 0, 0))
    ld = ImageDraw.Draw(land)
    # continenti: gruppi di cerchi sfumati (forme irregolari, non poligoni)
    crnd = random.Random(26)  # 26 settembre, lancio di IO-26
    for (bx, by, spread, n, col) in [
        (250, 760, 95, 14, '#3f9d4a'),   # a sinistra
        (610, 720, 110, 16, '#4aa856'),  # al centro, sotto il satellite
        (900, 790, 80, 10, '#3f9d4a'),   # a destra
        (470, 900, 70, 9, '#a08a55'),    # deserto
        (700, 930, 60, 7, '#3f9d4a'),
    ]:
        for _ in range(n):
            x = bx + crnd.gauss(0, spread * 0.55)
            y = by + crnd.gauss(0, spread * 0.28)
            r = crnd.uniform(18, 42)
            ld.ellipse([p(x - r * 1.5, y - r), p(x + r * 1.5, y + r)], fill=hexc(col))
    land = land.filter(ImageFilter.GaussianBlur(6 * SS))
    earth = Image.alpha_composite(earth, land)
    # luce radente dall'alto: bordo superiore più chiaro
    rim = Image.new('RGBA', (W, W), (0, 0, 0, 0))
    ImageDraw.Draw(rim).ellipse([p(cx - rad, cy - rad), p(cx + rad, cy + rad)],
                                outline=hexc('#bff0ff', 230), width=10 * SS)
    rim = rim.filter(ImageFilter.GaussianBlur(4 * SS))
    earth = Image.alpha_composite(earth, rim)
    img.paste(earth, (0, 0), mask)

    # ---------- onde radio verso la Terra ----------
    d = ImageDraw.Draw(img)
    sx, sy = 560, 520
    for i, r in enumerate([70, 120, 170]):
        d.arc([p(sx - r, sy - r + 40), p(sx + r, sy + r + 40)], 55, 125,
              fill=hexc('#39ff14', 230 - i * 55), width=14 * SS)

    # ---------- CubeSat in assonometria ----------
    fx, fy = 560, 330            # spigolo frontale, in alto
    ex = (118, -68)              # verso destra-dietro
    ey = (-118, -68)             # verso sinistra-dietro
    h = 175                      # altezza del corpo

    def add(a, b, k=1.0):
        return (a[0] + b[0] * k, a[1] + b[1] * k)

    F = (fx, fy)
    Rt, Lt = add(F, ex), add(F, ey)
    Bk = add(Rt, ey)
    Fd, Rd, Ld = (fx, fy + h), add(Rt, (0, h)), add(Lt, (0, h))

    # pannelli solari dispiegati (dietro al corpo)
    def wing(edge_top, edge_bot, dirv, length):
        o1, o2 = add(edge_top, dirv, length), add(edge_bot, dirv, length)
        poly = [edge_top, o1, o2, edge_bot]
        d.polygon([p(*q) for q in poly], fill=hexc('#1d4fa8'), outline=hexc('#d8b45a'))
        d.line([p(*edge_top), p(*o1), p(*o2), p(*edge_bot), p(*edge_top)], fill=hexc('#d8b45a'), width=5 * SS)
        for k in range(1, 4):  # celle
            a, b = add(edge_top, dirv, length * k / 4), add(edge_bot, dirv, length * k / 4)
            d.line([p(*a), p(*b)], fill=hexc('#7fb2ff', 200), width=3 * SS)
        m1 = ((edge_top[0] + edge_bot[0]) / 2, (edge_top[1] + edge_bot[1]) / 2)
        d.line([p(*m1), p(*add(m1, dirv, length))], fill=hexc('#7fb2ff', 200), width=3 * SS)

    # le due ali sullo stesso asse (ex), uscenti dal centro delle facce opposte del corpo:
    # quella di destra parte dalla faccia nascosta (disegnata prima del corpo), quella di
    # sinistra dalla faccia visibile e le sta davanti (disegnata dopo)
    ux = (ex[0] / 118, ex[1] / 118)
    wlen = 240
    mid_r, mid_l = add(Rt, ey, 0.5), add(F, ey, 0.5)
    wing(add(mid_r, (0, 18)), add(mid_r, (0, h - 18)), ux, wlen)

    # corpo
    d.polygon([p(*q) for q in (F, Rt, Bk, Lt)], fill=hexc('#e6ebf2'))                 # sopra
    d.polygon([p(*q) for q in (F, Lt, Ld, Fd)], fill=hexc('#aab4c3'))                 # sinistra
    d.polygon([p(*q) for q in (F, Rt, Rd, Fd)], fill=hexc('#6f7c8f'))                 # destra
    # celle solari sulle facce laterali
    for a, b, c in ((F, Lt, Fd), (F, Rt, Fd)):
        u = (b[0] - a[0], b[1] - a[1])
        v = (c[0] - a[0], c[1] - a[1])
        for i in range(2):
            for j in range(2):
                q0 = (a[0] + u[0] * (0.12 + 0.40 * i) + v[0] * (0.10 + 0.42 * j),
                      a[1] + u[1] * (0.12 + 0.40 * i) + v[1] * (0.10 + 0.42 * j))
                cell = [q0, (q0[0] + u[0] * 0.34, q0[1] + u[1] * 0.34),
                        (q0[0] + u[0] * 0.34 + v[0] * 0.36, q0[1] + u[1] * 0.34 + v[1] * 0.36),
                        (q0[0] + v[0] * 0.36, q0[1] + v[1] * 0.36)]
                d.polygon([p(*q) for q in cell], fill=hexc('#163b80'))
    # spigoli
    for a, b in ((F, Rt), (Rt, Bk), (Bk, Lt), (Lt, F), (F, Fd), (Lt, Ld), (Rt, Rd), (Ld, Fd), (Fd, Rd)):
        d.line([p(*a), p(*b)], fill=hexc('#2b3440'), width=5 * SS)
    wing(add(mid_l, (0, 18)), add(mid_l, (0, h - 18)), (-ux[0], -ux[1]), wlen)

    # antenna a stilo
    # verticale, dal centro della faccia superiore
    base = ((F[0] + Rt[0] + Bk[0] + Lt[0]) / 4, (F[1] + Rt[1] + Bk[1] + Lt[1]) / 4)
    top = add(base, (0, -170))
    d.ellipse([p(base[0] - 8, base[1] - 4.5), p(base[0] + 8, base[1] + 4.5)], fill=hexc('#2b3440'))
    d.line([p(*base), p(*top)], fill=hexc('#e6ebf2'), width=7 * SS)
    d.ellipse([p(top[0] - 9, top[1] - 9), p(top[0] + 9, top[1] + 9)], fill=hexc('#39ff14'))

    # ---------- quadrato arrotondato ----------
    round_mask = Image.new('L', (W, W), 0)
    ImageDraw.Draw(round_mask).rounded_rectangle([0, 0, W - 1, W - 1], radius=R_CORNER, fill=255)
    final = Image.new('RGBA', (W, W), (0, 0, 0, 0))
    final.paste(img, (0, 0), round_mask)
    final = final.resize((S, S), Image.LANCZOS)

    final.save(out_dir / 'groundsat-1024.png')
    final.resize((256, 256), Image.LANCZOS).save(out_dir / 'groundsat-256.png')
    final.save(out_dir / 'groundsat.ico', sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
    print('icona scritta in', out_dir)


if __name__ == '__main__':
    main(Path(sys.argv[1] if len(sys.argv) > 1 else 'src/GroundSat.App/Assets/Icon'))
