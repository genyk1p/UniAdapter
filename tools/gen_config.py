"""UniAdapter: the part config and the placeholder model, generated from the economy model.

    python gen_config.py            write GameData/UniAdapter/Parts/uniAdapter.cfg and uniAdapter.dae (exit 1 if
                                    its formulas or the module's fields disagree with the model). Refuses while the
                                    model's numbers are not frozen (tools/model_check/frozen.py); --force writes anyway
                                    and marks the header UNFROZEN
    python gen_config.py --check    write nothing; list what differs from the model (exit 0)
    python gen_config.py --strict   as --check, exit 3 if anything differs (the build and tools/model_check run this,
                                    a warning only; another non-zero exit is a failure of this script)
The check compares the mod's files and the copies installed in the game (--gamedata, the KSP GameData folder): a
config regenerated but not deployed would leave the game on the old numbers. The header line "// model FROZEN <hash>"
names the model the files were generated from; comparisons skip it.

Model numbers come only from tools/wolf_economy/economy/data (todo/adapter-tz.md, "Источник чисел"):
balance.toml [adapter], [adapter.heat.*], [adapter.material.*], [frame] price_per_t; world.toml [bulkhead_m],
[adapter_ref.ksp]. The prefab setting (ТЗ А1 п. 2, PREFAB below) and fixed stock values (drag, angularDrag,
attachRules, entryCost) are constants here. Numbers in the config are never edited by hand: change the model, run
this script.
The check also compares the computed prefab (Е1) and ref_cost with the model's own answers in
economy/adapter_r2_out.csv, so a formula here that drifts from the model shows up; and that every number written
into the UniAdapter module has a [KSPField] of that name in src/UniAdapter.cs (otherwise the game drops it silently).

Formulas of ТЗ А2 п. 3, 4, 6 only for node sizes by rule (f = 1, no offsets, no link) — enough for the prefab and
ref_cost. The module's C# copy (А2) must give the same numbers; its unit tests — А2 п. 9.
"""
from __future__ import annotations

import argparse
import csv
import difflib
import math
import re
import sys
import tomllib
from pathlib import Path

MOD = Path(__file__).resolve().parents[1]
ROOT = MOD.parents[1]
sys.path.insert(0, str(ROOT / "tools" / "model_check"))
import frozen  # noqa: E402  (FROZEN of the model: header line, no writing while the numbers change)
ECONOMY = ROOT / "tools" / "wolf_economy" / "economy"
DATA = ECONOMY / "data"
EXPECTED_CSV = ECONOMY / "adapter_r2_out.csv"
PARTS = MOD / "GameData" / "UniAdapter" / "Parts"
CFG_PATH = PARTS / "uniAdapter.cfg"
DAE_PATH = PARTS / "uniAdapter.dae"

# Prefab = the icon in the VAB list and the shape of a new part (ТЗ А1 п. 2, Е1): 2.5 -> 1.25 m x 1 m, aluminium,
# ordinary heat step, k = 1, node sizes by rule (2/1). The setting itself is the ТЗ's, not a model number.
PREFAB = {"diameterTop": 2.5, "diameterBottom": 1.25, "length": 1.0, "strengthK": 1.0, "nodeOffsetTop": 0,
          "nodeOffsetBottom": 0, "heatStep": "h0", "material": "al"}
MODULE_CS = MOD / "src" / "UniAdapter.cs"
REL_TOL = 0.001  # the CSV keeps 4 significant digits (Е1 cost "226": 0.1 % = 0.23 funds)


def load_model() -> dict:
    with open(DATA / "balance.toml", "rb") as f:
        balance = tomllib.load(f)
    with open(DATA / "world.toml", "rb") as f:
        world = tomllib.load(f)
    adapter = balance["adapter"]
    scalars = {k: v for k, v in adapter.items() if not isinstance(v, dict)}
    return {
        "adapter": scalars,
        "heat": adapter["heat"],
        "material": adapter["material"],
        "price_per_t": balance["frame"]["price_per_t"],
        "bulkhead": world["bulkhead_m"],
        "ksp": world["adapter_ref"]["ksp"],
    }


