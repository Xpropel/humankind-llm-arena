"""Read-only publication checks for the Git index or every locally reachable commit.

Only Git objects are inspected. Never print matching lines or credential values.
Run from an independent checkout using Python 3.10+ and Git.
"""
import argparse
import json
import re
import subprocess
import sys
from pathlib import Path, PurePosixPath
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
EXACT = set("""
.gitattributes .gitignore README.md AGENTS.md SECURITY.md Directory.Build.props HumankindLLMArena.sln
BuildSafety/Build-Source.ps1 BuildSafety/Invoke-Guarded.ps1 BuildSafety/Probe-Child.ps1
docs/Architecture.md docs/Baselines.md docs/Development.md
docs/DynamicSchemaEnumAudit-37.csv docs/DynamicSchemaEnumAudit-37.json
docs/FallbackAuditAllowlist.json docs/FieldProvenanceAndFallbackRegistry.csv
docs/FieldProvenanceAndFallbackRegistry.json docs/Native411RouteAnd13SystemMatrix.json
docs/Native411RouteAnd13SystemMatrix.md docs/NativeOrders17.md docs/NativeRoutes-v0.6.17.csv
docs/RouteProofMatrix-411.csv docs/RouteProofMatrix-411.json
tools/verify_source.py tools/RuntimeBindingCheck/HarmonyWindow.cs
tools/NativeArenaCli/build_mac.sh tools/NativeArenaCli/build_win.ps1
tools/NativeArenaCli/README.md tools/PlayerDataAudit/native_route_sources.json
tools/PlayerDataAudit/baseline-0618.csv
""".split())
PATHS = re.compile(
    r"(?:src/(?:HumankindArena\.[A-Za-z]+|HumankindLLMBridge|PlayerScope)/"
    r"|tools/(?:BindingVerifier|MercuryApiDumper|Observer|PlayerDataAudit|TransferAudit|ScenarioBank)/)"
    r"[\w./-]+\.cs(?:proj)?|tools/NativeArenaCli/[\w.-]+\.(?:cpp|hpp)"
    r"|(?:src/HumankindArena\.WebDashboard/(?:tests|wwwroot)|tools/(?:Observer|ScenarioBank))/"
    r"[\w.-]+\.(?:cjs|js|css|html)|manuals/\d\d_[\w-]+\.md|scripts/profiles/[\w-]+\.example\.json"
)
BLOCK = re.compile(
    r"(?i)(?:^|/)(?:\.git|\.local|\.cli|bin|obj|logs?|captures?|runs(?:_archive)?|evidence|proof|"
    r"replays?|backups?|saves?|savegames?|managed|humankind_data|bepinex|node_modules|artifacts)(?:/|$)"
    r"|(?:\.local|\.private)\.|(?:^|/)\.env"
)
# Match recognizable credential formats, including keys embedded in documentation.
RULES = {
    "service token": re.compile(rb"(?i)(?:\bsk-[\w-]{9,}|github_pat_\w{20,}|gh[pousr]_\w{20,}|"
                                rb"\b(?:AKIA|ASIA)[A-Z0-9]{16}\b|AIza[\w-]{30,}|xox[baprs]-[\w-]{10,}|"
                                rb"\beyJ[\w-]{8,}\.[\w-]{6,}\.[\w-]{6,}|\bBearer\s+[\w+.~/-]{10,})"),
    "private key": re.compile(rb"-----BEGIN (?:[A-Z0-9 ]+ )?PRIVATE KEY-----"),
    "embedded data": re.compile(rb"[A-Za-z0-9+/]{300,}={0,2}|data:[\w/.-]+;base64,"),
    "private path": re.compile(rb"(?i)(?:[a-z]:[\\/]+users[\\/]+|/(?:Users|home)/|[a-z]:[\\/]+Gaming[\\/]+)"),
    "credential URL": re.compile(rb"(?i)https?://[^\s/@'\"<>]{1,100}:[^\s/@'\"<>]{8,100}@"),
    "secret query": re.compile(rb"(?i)[?&](?:api[_-]?key|access_token|auth_token|password|client_secret)=[\w.%+-]{8,}"),
}
ASSIGN = re.compile(
    rb"""(?ix)\b(?:api[-_]?key|password|passwd|secret|client[-_]?secret|access[-_]?token|refresh[-_]?token|
                auth[-_]?token|private[-_]?key|credential)\b
         [\\'"\s]{0,6}(?:=|:)\s*[@$\\]*['"]([^'"\\\r\n]{3,})['"]"""
)
# Strictly synthetic values used in negative transport and masking tests.
FIXTURES = {
    b"****", b"first", b"irrelevant reply content", b"fixture", b"sk-live-", b"sk-",
    b"test", b"xs-test-token", b"test-only", b"k-test-never-logged", b"sr21-test-secret", b"test-key",
    b"my-anthropic-secret-999",
}
ORIGINS = {
    "https://api.deepseek.com", "https://relay.example.invalid/v1",
    "http://127.0.0.1:18765", r".\runs",
}


