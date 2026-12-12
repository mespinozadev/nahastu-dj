import struct, sys
from fontTools.ttLib import TTFont
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.boundsPen import BoundsPen

font = TTFont(sys.argv[1]); gs = font.getGlyphSet(); cmap = font.getBestCmap()
def text_path(txt, cx, baseline, cap_h, tracking=0.0):
    upm = font['head'].unitsPerEm; capH = font['OS/2'].sCapHeight
    s = cap_h / capH
    # total width
    names = [cmap[ord(c)] for c in txt]
    adv = [gs[n].width for n in names]
    total = sum(adv) + tracking*upm*(len(txt)-1)
    # tighten: measure ink bounds
    bp = BoundsPen(gs); x=0
    for n,a in zip(names,adv):
        tp = TransformPen(bp,(1,0,0,1,x,0)); gs[n].draw(tp); x += a + tracking*upm
    xmin,_,xmax,_ = bp.bounds
    ink = xmax-xmin
    ox = cx - (xmin + ink/2)*s
    pen = SVGPathPen(gs); x=0
    for n,a in zip(names,adv):
        tp = TransformPen(pen,(s,0,0,-s,ox+x*s,baseline)); gs[n].draw(tp); x += a + tracking*upm
    return pen.getCommands()

BG = '''<defs>
  <linearGradient id="bg" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#1A1F27"/><stop offset="1" stop-color="#0E1013"/></linearGradient>
</defs>
<rect x="8" y="8" width="240" height="240" rx="52" fill="url(#bg)"/>
<rect x="9" y="9" width="238" height="238" rx="51" fill="none" stroke="#3A4350" stroke-width="2"/>'''
A, B, T = "#3AA8FF", "#FF8A3D", "#E8ECF1"

full = f'''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256">
{BG}
<!-- H: pierna izquierda = deck A, derecha = deck B, travesaño = crossfader -->
<rect x="58" y="34" width="42" height="140" rx="9" fill="{A}"/>
<rect x="156" y="34" width="42" height="140" rx="9" fill="{B}"/>
<rect x="100" y="98" width="56" height="12" fill="#9AA4B2"/>
<rect x="114" y="82" width="28" height="44" rx="6" fill="{T}"/>
<rect x="114" y="102" width="28" height="4" fill="#0E1013"/>
<path fill="{T}" d="{text_path('DJ', 128, 228, 38, 0.08)}"/>
</svg>'''

small = f'''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256">
{BG}
<rect x="44" y="40" width="56" height="176" rx="10" fill="{A}"/>
<rect x="156" y="40" width="56" height="176" rx="10" fill="{B}"/>
<rect x="100" y="106" width="56" height="44" fill="{T}"/>
</svg>'''
open('nahastu.svg','w').write(full); open('nahastu-small.svg','w').write(small)