# ---------------------------------------------------------------- formulas (ТЗ А2 п. 3, 4, 6)

def node_size(m: dict, d: float) -> int:
    """s(D): 0 below s_zero_below_m, else D / d_per_size_m rounded half up."""
    a = m["adapter"]
    if d < a["s_zero_below_m"]:
        return 0
    return int(math.floor(d / a["d_per_size_m"] + 0.5))


def mass_kg(m: dict, d1: float, d2: float, length: float, k: float, km: float) -> float:
    """Mass with node sizes by rule (f = 1): max(km * m0 * max(sqrt k, f); km * (sigma_min * A + R))."""
    a = m["adapter"]
    r1, r2 = d1 / 2, d2 / 2
    area = math.pi * (r1 + r2) * math.sqrt(length ** 2 + (r1 - r2) ** 2)
    rings = a["ring_kg_per_m"] * math.pi * (d1 + d2)
    sigma = max(a["sigma_min"], a["c_sqrt"] * math.sqrt((d1 + d2) / 2))
    m0 = sigma * area + rings
    f_nodes = 1.0  # sizes by rule: (n + 1) / (s + 1) = 1 at both ends
    return max(km * m0 * max(math.sqrt(k), f_nodes), km * (a["sigma_min"] * area + rings))


def breaking_kN(m: dict, d1: float, d2: float, k: float) -> float:
    a = m["adapter"]
    return a["bf_base_kN"] * max(1.0, (max(d1, d2) / a["bf_d_ref_m"]) ** 2) * k


def configuration(m: dict, d1: float, d2: float, length: float, material: str, heat: str, k: float) -> dict:
    km = m["material"][material]["k"]
    kg = mass_kg(m, d1, d2, length, k, km)
    return {
        "mass_t": kg / 1000,
        "cost": kg / 1000 * m["price_per_t"],
        "node_top": node_size(m, d1),
        "node_bottom": node_size(m, d2),
        "breaking_kN": breaking_kN(m, d1, d2, k),
        "max_temp": m["heat"][heat]["t_game"],
    }


def prefab(m: dict) -> dict:
    p = PREFAB
    return configuration(m, p["diameterTop"], p["diameterBottom"], p["length"], p["material"], p["heatStep"],
                         p["strengthK"])


def ref_cost(m: dict) -> float:
    """Cost of the reference configuration (ТЗ А7 п. 2): the largest nominal at both ends, length l_max_per_d x D,
    aluminium, ordinary, k = 1, node sizes by rule."""
    d = max(m["bulkhead"].values())
    return configuration(m, d, d, m["adapter"]["l_max_per_d"] * d, "al", "h0", 1.0)["cost"]


def module_numbers(m: dict) -> dict:
    """The numbers written into MODULE UniAdapter, in order: ref_cost, price_per_t, then every non-text key of
    [adapter] (texts there are references; unlock_node goes to TechRequired). Each needs a [KSPField] in the module."""
    # ref_cost is rounded to whole funds (22424.2 -> 22424): a test "ref_cost equals the formula" (А7 п. 2) compares
    # within 0.5 funds.
    out = {"ref_cost": round(ref_cost(m)), "price_per_t": m["price_per_t"]}
    out.update({k: v for k, v in m["adapter"].items() if not isinstance(v, str)})
    return out


def module_prefab(m: dict) -> dict:
    """Persistent fields of the prefab (a new part from the list starts with these): PREFAB and the checkbox default."""
    return {**PREFAB, "linkOn": m["adapter"]["link_default_on"]}


def profile_of(m: dict, d: float) -> str:
    names = [name for name, value in m["bulkhead"].items() if abs(value - d) < 1e-9]
    if len(names) != 1:
        raise SystemExit(f"[bulkhead_m]: {len(names)} profiles of {d} m, need exactly one")
    return names[0]


