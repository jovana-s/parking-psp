#!/usr/bin/env python3
"""Generiše ER dijagrame (SVG i PNG) iz Mermaid blokova u docs/design/er-diagrams.md.

Potreban je Graphviz (komanda `dot`). Pokretanje iz korena repoa:
    python scripts/er_to_graphviz.py
"""
import html
import re
import shutil
import subprocess
import sys
import textwrap
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "docs" / "design" / "er-diagrams.md"
OUT = ROOT / "docs" / "diagrams"

# (naslov u md, ime fajla, boja zaglavlja, boja okvira, boja teksta zaglavlja)
DBS = [
    ("Parking", "parking", "#E1F5EE", "#0F6E56", "#085041"),
    ("PSP", "psp", "#EEEDFE", "#534AB7", "#3C3489"),
    ("Banka", "bank", "#E6F1FB", "#185FA5", "#0C447C"),
]
LEFT = {"||": "teetee", "|o": "teeodot", "}o": "crowodot", "}|": "crowtee"}
RIGHT = {"||": "teetee", "o|": "teeodot", "o{": "crowodot", "|{": "crowtee"}
REL = re.compile(r'^\s*(\w+)\s+(\|\||\|o|\}o|\}\|)--(\|\||o\||o\{|\|\{)\s+(\w+)\s*:\s*"?(.*?)"?\s*$')
ATTR = re.compile(r'^\s*(\w+)\s+(\w+)(?:\s+((?:PK|FK|UK)(?:\s*,\s*(?:PK|FK|UK))*))?(?:\s+"(.*)")?\s*$')


def parse(code):
    entities, order, rels = {}, [], []
    current = None
    for line in code.splitlines():
        s = line.strip()
        if not s or s == "erDiagram":
            continue
        m = re.match(r"^(\w+)\s*\{$", s)
        if m:
            current = m.group(1)
            entities.setdefault(current, [])
            if current not in order:
                order.append(current)
            continue
        if s == "}":
            current = None
            continue
        if current:
            a = ATTR.match(line)
            if a:
                entities[current].append((a.group(1), a.group(2), a.group(3) or "", a.group(4) or ""))
            else:
                print("PAZNJA, neprepoznata kolona:", line, file=sys.stderr)
            continue
        r = REL.match(line)
        if r:
            rels.append(r.groups())
        else:
            print("PAZNJA, neprepoznata linija:", line, file=sys.stderr)
    return entities, order, rels


def esc(text):
    return html.escape(text, quote=True)


def node(name, attrs, head_bg, border, head_fg):
    rows = [
        f'<TR><TD COLSPAN="4" BGCOLOR="{head_bg}"><FONT COLOR="{head_fg}"><B>{esc(name)}</B></FONT></TD></TR>'
    ]
    for typ, col, keys, comment in attrs:
        k = esc(keys.replace(",", " "))
        key_cell = f'<FONT POINT-SIZE="9" COLOR="{border}"><B>{k}</B></FONT>' if k else ""
        type_cell = f'<FONT POINT-SIZE="9" COLOR="#888780">{esc(typ)}</FONT>'
        if comment:
            lines = textwrap.wrap(comment, 36)
            body = '<BR ALIGN="LEFT"/>'.join(esc(x) for x in lines)
            comment_cell = f'<FONT POINT-SIZE="9" COLOR="#73726c">{body}</FONT>'
        else:
            comment_cell = ""
        rows.append(
            f'<TR><TD ALIGN="LEFT">{key_cell}</TD><TD ALIGN="LEFT">{esc(col)}</TD>'
            f'<TD ALIGN="LEFT">{type_cell}</TD><TD ALIGN="LEFT">{comment_cell}</TD></TR>'
        )
    table = (
        f'<<TABLE BORDER="1" CELLBORDER="0" CELLSPACING="0" CELLPADDING="3" COLOR="{border}" BGCOLOR="white">'
        + "".join(rows)
        + "</TABLE>>"
    )
    return f"  {name} [label={table}];"


def to_dot(entities, order, rels, colors):
    head_bg, border, head_fg = colors
    out = [
        "digraph ER {",
        '  graph [rankdir=TB, nodesep=0.5, ranksep=0.9, pad=0.3, bgcolor="white", fontname="Arial", splines=true];',
        '  node [shape=plain, fontname="Arial", fontsize=11];',
        '  edge [dir=both, fontname="Arial", fontsize=9, color="#73726c", fontcolor="#5F5E5A", arrowsize=0.9];',
    ]
    for name in order:
        out.append(node(name, entities[name], head_bg, border, head_fg))
    for a, left, right, b, label in rels:
        label = label.replace('"', "'")
        out.append(
            f'  {a} -> {b} [arrowtail={LEFT[left]}, arrowhead={RIGHT[right]}, label="{label}"];'
        )
    out.append("}")
    return "\n".join(out)


def run_dot(dot, args):
    res = subprocess.run(["dot", *args], input=dot.encode("utf-8"), capture_output=True)
    if res.stderr:
        print(res.stderr.decode("utf-8", "replace"), file=sys.stderr)
    return res


def main():
    if not shutil.which("dot"):
        sys.exit("Graphviz nije instaliran (komanda `dot` nije pronađena).")
    text = SRC.read_text(encoding="utf-8")
    OUT.mkdir(parents=True, exist_ok=True)
    for title, slug, *colors in DBS:
        m = re.search(rf"##\s+{title} baza.*?```mermaid\n(.*?)```", text, re.S)
        if not m:
            sys.exit(f"Nije pronađen Mermaid blok za '{title} baza' u {SRC}")
        entities, order, rels = parse(m.group(1))
        dot = to_dot(entities, order, rels, colors)
        svg = run_dot(dot, ["-Tsvg"])
        if svg.returncode != 0:
            sys.exit(f"dot nije uspeo za {slug}")
        (OUT / f"er-{slug}.svg").write_bytes(svg.stdout)
        png = run_dot(dot, ["-Tpng", "-Gdpi=130"])
        if png.returncode == 0:
            (OUT / f"er-{slug}.png").write_bytes(png.stdout)
        else:
            print(f"PNG za {slug} nije napravljen (SVG jeste).", file=sys.stderr)
        print(f"er-{slug}: {len(entities)} entiteta, {len(rels)} veza")


if __name__ == "__main__":
    main()