def git(*args, data=None):
    return subprocess.run(["git", *args], cwd=ROOT, input=data, check=True, stdout=subprocess.PIPE).stdout


def entries(ref):
    stream = git("ls-files", "--stage", "-z") if ref is None else git("ls-tree", "-rz", ref)
    for row in stream.split(b"\0"):
        if not row:
            continue
        head, name = row.split(b"\t", 1)
        mode, second, third = head.split()
        if mode not in (b"100644", b"100755") or (ref is None and third != b"0"):
            raise ValueError("Refusing a link, submodule or unresolved index entry.")
        yield name.decode("utf-8"), second if ref is None else third


def objects(ids):
    if not ids:
        return
    # Keep memory bounded by batching object requests, including on Windows.
    for i in range(0, len(ids), 128):
        batch = ids[i:i+128]
        payload = git("cat-file", "--batch", data=b"\n".join(batch)+b"\n")
        offset = 0
        for expected in batch:
            end = payload.index(b"\n", offset)
            oid, kind, size = payload[offset:end].split()
            if oid != expected or kind not in (b"blob", b"commit", b"tag"):
                raise ValueError("Unexpected Git object.")
            offset = end + 1
            stop = offset + int(size)
            yield oid, payload[offset:stop]
            offset = stop + 1


def check_config(obj):
    if isinstance(obj, list):
        return all(map(check_config, obj))
    if not isinstance(obj, dict):
        return True
    for k, v in obj.items():
        if re.search(r"(?i)api[-_]?key|secret|password|credential|authorization|access[-_]?token|cookie", k):
            return False
        if isinstance(v, str) and (k.lower().endswith(("url", "directory", "path", "file")) or "://" in v) and v not in ORIGINS:
            return False
        if not check_config(v):
            return False
    return True


def check_content(name, raw):
    if len(raw) > 5 * 1024 * 1024 or b"\0" in raw or raw.startswith((b"MZ", b"PK\x03\x04", b"\x1f\x8b")):
        yield "binary or oversized file"
        return
    try:
        text = raw.decode("utf-8-sig")
        if name.endswith(".json"):
            obj = json.loads(text)
            if name.endswith(".example.json") and not check_config(obj):
                yield "unsafe profile"
        elif name.endswith((".props", ".csproj")):
            ET.fromstring(text)
    except (ValueError, ET.ParseError):
        yield "invalid UTF-8, XML or JSON"
        return
    for label, regex in RULES.items():
        m = regex.search(raw)
        if m:
            yield f"{label} at line {raw.count(bytes([10]), 0, m.start()) + 1}"
    if name == "tools/verify_source.py":
        return
    for m in ASSIGN.finditer(raw):
        if "/Tests/" in name and name.endswith("Tests.cs") and m[1] in FIXTURES:
            continue
        yield f"credential literal at line {raw.count(bytes([10]), 0, m.start()) + 1}"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--history", action="store_true", help="Scan every commit reachable from local refs plus tags")
    opts = parser.parse_args()
    revisions = git("rev-list", "--all").decode().splitlines() if opts.history else [None]
    if not revisions:
        raise ValueError("No commits to scan.")
    errors = set()
    index = {}
    for rev in revisions:
        seen = set()
        for name, oid in entries(rev):
            if (name not in EXACT and not PATHS.fullmatch(name)) or BLOCK.search(name) or ".." in PurePosixPath(name).parts:
                errors.add((name, "unexpected path"))
            if name.casefold() in seen:
                errors.add((name, "path collision"))
            seen.add(name.casefold())
            index.setdefault(oid, set()).add(name)
        # GitHub initializes an empty repository with its first file before accepting tree uploads.
        initial_readme = rev == "5df4e0dbad5946362f7d2d650da5d1f61c5ec952" and seen == {"readme.md"}
        if not initial_readme and not {"directory.build.props", "humankindllmarena.sln", "readme.md"} <= seen:
            errors.add(("tree", "missing project root files"))
    blobs = len(index)
    if opts.history:
        for rev in revisions:
            index[rev.encode()] = {"<commit>"}
        for row in git("for-each-ref", "--format=%(objecttype) %(objectname)", "refs/tags").splitlines():
            kind, oid = row.split()
            if kind == b"tag":
                index[oid] = {"<tag>"}
    for oid, raw in objects(list(index)):
        for name in index[oid]:
            errors.update((name, issue) for issue in check_content(name, raw))
    for name, issue in sorted(errors):
        print(f"{name} | {issue}", file=sys.stderr)
    print(f"trees={len(revisions)} unique_blobs={blobs} findings={len(errors)}")
    return int(bool(errors))


if __name__ == "__main__":
    sys.exit(main())