# ---------------------------------------------------------------- config text

def num(v) -> str:
    if isinstance(v, bool):
        return "True" if v else "False"
    if isinstance(v, int):
        return str(v)
    if isinstance(v, float):
        return repr(int(v)) if v.is_integer() else repr(v)
    return str(v)


def cfg_text(m: dict, frozen_hash: str) -> str:
    a = m["adapter"]
    p = prefab(m)
    half = PREFAB["length"] / 2
    module_scalars = module_numbers(m)
    lines = [
        "// GENERATED by KSPMods/UniAdapter/tools/gen_config.py from the economy model (tools/wolf_economy/economy/data:",
        "// balance.toml [adapter], [adapter.heat.*], [adapter.material.*], [frame] price_per_t; world.toml [bulkhead_m],",
        "// [adapter_ref.ksp]). Do not edit by hand: change the model and run the generator. Texts: Localization/*.cfg.",
        "// The prefab (icon in the VAB list, a new part) is setting Е1 of todo/adapter-tz.md: "
        f"{num(PREFAB['diameterTop'])} -> {num(PREFAB['diameterBottom'])} m x {num(PREFAB['length'])} m, aluminium, ordinary.",
        frozen.header_line(frozen_hash),
        "PART",
        "{",
        "\tname = uniAdapter",
        "\tmodule = Part",
        "\tauthor = Geny",
        "\tMODEL",
        "\t{",
        "\t\tmodel = UniAdapter/Parts/uniAdapter",
        # The game's .dae loader moves the mesh of a one-node .dae so that its lowest point is at the model's origin
        # (DatabaseLoaderModel_DAE.CheckScale, MainOffset); this puts the middle back on the part's origin.
        f"\t\tposition = 0, {num(-half)}, 0",
        "\t}",
        "\trescaleFactor = 1",
        "\tscale = 1",
        f"\tnode_stack_top = 0, {num(half)}, 0, 0, 1, 0, {p['node_top']}",
        f"\tnode_stack_bottom = 0, {num(-half)}, 0, 0, -1, 0, {p['node_bottom']}",
        f"\tTechRequired = {a['unlock_node']}",
        "\tentryCost = 0",
        f"\tcost = {round(p['cost'])}",
        "\tcategory = Structural",
        "\tsubcategory = 0",
        "\ttitle = #UniAdapter_uniAdapter_title",
        "\tmanufacturer = #UniAdapter_manufacturer",
        "\tdescription = #UniAdapter_uniAdapter_description",
        "\ttags = #UniAdapter_uniAdapter_tags",
        "\tattachRules = 1,0,1,1,0",
        f"\tmass = {round(p['mass_t'], 4)!r}",
        "\tdragModelType = default",
        "\tmaximum_drag = 0.2",
        "\tminimum_drag = 0.3",
        "\tangularDrag = 2",
        f"\tcrashTolerance = {num(m['ksp']['stock_adapter_crash_mps'])}",
        f"\tbreakingForce = {num(p['breaking_kN'])}",
        f"\tbreakingTorque = {num(p['breaking_kN'])}",
        f"\tmaxTemp = {num(p['max_temp'])}",
        f"\tskinMaxTemp = {num(p['max_temp'])}",
        f"\tbulkheadProfiles = {profile_of(m, PREFAB['diameterTop'])}, {profile_of(m, PREFAB['diameterBottom'])}",
        "\tMODULE",
        "\t{",
        "\t\tname = ModuleCargoPart",
        "\t\tstackableQuantity = 1",
        "\t\tpackedVolume = -1",
        "\t}",
        "\tMODULE",
        "\t{",
        "\t\tname = UniAdapter",
    ]
    lines += [f"\t\t{k} = {num(v)}" for k, v in module_scalars.items()]
    lines += ["\t\t// the prefab's own setting: persistent fields, a new part starts with these"]
    lines += [f"\t\t{k} = {num(v)}" for k, v in module_prefab(m).items()]
    lines += ["\t\tBULKHEAD", "\t\t{"]
    lines += [f"\t\t\t{k} = {num(v)}" for k, v in sorted(m["bulkhead"].items(), key=lambda kv: kv[1])]
    lines += ["\t\t}"]
    for hid, h in m["heat"].items():
        lines += ["\t\tHEAT", "\t\t{", f"\t\t\tid = {hid}", f"\t\t\tt_game = {num(h['t_game'])}", "\t\t}"]
    for mid, mat in m["material"].items():
        lines += ["\t\tMATERIAL", "\t\t{", f"\t\t\tid = {mid}", f"\t\t\theat = {mat['heat']}",
                  f"\t\t\tk = {num(mat['k'])}", f"\t\t\tnode = {mat['node']}", "\t\t}"]
    lines += ["\t}", "}", ""]
    return "\n".join(lines)


