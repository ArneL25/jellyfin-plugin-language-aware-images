"""Check two local ZIPs, or print a proposed manifest from verified public assets."""
import argparse
import base64
import hashlib
import json
from pathlib import Path
import re
import sys
import urllib.request
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
REPO = "ArneL25/jellyfin-plugin-language-aware-images"
GUID = "a7ee4092-c3d0-40e8-8b8f-e88b00ad6490"
NAME = "Language-Aware Images (ArneL25)"
PLUGIN = "Jellyfin.Plugin.LanguageAwareImages"
VERSION = ET.parse(ROOT / (PLUGIN + ".csproj")).findtext(".//PluginVersion")
TAG = "v" + VERSION
NOTICES = ["LICENSE", "LICENSE.TMDbLib.txt", "NOTICE.txt"]
LOGO = "5bdc75aaebeb75dc7ae79426ddd9be3b2be1e342510f8202baf6bffa71d7f5c4"


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def check(folder):
    catalog = json.loads((ROOT / "manifest.json").read_bytes())
    require(len(catalog) == 1, "Expected a single plugin")
    plugin = catalog[0]
    meta = json.loads((ROOT / "meta.json").read_bytes())
    for item in (plugin, meta):
        require((item["guid"], item["name"], item["owner"]) == (GUID, NAME, "ArneL25"), "Wrong identity")
    for item in plugin["versions"]:
        require(re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+\.[01]", item["version"]), "Invalid catalog version")
        tag = "v" + item["version"].rsplit(".", 1)[0]
        require(item["sourceUrl"] == asset_url(tag, filename(item["version"])), "Foreign asset")
        require(re.fullmatch("[a-fA-F0-9]{32}", item["checksum"]), "Missing MD5")
    html = (ROOT / "Configuration/configPage.html").read_bytes()
    svg = re.search(rb"data:image/svg\+xml;base64,([A-Za-z0-9+/=]+)", html)
    require(svg and hashlib.sha256(base64.b64decode(svg[1], validate=True)).hexdigest() == LOGO, "Unexpected logo")
    disclaimer = b"This application uses TMDB and the TMDB APIs but is not endorsed, certified, or otherwise approved by TMDB."
    credits = ["NOTICE.txt", "README.md", "docs/RELEASE.md", ".github/workflows/build.yml"]
    require(disclaimer in html and all(disclaimer in (ROOT / path).read_bytes() for path in credits),
            "Missing credit")
    sums = ""
    entries = []
    for rev, framework, abi in [(0, "net8.0", "10.10.0.0"), (1, "net10.0", "12.0.0.0")]:
        version = f"{VERSION}.{rev}"
        name = filename(version)
        path = folder / name
        expected = dict(meta, version=version, framework=framework, targetAbi=abi)
        if rev == 0:
            require(meta == expected, "Outdated metadata template")
        with zipfile.ZipFile(path) as z:
            require(sorted(z.namelist()) == sorted(NOTICES + [PLUGIN + ".dll", "TMDbLib.dll", "meta.json"]),
                    "Unexpected ZIP contents")
            require(all(i.file_size < 4_000_000 for i in z.infolist()) and z.testzip() is None, "Invalid archive")
            require(json.loads(z.read("meta.json")) == expected, "Wrong metadata")
            for notice in NOTICES:
                require(z.read(notice) == (ROOT / notice).read_bytes(), "Changed license or notice")
            dll = z.read(PLUGIN + ".dll")
            require(html in dll and GUID.encode("utf-16le") in dll and version.encode("utf-16le") in dll,
                    "Unexpected plugin binary")
            for file in z.namelist():
                data = z.read(file)
                require(not re.search(rb"(?i)(?<![0-9a-f])[0-9a-f]{32}(?![0-9a-f])|github_pat_|ghp_",
                                      data.replace(b"\x00", b"")), "Potential secret in package")
        data = path.read_bytes()
        sums += f"{hashlib.sha256(data).hexdigest()}  {name}\n"
        entries.append(dict(version=version, targetAbi=abi, changelog=meta["changelog"],
                            checksum=hashlib.md5(data, usedforsecurity=False).hexdigest()))
    require((folder / "SHA256SUMS").read_bytes() == sums.encode(), "SHA256SUMS mismatch")
    return catalog, entries


def filename(version):
    return f"language-aware-images_{version}.zip"


def asset_url(tag, name):
    return f"https://github.com/{REPO}/releases/download/{tag}/{name}"


def download(url):
    with urllib.request.urlopen(url, timeout=30) as reply:
        require(reply.status == 200 and reply.url.startswith("https://"), "Expected HTTPS")
        data = reply.read(5_000_001)
        require(len(data) <= 5_000_000, "Unexpected asset size")
        return data


def published(folder, catalog, entries):
    # Compare against a separately retained artifact of the approved workflow run.
    info = json.loads(download(f"https://api.github.com/repos/{REPO}/releases/tags/{TAG}"))
    require(info["tag_name"] == TAG and info["published_at"] and not info["draft"] and not info["prerelease"],
            "Expected a public stable release")
    for name in ["SHA256SUMS"] + [filename(e["version"]) for e in entries]:
        url = asset_url(TAG, name)
        require(download(url) == (folder / name).read_bytes(), "Public asset differs from approved build")
    for entry in entries:
        entry.update(sourceUrl=asset_url(TAG, filename(entry["version"])), timestamp=info["published_at"])
    previous = catalog[0]["versions"]
    require(not {v["version"] for v in previous}.intersection(v["version"] for v in entries), "Already listed")
    catalog[0]["versions"] = entries[::-1] + previous
    print(json.dumps(catalog, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--published", action="store_true", help="Verify public downloads and print a proposal")
    args = parser.parse_args()
    catalog, entries = check(args.folder)
    if args.published:
        published(args.folder, catalog, entries)
    else:
        print("Verified both archives and catalog structure", file=sys.stderr)
