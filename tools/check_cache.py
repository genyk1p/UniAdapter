"""UniAdapter: the part in the game's final config (GameData/ModuleManager.ConfigCache) against the mod's own config.

    python check_cache.py              list what differs (exit 0)
    python check_cache.py --strict     the same, exit 1 if anything differs (the build runs this, a warning only)
    python check_cache.py --gamedata DIR

todo/adapter-tz.md, А7 п. 3–4. The chain of checks: the economy model -> Parts/uniAdapter.cfg (gen_config.py) -> the
final config the game loads (this script). Module Manager writes the cache only when the game starts and only without
patch errors, so the mod's installed .cfg files are compared with the mod's ("deploy") and with the hashes Module Manager
recorded for the cache in ModuleManager.ConfigSHA ("start the game once").

What the build's other mods are expected to add to the part (anything else, or anything missing, is a difference):
FundsKeeper, StealBackMyFunds, AttachedOnEditor (KSP-Recall; ТЗ А2 п. 5 and п. 7) and two ThermalPowerTransport (KSPIE
WarpPlugin/Patches/kspstockthermal.cfg, matched by the name *Adapter*), Homestead_PartRecord (Homestead
Finance/PartRecord.cfg, on every part: paid and flown copies). No TweakScale, no Kerbalism modules.
The mod's own modules (ModuleCargoPart with packedVolume -1, UniAdapter with the model's numbers and ref_cost) and all
other values must reach the cache unchanged; title, manufacturer, description and tags arrive as the game language's
text (Module Manager localizes them), so only "translated, not empty" is checked for those.
Filter Extensions puts a part with exactly two attach nodes of different sizes into Structural / Adapter (IsAdapter,
ksp_decompile/FE/FilterExtensions.decompiled.cs:1846-1853): the prefab's two stack nodes must differ in size.
"""
from __future__ import annotations

import argparse
import collections
import hashlib
import sys
from dataclasses import dataclass, field
from pathlib import Path

MOD = Path(__file__).resolve().parents[1]
MOD_FOLDER = "UniAdapter"
SOURCE_GAMEDATA = MOD / "GameData" / MOD_FOLDER
SOURCE_CFG = SOURCE_GAMEDATA / "Parts" / "uniAdapter.cfg"
GAMEDATA = Path(r"C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData")
PART_NAME = "uniAdapter"
LOCALIZED = ("title", "manufacturer", "description", "tags")
# module -> (count, who adds it)
ADDED_BY_OTHERS = {
    "FundsKeeper": (1, "KSP-Recall"),
    "StealBackMyFunds": (1, "KSP-Recall"),
    "AttachedOnEditor": (1, "KSP-Recall patches/attached-on-editor.cfg"),
    "ThermalPowerTransport": (2, "KSPIE WarpPlugin/Patches/kspstockthermal.cfg"),
    "Homestead_PartRecord": (1, "Homestead Finance/PartRecord.cfg"),
}


@dataclass
class Node:
    name: str
    values: list[tuple[str, str]] = field(default_factory=list)
    nodes: list["Node"] = field(default_factory=list)

    def value(self, key: str) -> str | None:
        return next((v for k, v in self.values if k == key), None)


def parse(text: str) -> Node:
    """A KSP config: "key = value" lines, "NAME" followed by "{ ... }" (also "NAME {" on one line), "//" comments."""
    root = Node("root")
    stack = [root]
    pending = None
    for raw in text.splitlines():
        line = raw.split("//", 1)[0].strip()
        while line:
            if line.startswith("{"):
                node = Node(pending or "")
                stack[-1].nodes.append(node)
                stack.append(node)
                pending = None
                line = line[1:].strip()
            elif line.startswith("}"):
                if len(stack) > 1:
                    stack.pop()
                line = line[1:].strip()
            else:
                cut = min((i for i in (line.find("{"), line.find("}")) if i >= 0), default=len(line))
                head, line = line[:cut].strip(), line[cut:]
                if "=" in head:
                    k, v = head.split("=", 1)
                    stack[-1].values.append((k.strip(), v.strip()))
                elif head:
                    pending = head
    return root


def parts_named(root: Node, name: str) -> list[Node]:
    """PART nodes of that name: at the top of a part file, or inside the cache's UrlConfig wrappers."""
    out = []
    for n in root.nodes:
        if n.name == "UrlConfig":
            out += [p for p in n.nodes if p.name == "PART" and p.value("name") == name]
        elif n.name == "PART" and n.value("name") == name:
            out.append(n)
    return out


def same(a: Node, b: Node) -> bool:
    """Equal content; the order of values and of nodes is not compared (Module Manager writes values first)."""
    if a.name != b.name or collections.Counter(a.values) != collections.Counter(b.values):
        return False
    if len(a.nodes) != len(b.nodes):
        return False
    rest = list(b.nodes)
    for n in a.nodes:
        match = next((m for m in rest if same(n, m)), None)
        if match is None:
            return False
        rest.remove(match)
    return True


def node_label(n: Node) -> str:
    v = n.value("name")
    return f"{n.name} {v}" if v else n.name


