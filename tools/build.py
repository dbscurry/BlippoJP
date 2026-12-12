"""Build an offline Windows release from a local Steam installation and pinned dependencies."""
import argparse
from collections import Counter
import hashlib
from pathlib import Path
import os
import re
import subprocess
import tempfile
import urllib.request
import zipfile

ROOT = Path(__file__).resolve().parents[1]
VERSION = "1.0.0"
PLUGIN = "BepInEx/plugins/BlippoJP/"
LOADER = "BepInEx_win_x64_5.4.23.2.zip"
DOORSTOP = "UnityDoorstop-4.3.0.zip"
CORE = """0Harmony 0Harmony20 BepInEx BepInEx.Harmony BepInEx.Preloader HarmonyXInterop
Mono.Cecil Mono.Cecil.Mdb Mono.Cecil.Pdb Mono.Cecil.Rocks MonoMod.RuntimeDetour MonoMod.Utils""".split()
LOADER_FILES = {".doorstop_version", "winhttp.dll", "doorstop_config.ini"}
LOADER_FILES.update(f"BepInEx/core/{name}.dll" for name in CORE)
DEPENDENCIES = {
    LOADER: (
        "https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.2/" + LOADER,
        "f752ce4e838f4c305b9da1404b6745f2cff23b8bfd494f79f0c84d0a01f59b46"),
    DOORSTOP: (
        "https://codeload.github.com/NeighTools/UnityDoorstop/zip/refs/tags/v4.3.0",
        "63a7364d13b82c18e646efb5504f0b9bda64650450632f85ac43622f981334ac"),
}
FONTS = {
    "JF-Dot-K12.ttf": "7f04ca4557610419c9d93dc7726dbd70ec396b18135a4b10671bc58322af444a",
    "MPLUS1p-Bold.ttf": "8359bf8a60f80d4a6f9e437677628fd91f27a3d328f4eefa68ec84fa7720dac6",
    "MPLUS1p-Medium.ttf": "04b35c38e39871e50ff9da45ac0b416e4723c52c9dfa0e9bcb6db2b3c7e231a1",
    "MPLUS1p-Regular.ttf": "8243df1d5d794ef1a6aefad610d2b9945a448c1697273d9add9f69b04380a607",
}
GAME = {
    "Assembly-CSharp.dll": "7e909a76fda384cadb9023bceb9d1e384b12d55b5e940c98e42df63ec91be897",
    "NobleRobot.Local.dll": "a4585adf24b56d7c8986abfb22111799de86577a900d0a004abf790a603f5e67",
}
REFS = """mscorlib netstandard System System.Core UnityEngine UnityEngine.CoreModule
UnityEngine.InputLegacyModule UnityEngine.TextRenderingModule UnityEngine.UI UnityEngine.UIModule
UnityEngine.TextCoreFontEngineModule Unity.TextMeshPro NobleRobot.Common NobleRobot.Local
Assembly-CSharp NobleRobot.Save UnityEngine.VideoModule UnityEngine.AudioModule""".split()


def sha(data):
    return hashlib.sha256(data).hexdigest()


def checked(path, expected):
    data = path.read_bytes()
    if sha(data) != expected:
        raise ValueError(f"SHA-256 mismatch: {path.name}")
    return data


def dependencies(cache, offline):
    for name, (url, digest) in DEPENDENCIES.items():
        path = cache / name
        if not path.exists() and not offline:
            cache.mkdir(parents=True, exist_ok=True)
            print("Fetching", url)
            with urllib.request.urlopen(url, timeout=60) as response:
                data = response.read(5_000_000)
            if sha(data) != digest:
                raise ValueError(f"Unexpected download: {name}")
            with path.open("xb") as f:
                f.write(data)
        checked(path, digest)


def dictionary():
    raw = (ROOT / "translations/ja.tsv").read_bytes()
    ids, keys, counts = set(), set(), Counter()
    for i, line in enumerate(raw.decode("utf-8-sig").splitlines(), 1):
        if line.startswith("#") and i == 1:
            continue
        fields = line.split("\t")
        if len(fields) != 3:
            raise ValueError(f"Invalid column count at line {i}")
        key, digest, value = fields
        group = "captions" if key.startswith("captions") else "credit" if key.startswith("credit") else "other"
        if (not re.fullmatch(r"[a-zA-Z]+[0-9]+", key) or not re.fullmatch(r"[A-F0-9]{64}", digest)
                or key in ids or (group, digest) in keys or not value.strip() or "\ufffd" in value
                or "\\" in value.replace("\\n", "")):
            raise ValueError(f"Invalid entry at line {i}")
        if group == "captions":
            parts = value.split("\\n")
            if len(parts) > 2 or any(sum(1 if ord(c) < 128 else 2 for c in s) > 44 for s in parts):
                raise ValueError(f"Caption needs a width check: {key}")
        ids.add(key)
        keys.add((group, digest))
        counts[group] += 1
    if counts != {"captions": 4783, "credit": 188, "other": 1520}:
        raise ValueError(f"Unexpected dictionary sizes: {counts}")
    print("Dictionary OK", dict(counts))
    return raw


def dos(data, encoding="utf-8-sig"):
    return data.decode(encoding).replace("\r\n", "\n").replace("\n", "\r\n").encode(encoding)


