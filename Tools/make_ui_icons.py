# Usage: python Tools/make_ui_icons.py Assets/Art/UI
# Draws the white-on-transparent UI glyphs used by the ticket rail and the board swipe cue.
# Everything is drawn 4x and downsampled for clean anti-aliased edges.
import math, sys, os
from PIL import Image, ImageDraw, ImageFilter

OUT = sys.argv[1]
os.makedirs(OUT, exist_ok=True)
SS = 4
W = (255, 255, 255, 255)


def canvas(size):
    img = Image.new("RGBA", (size * SS, size * SS), (255, 255, 255, 0))
    return img, ImageDraw.Draw(img)


def save(img, name, size):
    img.resize((size, size), Image.LANCZOS).save(os.path.join(OUT, name))


def P(pts):
    return [(x * SS, y * SS) for x, y in pts]


def rot(pts, cx, cy, deg):
    a = math.radians(deg)
    c, s = math.cos(a), math.sin(a)
    return [(cx + (x - cx) * c - (y - cy) * s, cy + (x - cx) * s + (y - cy) * c) for x, y in pts]


def thick_line(d, a, b, w):
    d.line(P([a, b]), fill=W, width=int(w * SS))
    r = w / 2
    for x, y in (a, b):
        d.ellipse(P([(x - r, y - r), (x + r, y + r)]), fill=W)


# ---- Chop: a cleaver chopping down, with impact marks under the edge ----
def chop():
    img, d = canvas(256)
    # chef's knife, tip on the left, edge down, coming down onto the board
    cx, cy = 128, 140
    edge = [(16 + i * 8, 176 - 46 * (1 - (i / 20)) ** 2.4) for i in range(21)]  # curved belly up to the tip
    blade = [(16, 128), (176, 128)] + [(176, 176)] + list(reversed(edge))
    bolster = [(176, 124), (188, 124), (188, 180), (176, 180)]
    handle = [(188, 134), (240, 132), (248, 140), (248, 162), (240, 170), (188, 168)]
    a = 8
    for shape in (blade, bolster, handle):
        d.polygon(P(rot(shape, cx, cy, a)), fill=W)
    # motion lines above the spine: it's moving down
    for x in (60, 110, 160):
        thick_line(d, (x, 30), (x, 92), 12)
    # board
    thick_line(d, (16, 226), (240, 226), 14)
    save(img, "IconChop.png", 256)


# ---- Stir: a circular arrow around a spoon ----
def stir():
    img, d = canvas(256)
    cx, cy, r, w = 128, 136, 86, 20
    start, end = 200, 470  # degrees, clockwise in image space
    d.arc(P([(cx - r, cy - r), (cx + r, cy + r)]), start, end, fill=W, width=w * SS)
    # round cap at the tail
    t = math.radians(start)
    tx, ty = cx + r * math.cos(t), cy + r * math.sin(t)
    d.ellipse(P([(tx - w / 2, ty - w / 2), (tx + w / 2, ty + w / 2)]), fill=W)
    # arrowhead at the end, pointing along the clockwise tangent
    e = math.radians(end)
    ex, ey = cx + r * math.cos(e), cy + r * math.sin(e)
    tan = (-math.sin(e), math.cos(e))
    nrm = (math.cos(e), math.sin(e))
    L, H = 48, 30
    tip = (ex + tan[0] * L, ey + tan[1] * L)
    b1 = (ex + nrm[0] * H - tan[0] * 4, ey + nrm[1] * H - tan[1] * 4)
    b2 = (ex - nrm[0] * H - tan[0] * 4, ey - nrm[1] * H - tan[1] * 4)
    d.polygon(P([tip, b1, b2]), fill=W)
    # spoon: handle up out of the pot, bowl in the middle
    thick_line(d, (150, 20), (132, 118), 16)
    d.ellipse(P([(104, 108), (156, 170)]), fill=W)
    save(img, "IconStir.png", 256)


# ---- Plate: a plate seen from above-front with a dome of food ----
def plate():
    img, d = canvas(256)
    d.ellipse(P([(16, 132), (240, 220)]), fill=W)
    d.ellipse(P([(48, 146), (208, 204)]), fill=(0, 0, 0, 0))
    d.ellipse(P([(60, 150), (196, 198)]), fill=W)
    # food mound
    d.pieslice(P([(76, 70), (180, 190)]), 180, 360, fill=W)
    # steam
    for x in (100, 128, 156):
        d.arc(P([(x - 14, 24), (x + 14, 52)]), 90, 270, fill=W, width=7 * SS)
        d.arc(P([(x - 14, 48), (x + 14, 76)]), 270, 450, fill=W, width=7 * SS)
    save(img, "IconPlate.png", 256)


# ---- Swipe: a bold arrow pointing RIGHT with speed lines behind it ----
def swipe():
    img, d = canvas(256)
    d.polygon(P([(96, 100), (170, 100), (170, 52), (246, 128), (170, 204), (170, 156), (96, 156)]), fill=W)
    for y, x0, w in ((100, 30, 14), (128, 10, 14), (156, 30, 14)):
        thick_line(d, (x0, y), (78, y), w)
    save(img, "IconSwipe.png", 256)


# ---- Helpers for the UI ----
def circle():
    img, d = canvas(128)
    d.ellipse(P([(2, 2), (126, 126)]), fill=W)
    save(img, "Circle.png", 128)


def ring():
    img, d = canvas(256)
    d.ellipse(P([(4, 4), (252, 252)]), outline=W, width=22 * SS)
    save(img, "Ring.png", 256)


def rounded():
    img, d = canvas(128)
    d.rounded_rectangle(P([(0, 0), (127, 127)]), radius=28 * SS, fill=W)
    save(img, "Rounded.png", 128)


# ---- Board cue textures: tinted by vertex color, so a grey rim becomes a dark outline of the same hue ----
RIM = (70, 70, 70, 255)


def chevron():
    img, d = canvas(256)
    d.polygon(P([(28, 8), (124, 8), (244, 128), (124, 248), (28, 248), (148, 128)]), fill=RIM)
    d.polygon(P([(48, 22), (118, 22), (224, 128), (118, 234), (48, 234), (154, 128)]), fill=W)
    save(img.filter(ImageFilter.GaussianBlur(1.5 * SS)), "BoardChevron.png", 256)


def board_arrow():
    img, d = canvas(256)
    outline = [(88, 88), (160, 88), (160, 36), (252, 128), (160, 220), (160, 168), (88, 168)]
    d.polygon(P(outline), fill=RIM)
    d.polygon(P([(100, 100), (172, 100), (172, 66), (234, 128), (172, 190), (172, 156), (100, 156)]), fill=W)
    for y, x0 in ((100, 24), (128, 4), (156, 24)):
        thick_line(d, (x0, y), (74, y), 16)
    save(img, "BoardArrow.png", 256)


def check():
    img, d = canvas(128)
    d.line(P([(24, 66), (52, 94), (104, 34)]), fill=W, width=18 * SS, joint="curve")
    for x, y in ((24, 66), (104, 34)):
        d.ellipse(P([(x - 9, y - 9), (x + 9, y + 9)]), fill=W)
    save(img, "IconCheck.png", 128)


def cross():
    img, d = canvas(128)
    thick_line(d, (32, 32), (96, 96), 18)
    thick_line(d, (96, 32), (32, 96), 18)
    save(img, "IconX.png", 128)


for f in (check, cross, chop, stir, plate, swipe, circle, ring, rounded, chevron, board_arrow):
    f()
print("ok")