# ---------------------------------------------------------------- placeholder model (COLLADA, ТЗ А1 п. 1)

def dae_text(segments: int = 24) -> str:
    """A thin frustum of the prefab's size, outer and inner surface (whatever winding the loader keeps, one shows).

    Only a placeholder: the module (А3) builds the real mesh, material and colliders in code. No collider here.
    With exactly one node in the visual scene the loader treats the file as one object (treatasoneobject): it centres
    the mesh in X and Z and moves it up so its lowest point is at the origin (CheckScale, MainOffset); the mesh sits on
    the model's root object, the same one that gets the config's MODEL position, which moves it back down. A second
    node (a collider, say) turns that shift off and the MODEL position would then be wrong. The module (А3), putting
    its own mesh into this object, must zero its localPosition.
    """
    r1, r2 = PREFAB["diameterTop"] / 2, PREFAB["diameterBottom"] / 2
    half = PREFAB["length"] / 2
    slope = (r1 - r2) / PREFAB["length"]
    pos, nrm, tris = [], [], []
    for side in (1, -1):  # outer, inner
        base = len(pos)
        for i in range(segments + 1):
            ang = 2 * math.pi * i / segments
            c, s = math.cos(ang), math.sin(ang)
            n = (side * c, -side * slope, side * s)
            ln = math.sqrt(sum(x * x for x in n))
            n = tuple(x / ln for x in n)
            pos += [(r1 * c, half, r1 * s), (r2 * c, -half, r2 * s)]
            nrm += [n, n]
        for i in range(segments):
            t0, b0, t1, b1 = base + 2 * i, base + 2 * i + 1, base + 2 * i + 2, base + 2 * i + 3
            tris += [(t0, t1, b0), (b0, t1, b1)] if side == 1 else [(t0, b0, t1), (b0, b1, t1)]

    def floats(vs):
        return " ".join(f"{x:.6g}" for v in vs for x in v)

    p = " ".join(f"{i} {i}" for t in tris for i in t)
    nv = len(pos)
    return f"""<?xml version="1.0" encoding="utf-8"?>
<!-- GENERATED by KSPMods/UniAdapter/tools/gen_config.py: placeholder for the part's model; the module builds the real
     mesh in code. Do not edit by hand. -->
<COLLADA xmlns="http://www.collada.org/2005/11/COLLADASchema" version="1.4.1">
  <asset>
    <contributor><authoring_tool>UniAdapter gen_config.py</authoring_tool></contributor>
    <unit name="meter" meter="1"/>
    <up_axis>Y_UP</up_axis>
  </asset>
  <library_geometries>
    <geometry id="shell-mesh" name="shell">
      <mesh>
        <source id="shell-positions">
          <float_array id="shell-positions-array" count="{nv * 3}">{floats(pos)}</float_array>
          <technique_common>
            <accessor source="#shell-positions-array" count="{nv}" stride="3">
              <param name="X" type="float"/><param name="Y" type="float"/><param name="Z" type="float"/>
            </accessor>
          </technique_common>
        </source>
        <source id="shell-normals">
          <float_array id="shell-normals-array" count="{nv * 3}">{floats(nrm)}</float_array>
          <technique_common>
            <accessor source="#shell-normals-array" count="{nv}" stride="3">
              <param name="X" type="float"/><param name="Y" type="float"/><param name="Z" type="float"/>
            </accessor>
          </technique_common>
        </source>
        <vertices id="shell-vertices">
          <input semantic="POSITION" source="#shell-positions"/>
        </vertices>
        <triangles count="{len(tris)}">
          <input semantic="VERTEX" source="#shell-vertices" offset="0"/>
          <input semantic="NORMAL" source="#shell-normals" offset="1"/>
          <p>{p}</p>
        </triangles>
      </mesh>
    </geometry>
  </library_geometries>
  <library_visual_scenes>
    <visual_scene id="Scene" name="Scene">
      <node id="shell" name="shell">
        <instance_geometry url="#shell-mesh"/>
      </node>
    </visual_scene>
  </library_visual_scenes>
  <scene>
    <instance_visual_scene url="#Scene"/>
  </scene>
</COLLADA>
"""