def notices():
    text = (ROOT / "THIRD_PARTY_NOTICES.txt").read_text("utf-8")
    software, font_text = text.split("\n=== Fonts.txt ===\n\n")
    font_info, ofl = font_text.split("\n=== MPLUS1p-OFL.txt ===\n\n")
    # Old installs compare file hashes. Both files use CRLF, only Fonts.txt has a BOM.
    fonts = {"Fonts.txt": dos(font_info.encode()), "MPLUS1p-OFL.txt": dos(ofl.encode(), "utf-8")}
    if (sha(fonts["Fonts.txt"]) != "a15995a6d4b213e2fc7c1e5accf3265c63ac1b696090f5cb77507c92ef63ebbf"
            or sha(fonts["MPLUS1p-OFL.txt"]) != "b1efa96a4e7325ea0e2c7e9ee8cc0a4bc836571d326e4dc99a36de8790da13a8"):
        raise ValueError("Font notices differ from the installed version")
    return software, fonts


def compiler():
    return Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"


def build_plugin(managed, payload, stage):
    for name, digest in GAME.items():
        checked(managed / name, digest)
    refs = [managed / (name + ".dll") for name in REFS]
    for name in ("BepInEx.dll", "0Harmony.dll"):
        library = stage / name
        library.write_bytes(payload["BepInEx/core/" + name])
        refs.append(library)
    cs = ROOT / "src/BlippoJP.cs"
    if f'[assembly: AssemblyVersion("{VERSION}.0")]' not in cs.read_text("utf-8"):
        raise ValueError("Version mismatch in plugin source")
    dst = stage / "BlippoJP.dll"
    subprocess.run([str(compiler()), "/nologo", "/noconfig", "/nostdlib+", "/target:library",
                    "/optimize+", "/utf8output", "/codepage:65001", "/debug-",
                    *[f"/r:{p}" for p in refs], f"/out:{dst}", str(cs)], cwd=stage, check=True)
    return dst.read_bytes()


def build_setup(stage, manifest):
    cs = ROOT / "installer/Setup.cs"
    if f'[assembly: AssemblyVersion("{VERSION}.0")]' not in cs.read_text("utf-8"):
        raise ValueError("Version mismatch in installer source")
    (stage / "files.sha256").write_bytes(manifest)
    subprocess.run([str(compiler()), "/nologo", "/noconfig", "/target:exe", "/platform:x64",
                    "/optimize+", "/utf8output", "/codepage:65001", "/debug-",
                    "/r:System.dll", "/r:System.Core.dll", "/resource:files.sha256,files.sha256",
                    "/out:Setup.exe", str(cs)], cwd=stage, check=True)
    return (stage / "Setup.exe").read_bytes()


def package(game, deps, out, text):
    with zipfile.ZipFile(deps / LOADER) as z:
        payload = {n: z.read(n) for n in z.namelist() if n in LOADER_FILES}
    if len(payload) != 15 or payload[".doorstop_version"].strip() != b"4.3.0":
        raise ValueError("Unexpected loader layout")
    for name, digest in FONTS.items():
        payload[PLUGIN + name] = checked(ROOT / "fonts" / name, digest)
    software, font_notices = notices()
    payload.update({PLUGIN + name: data for name, data in font_notices.items()})
    payload[PLUGIN + "ja.tsv"] = text
    out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=out) as folder:
        temp = Path(folder).resolve()
        payload[PLUGIN + "BlippoJP.dll"] = build_plugin(game / "Blippo+_Data/Managed", payload, temp)
        plugin_files = {*FONTS, "Fonts.txt", "MPLUS1p-OFL.txt", "ja.tsv", "BlippoJP.dll"}
        expected = LOADER_FILES | {PLUGIN + name for name in plugin_files}
        if set(payload) != expected or len(payload) != 23:
            raise ValueError("Package and installer inventory disagree")
        manifest = "".join(sha(payload[k]).upper() + "  " + k.replace("/", "\\") + "\r\n"
                           for k in sorted(payload)).encode("ascii")
        files = {name: dos((ROOT / name).read_bytes(), "utf-8")
                 for name in ("Install.cmd", "Remove.cmd")}
        files["installer/Setup.exe"] = build_setup(temp, manifest)
        files["installer/files.sha256"] = manifest
        files.update({"installer/payload/" + name: data for name, data in payload.items()})
        license_text = (ROOT / "LICENSE").read_text("utf-8")
        files["installer/licenses/NOTICES.txt"] = dos((license_text + "\n" + software).encode())
        files["installer/licenses/UnityDoorstop-4.3.0-source.zip"] = (deps / DOORSTOP).read_bytes()
        with zipfile.ZipFile(deps / DOORSTOP) as z:
            if not software.endswith(z.read("UnityDoorstop-4.3.0/LICENSE").decode("utf-8")):
                raise ValueError("Doorstop license mismatch")
        name = f"BlippoJP-{VERSION}-win-x64.zip"
        target = temp / name
        with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
            for key, data in sorted(files.items()):
                z.writestr(key, data)
        with zipfile.ZipFile(target) as z:
            if z.testzip() or len(z.namelist()) != len(files):
                raise RuntimeError("ZIP integrity check failed")
        checksum = sha(target.read_bytes()) + "  " + name + "\n"
        target.replace(out / name)
        (out / (name + ".sha256")).write_bytes(checksum.encode("ascii"))
        print(checksum.strip())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", type=Path, help="Folder containing Blippo+.exe")
    parser.add_argument("--deps", type=Path, default=ROOT / ".deps")
    parser.add_argument("--out", type=Path, default=ROOT / "dist")
    parser.add_argument("--offline", action="store_true", help="Use cached archives only")
    parser.add_argument("--check", action="store_true", help="Validate the dictionary only")
    args = parser.parse_args()
    text = dictionary()
    if not args.check:
        if args.game is None or not (args.game / "Blippo+.exe").is_file():
            parser.error("Specify --game pointing to the Windows Steam installation of Blippo+")
        dependencies(args.deps, args.offline)
        package(args.game.resolve(), args.deps.resolve(), args.out.resolve(), text)