def compare(src: Node, got: Node) -> list[str]:
    out = []
    # values
    want = collections.Counter((k, v) for k, v in src.values if k not in LOCALIZED)
    have = collections.Counter((k, v) for k, v in got.values if k not in LOCALIZED)
    for k, v in sorted((want - have).elements()):
        out.append(f"value {k} = {v} of the mod's config is not in the cache (patched or the cache is old)")
    for k, v in sorted((have - want).elements()):
        out.append(f"value {k} = {v} in the cache is not in the mod's config (added by a patch)")
    for k in LOCALIZED:
        v = got.value(k)
        if not v or v.startswith("#"):
            out.append(f"{k}: {v!r} in the cache — not translated (missing key in Localization/*.cfg?)")
    # own nodes (MODEL, ModuleCargoPart, UniAdapter) unchanged
    rest = list(got.nodes)
    for n in src.nodes:
        match = next((m for m in rest if same(n, m)), None)
        if match is not None:
            rest.remove(match)
            continue
        # changed: the same kind of node (MODULE UniAdapter, MODEL) — say which values
        match = next((m for m in rest if node_label(m) == node_label(n)), None)
        if match is None:
            out.append(f"{node_label(n)} of the mod's config is missing in the cache")
            continue
        rest.remove(match)
        a, b = collections.Counter(n.values), collections.Counter(match.values)
        changed = [f"-{k} = {v}" for k, v in (a - b).elements()] + [f"+{k} = {v}" for k, v in (b - a).elements()]
        if len(n.nodes) != len(match.nodes) or any(not any(same(x, y) for y in match.nodes) for x in n.nodes):
            changed.append("its inner nodes differ")
        out.append(f"{node_label(n)} changed in the cache (patched or the cache is old): {'; '.join(changed[:8])}")
    # what the others added
    added = collections.Counter(m.value("name") for m in rest if m.name == "MODULE")
    for name, (count, who) in ADDED_BY_OTHERS.items():
        if added[name] != count:
            out.append(f"MODULE {name}: {added[name]} in the cache, expected {count} ({who}) — check the part, "
                       "then this list")
    for name, count in sorted(added.items(), key=lambda kv: str(kv[0])):
        if name not in ADDED_BY_OTHERS:
            out.append(f"MODULE {name} ×{count} added by a patch (TweakScale? Kerbalism?) — not expected")
    for n in rest:
        if n.name != "MODULE":
            out.append(f"node {node_label(n)} added by a patch — not expected")
    return out


def stale_files(gamedata: Path) -> list[str]:
    """The mod's .cfg files: installed as in the mod (else "deploy"), and the cache made from the installed ones (else
    "start the game"). Module Manager writes ModuleManager.ConfigSHA with the cache — a SHA-256 of every config file it
    read — and rewrites neither while the files' hashes are unchanged, so file times say nothing; the hashes do."""
    out = []
    installed = gamedata / MOD_FOLDER
    for src in sorted(SOURCE_GAMEDATA.rglob("*.cfg")):
        rel = src.relative_to(SOURCE_GAMEDATA)
        inst = installed / rel
        if not inst.exists():
            out.append(f"{MOD_FOLDER}/{rel.as_posix()} is not installed: deploy, then start the game")
        elif inst.read_bytes() != src.read_bytes():
            out.append(f"the installed {MOD_FOLDER}/{rel.as_posix()} differs from the mod's: deploy, then start the game")
    sha_path = gamedata / "ModuleManager.ConfigSHA"
    if not sha_path.exists():
        return out + [f"no {sha_path.name}: start the game once (Module Manager writes it with the cache)"]
    known = {}
    for files in parse(sha_path.read_text(encoding="utf-8", errors="replace")).nodes:
        if files.name == "FilesSHA":
            known.update({f.value("filename"): (f.value("SHA") or "").replace("-", "").lower()
                          for f in files.nodes if f.name == "FILE"})
    for inst in sorted(installed.rglob("*.cfg")) if installed.exists() else []:
        key = f"{MOD_FOLDER}/{inst.relative_to(installed).as_posix()}"
        if known.get(key) != hashlib.sha256(inst.read_bytes()).hexdigest():
            out.append(f"the cache was not made from the installed {key}: start the game once (Module Manager "
                       "writes the cache only on a load without patch errors)")
    return out


def filter_rule(part: Node) -> list[str]:
    # FE counts the prefab's attachNodes — the node_stack_* lines (node_attach becomes the surface node)
    nodes = [(k, v) for k, v in part.values if k.startswith("node_stack_")]
    names = sorted(k for k, _ in nodes)
    if names != ["node_stack_bottom", "node_stack_top"]:
        return [f"attach nodes {names}: Filter Extensions files an adapter by exactly two nodes (top, bottom)"]
    sizes = [v.split(",")[6].strip() if len(v.split(",")) > 6 else "1" for _, v in nodes]
    if sizes[0] == sizes[1]:
        return [f"both nodes of size {sizes[0]}: Filter Extensions files an adapter by two nodes of different size"]
    return []


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--strict", action="store_true")
    ap.add_argument("--gamedata", type=Path, default=GAMEDATA)
    args = ap.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")

    cache_path = args.gamedata / "ModuleManager.ConfigCache"
    if not cache_path.exists():
        print(f"UniAdapter cache check: skipped, no {cache_path}")
        return 0

    source_text = SOURCE_CFG.read_text(encoding="utf-8")
    src_parts = parts_named(parse(source_text), PART_NAME)
    if len(src_parts) != 1:
        print(f"UniAdapter cache check: {SOURCE_CFG.name} has {len(src_parts)} PART {PART_NAME}, expected 1")
        return 1
    src = src_parts[0]

    problems = filter_rule(src) + stale_files(args.gamedata)
    got_parts = parts_named(parse(cache_path.read_text(encoding="utf-8", errors="replace")), PART_NAME)
    if len(got_parts) != 1:
        problems.append(f"{len(got_parts)} PART {PART_NAME} in the cache, expected 1")
    else:
        problems += compare(src, got_parts[0])
        problems += [f"in the cache: {p}" for p in filter_rule(got_parts[0])]

    if problems:
        print(f"UniAdapter cache check: {len(problems)} difference(s)")
        for p in problems:
            print("  - " + p)
        return 1 if args.strict else 0
    print("UniAdapter cache check: the part in ModuleManager.ConfigCache matches the mod")
    return 0


if __name__ == "__main__":
    sys.exit(main())