# ---------------------------------------------------------------- check against the model's own answers

def expected_rows() -> dict:
    with open(EXPECTED_CSV, encoding="utf-8") as f:
        return {(r["section"], r["key"]): r for r in csv.DictReader(f)}


def model_answers(m: dict) -> list[str]:
    """Differences between this script's formulas and adapter_r2_out.csv (the model's run)."""
    rows = expected_rows()
    out = []

    def near(what: str, got: float, want: float):
        if abs(got - want) > REL_TOL * abs(want):
            out.append(f"{what}: generator {got:.6g}, model {want:.6g}")

    p = prefab(m)
    e1 = rows[("кт", "КТ1 Е1")]
    near("prefab Е1 mass, t", p["mass_t"], float(e1["value"]))
    near("prefab Е1 cost", p["cost"], float(e1["median"]))
    ref = rows[("опыт", "исходная конфигурация (ref_cost)")]
    near("ref_cost", ref_cost(m), float(ref["median"]))
    if "узлы 2/1" not in e1["extra"] or (p["node_top"], p["node_bottom"]) != (2, 1):
        out.append(f"prefab Е1 node sizes: generator {p['node_top']}/{p['node_bottom']}, model: {e1['extra']}")
    if f"breakingForce = breakingTorque {num(p['breaking_kN'])} кН" not in e1["extra"]:
        out.append(f"prefab Е1 breaking force: generator {p['breaking_kN']}, model: {e1['extra']}")
    return out


# Model numbers are plain "[KSPField]" (no arguments, not persistent); the shape the player sets is
# "[KSPField(isPersistant = true ...)]". The check keeps the two kinds apart by exactly this spelling.
MODEL_FIELD = re.compile(r"\[KSPField\]\s*public\s+[\w.]+\s+(\w+)\s*(?:=[^;]*)?;")
PERSISTENT_FIELD = re.compile(r"\[KSPField\(isPersistant\s*=\s*true[^\]]*\]\s*public\s+[\w.]+\s+(\w+)\s*(?:=[^;]*)?;")


def module_fields_missing(m: dict) -> list[str]:
    """Model numbers written into the module and its plain [KSPField]s must be the same names, both ways; every
    prefab value written must have a persistent [KSPField] of that name."""
    # line comments out, so a commented-out field does not count
    text = re.sub(r"//[^\n]*", "", MODULE_CS.read_text(encoding="utf-8"))
    fields = set(MODEL_FIELD.findall(text))
    persistent = set(PERSISTENT_FIELD.findall(text))
    written = module_numbers(m)
    out = []
    missing = [k for k in written if k not in fields]
    if missing:
        out.append(f"{MODULE_CS.name}: no [KSPField] for {', '.join(missing)} (the game would drop these silently)")
    unfed = sorted(f for f in fields if f not in written)
    if unfed:
        out.append(f"{MODULE_CS.name}: [KSPField] {', '.join(unfed)} not in the model (would stay 0 / false; "
                   "renamed in the model?)")
    no_field = [k for k in module_prefab(m) if k not in persistent]
    if no_field:
        out.append(f"{MODULE_CS.name}: no persistent [KSPField] for the prefab values {', '.join(no_field)}")
    return out


def file_diff(path: Path, want: str, what: str = "") -> list[str]:
    """The file against a fresh build; the FROZEN header line is skipped (a re-freeze alone changes nothing)."""
    label = what or path.name
    if not path.exists():
        return [f"{label}: missing"]
    have = path.read_text(encoding="utf-8")
    if frozen.without_header(have) == frozen.without_header(want):
        return []
    diff = list(difflib.unified_diff(frozen.without_header(have), frozen.without_header(want), "file", "model", n=0,
                                     lineterm=""))
    changed = [d for d in diff if not d.startswith(("--- file", "+++ model", "@@"))]
    shown = "\n    ".join(changed[:20]) + ("\n    ..." if len(changed) > 20 else "")
    return [f"{label}: {len(changed)} lines differ from the model\n    {shown}"]


KSP_GAMEDATA = Path(r"C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData")
DIFFERS = 3   # --strict: something differs from the model (tools/model_check: 0 same, 3 differs, else this script failed)


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--strict", action="store_true")
    ap.add_argument("--force", action="store_true", help="write even while the model's numbers are not frozen")
    ap.add_argument("--gamedata", type=Path, default=KSP_GAMEDATA, help="the game's GameData, for the installed copies")
    args = ap.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")

    m = load_model()
    checking = args.check or args.strict
    # Writing refuses while the model's numbers change (frozen.py); a check compares with whatever FROZEN says.
    h = frozen.frozen_hash() if checking else frozen.refuse_unfrozen(args.force)
    cfg, dae = cfg_text(m, h), dae_text()
    problems = model_answers(m) + module_fields_missing(m)
    if checking:
        problems += file_diff(CFG_PATH, cfg) + file_diff(DAE_PATH, dae)
        installed = args.gamedata / "UniAdapter" / "Parts"
        for path, text in ((CFG_PATH, cfg), (DAE_PATH, dae)):
            problems += [p + " — deploy the mod (KSPMods/tools/deploy.ps1)"
                         for p in file_diff(installed / path.name, text, f"installed {path.name}")]
        built = frozen.built_from(CFG_PATH.read_text(encoding="utf-8")) if CFG_PATH.exists() else None
        print(f"{CFG_PATH.name} built from the model at {built or 'a commit without the FROZEN line'}")
    else:
        PARTS.mkdir(parents=True, exist_ok=True)
        for path, text in ((CFG_PATH, cfg), (DAE_PATH, dae)):
            path.write_text(text, encoding="utf-8", newline="\n")
            print(f"written {path.relative_to(ROOT)}")
    p = prefab(m)
    print(f"prefab: {p['mass_t'] * 1000:.1f} kg, {p['cost']:.1f} funds, nodes {p['node_top']}/{p['node_bottom']}, "
          f"{p['breaking_kN']:g} kN, {p['max_temp']:g} K; ref_cost {ref_cost(m):.0f}")
    if problems:
        print(f"UniAdapter model check: {len(problems)} difference(s)")
        for pr in problems:
            print("  - " + pr)
        # --check only lists; --strict reports a difference; writing with differences (formulas vs the model's answers,
        # module fields) is a failure
        if checking:
            return DIFFERS if args.strict else 0
        return 1
    print("UniAdapter model check: config matches the model")
    return 0


if __name__ == "__main__":
    sys.exit(main())
