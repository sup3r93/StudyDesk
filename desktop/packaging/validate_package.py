"""Validate an inert StudyDesk package without executing, installing or changing it."""

from __future__ import annotations

import argparse
import hashlib
from html.parser import HTMLParser
import json
import os
from pathlib import Path
import re
import stat
import struct
import sys
from typing import Any
import uuid

MANIFEST_PATH = "runtime/state/install-manifest.json"
LOCK_PATH = "runtime/state/installation.lock"
MAX_MANIFEST_BYTES = 2 * 1024 * 1024
MAX_FILES = 10000
MAX_DIRECTORIES = 1000
MAX_FILE_BYTES = 1024 * 1024 * 1024
MAX_TOTAL_BYTES = 4 * 1024 * 1024 * 1024
VERSION_PATTERN = re.compile(r"[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9]+(?:\.[A-Za-z0-9]+)*)?\Z")
ASSET_PATTERN = re.compile(r"[A-Za-z0-9_-][A-Za-z0-9._-]*\.(?:js|css|png|jpe?g|webp|woff2?|ttf)\Z")
LOCALE_PATTERN = re.compile(r"[A-Za-z0-9_-]+\.pak\Z")
SHA256_PATTERN = re.compile(r"[0-9a-fA-F]{64}\Z")
RESERVED_NAMES = {"CON", "PRN", "AUX", "NUL"} | {
    prefix + suffix for prefix in ("COM", "LPT") for suffix in "123456789¹²³"
}
ROOT_FILES = {
    "development": {"README.md", "StudyDesk.exe"},
    "final": {"README.md", "StudyDesk.exe", "Updater.exe", "Uninstaller.exe"},
}
APP_FILES = {
    "StudyDesk.exe", "StudyDesk.dll", "StudyDesk.deps.json", "StudyDesk.runtimeconfig.json",
    "StudyDesk.Desktop.Core.dll", "StudyDesk.Personal.Core.dll", "StudyDesk.Backup.Core.dll", "StudyDesk.Maintenance.Core.dll", "StudyDesk.Contracts.dll", "StudyDesk.Installation.Core.dll", "Microsoft.Data.Sqlite.dll",
    "SQLitePCLRaw.batteries_v2.dll", "SQLitePCLRaw.core.dll", "SQLitePCLRaw.provider.e_sqlite3.dll",
    "e_sqlite3.dll", "CefSharp.dll", "CefSharp.Core.dll", "CefSharp.Core.Runtime.dll", "CefSharp.Wpf.dll",
    "CefSharp.BrowserSubprocess.Core.dll", "CefSharp.BrowserSubprocess.dll", "CefSharp.BrowserSubprocess.exe",
    "CefSharp.BrowserSubprocess.runtimeconfig.json", "Ijwhost.dll", "libcef.dll", "chrome_elf.dll",
    "dxcompiler.dll", "chrome_100_percent.pak", "chrome_200_percent.pak", "resources.pak", "icudtl.dat",
    "v8_context_snapshot.bin", "vk_swiftshader.dll", "vk_swiftshader_icd.json", "vulkan-1.dll",
}
OPTIONAL_APP_FILES = {
    name + suffix for name in ("StudyDesk", "StudyDesk.Desktop.Core", "StudyDesk.Personal.Core", "StudyDesk.Backup.Core", "StudyDesk.Maintenance.Core", "StudyDesk.Contracts", "StudyDesk.Installation.Core")
    for suffix in (".pdb", ".xml")
}
NOTICE_FILES = {
    "CEF.LICENSE.txt", "CefSharp.LICENSE.txt", "Chromium.NOTICES.html", "Chromium.NOTICES.provenance.txt",
    "Editor.NOTICES.txt", "Runtime.NOTICES.txt", "SQLite.NOTICES.txt", "SQLitePCLRaw.LICENSE.txt",
}
VALIDATION_SCOPE = (
    "Static layout and SHA-256 consistency only. Hashes do not authenticate a release. "
    "Executables, prerequisites, maintenance behavior and license completeness are not qualified."
)


class PackageValidationError(ValueError):
    """Represent an expected package-format validation failure."""


class _EditorReferences(HTMLParser):
    """Collect entry-page asset paths without opening or rendering external resources."""

    def __init__(self) -> None:
        """Create independent script and stylesheet collections."""
        super().__init__(convert_charrefs=True)
        self.scripts: list[str] = []
        self.styles: list[str] = []

    def handle_starttag(self, tag: str, attrs: list[tuple[str, str | None]]) -> None:
        """Reject ambiguous attributes and retain only script/stylesheet file references."""
        values = dict(attrs)
        if len(values) != len(attrs):
            raise PackageValidationError("The editor entry page contains repeated HTML attributes.")
        if tag == "script":
            source = values.get("src")
            if not source:
                raise PackageValidationError("Editor scripts must have explicit local file paths.")
            self.scripts.append(source)
        if tag == "link" and "stylesheet" in (values.get("rel") or "").lower().split():
            source = values.get("href")
            if not source:
                raise PackageValidationError("An editor stylesheet has no path.")
            self.styles.append(source)


def _path_parts(value: str) -> tuple[str, ...]:
    """Validate relative POSIX paths using conservative Windows filename rules."""
    if not isinstance(value, str) or not value or len(value) > 512 or "\\" in value or value.startswith("/"):
        raise PackageValidationError("Package paths must be bounded relative POSIX paths.")
    parts = tuple(value.split("/"))
    for part in parts:
        if not part or part in (".", "..") or len(part) > 255 or part.endswith((".", " ")):
            raise PackageValidationError("A package path contains a noncanonical segment.")
        if any(ord(c) < 32 or ord(c) == 127 or c in '<>:"|?*' for c in part):
            raise PackageValidationError("A package path contains a forbidden Windows character or stream separator.")
        if part.split(".", 1)[0].upper() in RESERVED_NAMES:
            raise PackageValidationError("A package path contains a reserved Windows device name.")
    return parts


def _valid_version(value: Any) -> bool:
    """Recognize a bounded version segment rather than a path or executable selector."""
    return isinstance(value, str) and len(value) <= 64 and VERSION_PATTERN.fullmatch(value) is not None


def _is_reparse(info: os.stat_result) -> bool:
    """Detect symbolic links and all Windows reparse-point kinds, including junctions."""
    return stat.S_ISLNK(info.st_mode) or bool(getattr(info, "st_file_attributes", 0) & 0x400)


def _check_root(root: Path) -> None:
    """Reject relative roots and linked ancestors before inspecting package children."""
    if not root.is_absolute():
        raise PackageValidationError("The package root must be an absolute directory.")
    for candidate in (root, *root.parents):
        info = candidate.lstat()
        if _is_reparse(info):
            raise PackageValidationError("The package root and its ancestors must not contain reparse points.")
        if not stat.S_ISDIR(info.st_mode):
            raise PackageValidationError("The package root and its ancestors must be directories.")


def _allowed_directory(parts: tuple[str, ...]) -> bool:
    """Allow only versioned app trees, inert state and an empty reserved tools directory."""
    if parts in (("runtime",), ("runtime", "app"), ("runtime", "state"), ("runtime", "tools")):
        return True
    if len(parts) < 3 or parts[:2] != ("runtime", "app") or not _valid_version(parts[2]):
        return False
    return len(parts) == 3 or parts[3:] in (("editor",), ("editor", "assets"), ("locales",), ("ThirdParty",))


def _allowed_file(parts: tuple[str, ...], profile: str) -> bool:
    """Allow pinned filenames and narrow asset patterns instead of arbitrary DLL/EXE extensions."""
    if len(parts) == 1:
        return parts[0] in ROOT_FILES[profile]
    if "/".join(parts) in (MANIFEST_PATH, LOCK_PATH):
        return True
    if len(parts) < 4 or parts[:2] != ("runtime", "app") or not _valid_version(parts[2]):
        return False
    relative = parts[3:]
    if len(relative) == 1:
        return relative[0] in APP_FILES | OPTIONAL_APP_FILES
    if relative == ("editor", "index.html"):
        return True
    if len(relative) == 3 and relative[:2] == ("editor", "assets"):
        return ASSET_PATTERN.fullmatch(relative[2]) is not None
    if len(relative) == 2 and relative[0] == "locales":
        return LOCALE_PATTERN.fullmatch(relative[1]) is not None
    return len(relative) == 2 and relative[0] == "ThirdParty" and relative[1] in NOTICE_FILES


def _scan(root: Path, profile: str) -> tuple[dict[str, Path], set[str]]:
    """Inventory a bounded tree without traversing links or unapproved directories."""
    files: dict[str, Path] = {}
    directories: set[str] = set()
    seen: set[str] = set()
    pending = [root]
    total_bytes = 0
    while pending:
        current = pending.pop()
        with os.scandir(current) as entries:
            for entry in entries:
                child = Path(entry.path)
                relative = child.relative_to(root).as_posix()
                parts = _path_parts(relative)
                if relative.casefold() in seen:
                    raise PackageValidationError("The package contains case-insensitive path collisions.")
                seen.add(relative.casefold())
                info = child.lstat()
                if _is_reparse(info):
                    raise PackageValidationError(f"Reparse points are forbidden: {relative}")
                if child.name.casefold() == "d3dcompiler_47.dll":
                    raise PackageValidationError("The Windows-provided optional D3D compiler must not be bundled.")
                if stat.S_ISDIR(info.st_mode):
                    if not _allowed_directory(parts):
                        raise PackageValidationError(f"An unapproved package directory is present: {relative}")
                    directories.add(relative)
                    if len(directories) > MAX_DIRECTORIES:
                        raise PackageValidationError("The package exceeds its directory limit.")
                    pending.append(child)
                elif stat.S_ISREG(info.st_mode):
                    if not _allowed_file(parts, profile):
                        raise PackageValidationError(f"An unapproved package file is present: {relative}")
                    if info.st_nlink > 1:
                        raise PackageValidationError(f"Hard-linked package files are forbidden: {relative}")
                    if (info.st_size == 0 and relative != LOCK_PATH) or (relative == LOCK_PATH and info.st_size != 0) or info.st_size > MAX_FILE_BYTES:
                        raise PackageValidationError(f"A package file is empty or exceeds its size limit: {relative}")
                    files[relative] = child
                    total_bytes += info.st_size
                    if len(files) > MAX_FILES or total_bytes > MAX_TOTAL_BYTES:
                        raise PackageValidationError("The package exceeds its file count or total size limit.")
                else:
                    raise PackageValidationError(f"Special filesystem entries are forbidden: {relative}")
    return files, directories


def _unique_object(pairs: list[tuple[str, Any]]) -> dict[str, Any]:
    """Reject duplicate fields rather than letting a later value change a manifest's meaning."""
    result: dict[str, Any] = {}
    for key, value in pairs:
        if key in result:
            raise PackageValidationError("The installation manifest contains duplicate JSON fields.")
        result[key] = value
    return result


def _invalid_constant(value: str) -> None:
    """Reject nonstandard floating-point constants in a JSON manifest."""
    raise PackageValidationError(f"The manifest contains a nonstandard JSON constant: {value}")


def _read_manifest(path: Path, profile: str) -> tuple[dict[str, Any], dict[str, str]]:
    """Validate the approved v1 schema and all paths before joining inventory paths to disk."""
    if path.stat().st_size > MAX_MANIFEST_BYTES:
        raise PackageValidationError("The installation manifest exceeds its size limit.")
    manifest = json.loads(
        path.read_text(encoding="utf-8"),
        object_pairs_hook=_unique_object,
        parse_constant=_invalid_constant,
    )
    required = {"formatVersion", "applicationId", "installationId", "profile", "activeVersion", "files"}
    if not isinstance(manifest, dict) or set(manifest) != required:
        raise PackageValidationError("The installation manifest fields do not match schema version one.")
    if (
        type(manifest["formatVersion"]) is not int
        or manifest["formatVersion"] != 1
        or manifest["applicationId"] != "StudyDesk"
    ):
        raise PackageValidationError("The manifest has an unsupported format or application identity.")
    identity = manifest["installationId"]
    try:
        valid_identity = (
            isinstance(identity, str)
            and str(uuid.UUID(identity)) == identity
            and uuid.UUID(identity).int != 0
        )
    except ValueError:
        valid_identity = False
    if not valid_identity:
        raise PackageValidationError("The installation identity must be a nonzero canonical UUID.")
    if manifest["profile"] != profile:
        raise PackageValidationError("The manifest profile does not match the requested validation profile.")
    if not _valid_version(manifest["activeVersion"]):
        raise PackageValidationError("The active version must be one bounded version directory segment.")
    entries = manifest["files"]
    if not isinstance(entries, list) or not entries or len(entries) > MAX_FILES:
        raise PackageValidationError("The manifest file inventory is empty or exceeds its limit.")
    inventory: dict[str, str] = {}
    seen: set[str] = set()
    for entry in entries:
        if not isinstance(entry, dict) or set(entry) != {"path", "sha256"}:
            raise PackageValidationError("Each inventory entry must contain only path and sha256.")
        relative = entry["path"]
        parts = _path_parts(relative)
        if relative == MANIFEST_PATH or not _allowed_file(parts, profile):
            raise PackageValidationError("A manifest path is self-referential or outside the approved layout.")
        if relative.casefold() in seen:
            raise PackageValidationError("The manifest contains case-insensitive path collisions.")
        seen.add(relative.casefold())
        digest = entry["sha256"]
        if not isinstance(digest, str) or SHA256_PATTERN.fullmatch(digest) is None:
            raise PackageValidationError("Each digest must contain exactly 64 hexadecimal SHA-256 characters.")
        inventory[relative] = digest.lower()
    return manifest, inventory


def _read_bounded_text(path: Path, maximum_bytes: int) -> str:
    """Decode one bounded text resource without evaluating its contents."""
    if path.stat().st_size > maximum_bytes:
        raise PackageValidationError(f"A text resource exceeds its size limit: {path.name}")
    return path.read_text(encoding="utf-8")


def _check_executable(path: Path) -> None:
    """Check basic x64 PE identity without loading or claiming to trust the binary."""
    with path.open("rb") as executable:
        header = executable.read(64)
        if len(header) != 64 or header[:2] != b"MZ":
            raise PackageValidationError(f"An executable has no basic PE header: {path.name}")
        offset = struct.unpack_from("<I", header, 60)[0]
        if offset < 64 or offset > min(path.stat().st_size - 6, 1024 * 1024):
            raise PackageValidationError(f"An executable has an invalid PE header offset: {path.name}")
        executable.seek(offset)
        if executable.read(6) != b"PE\0\0\x64\x86":
            raise PackageValidationError(f"An executable is not an x64 PE image: {path.name}")


def _check_editor(prefix: str, files: dict[str, Path]) -> None:
    """Require existing local entry-page JavaScript and CSS references inside editor/assets."""
    parser = _EditorReferences()
    parser.feed(_read_bounded_text(files[prefix + "editor/index.html"], 1024 * 1024))
    parser.close()
    if not parser.scripts or not parser.styles:
        raise PackageValidationError("The editor must reference at least one script and one stylesheet.")
    for reference in parser.scripts + parser.styles:
        if not reference.startswith("./assets/"):
            raise PackageValidationError("Editor entry assets must use local ./assets/ paths.")
        relative = reference[2:]
        parts = _path_parts(relative)
        if len(parts) != 2 or parts[0] != "assets" or ASSET_PATTERN.fullmatch(parts[1]) is None:
            raise PackageValidationError("An editor entry asset has an unsupported path.")
        if prefix + "editor/" + relative not in files:
            raise PackageValidationError("The editor entry page references a missing bundled asset.")


def _check_complete(files: dict[str, Path], directories: set[str], manifest: dict[str, Any], profile: str) -> None:
    """Require root files, complete app versions, bilingual instructions and current notices."""
    missing_root = (ROOT_FILES[profile] | {LOCK_PATH}) - files.keys()
    if missing_root:
        raise PackageValidationError("Required root files are missing: " + ", ".join(sorted(missing_root)))
    readme = _read_bounded_text(files["README.md"], 1024 * 1024)
    if (
        not re.search(r"^## English\s*$", readme, re.MULTILINE)
        or not re.search(r"^## Italiano\s*$", readme, re.MULTILINE)
    ):
        raise PackageValidationError("The root README must contain English and Italiano sections.")
    versions = sorted(path for path in directories if len(path.split("/")) == 3 and path.startswith("runtime/app/"))
    if "runtime/app/" + manifest["activeVersion"] not in versions:
        raise PackageValidationError("The active app version is absent from the package.")
    required = (
        APP_FILES
        | {"editor/index.html", "locales/en-US.pak", "locales/it.pak"}
        | {"ThirdParty/" + name for name in NOTICE_FILES}
    )
    for version in versions:
        prefix = version + "/"
        missing = sorted(name for name in required if prefix + name not in files)
        if missing:
            raise PackageValidationError(f"An app version is incomplete ({version}): " + ", ".join(missing))
        _check_editor(prefix, files)
    for relative, path in files.items():
        if relative.endswith(".exe"):
            _check_executable(path)


def _hash_file(path: Path) -> tuple[str, int]:
    """Stream SHA-256 in bounded chunks without retaining Chromium binaries in memory."""
    digest = hashlib.sha256()
    count = 0
    with path.open("rb") as content:
        while chunk := content.read(1024 * 1024):
            count += len(chunk)
            if count > MAX_FILE_BYTES:
                raise PackageValidationError("A file grew beyond its size limit during validation.")
            digest.update(chunk)
    return digest.hexdigest(), count


def validate_package(root: Path, profile: str) -> dict[str, Any]:
    """Report static integrity of quiescent staging; never install, launch, repair or delete."""
    report: dict[str, Any] = {
        "formatVersion": 1, "profile": profile, "valid": False, "filesChecked": 0,
        "bytesHashed": 0, "errors": [], "scope": VALIDATION_SCOPE,
    }
    try:
        if profile not in ROOT_FILES:
            raise PackageValidationError("The validation profile must be development or final.")
        _check_root(root)
        files, directories = _scan(root, profile)
        if MANIFEST_PATH not in files:
            raise PackageValidationError("The installation manifest is missing.")
        manifest, inventory = _read_manifest(files[MANIFEST_PATH], profile)
        if set(files) - {MANIFEST_PATH} != set(inventory):
            raise PackageValidationError("The manifest inventory does not exactly match all packaged files.")
        _check_complete(files, directories, manifest, profile)
        for relative in sorted(inventory):
            digest, count = _hash_file(files[relative])
            report["filesChecked"] += 1
            report["bytesHashed"] += count
            if digest != inventory[relative]:
                raise PackageValidationError(f"A package file does not match its SHA-256 digest: {relative}")
        report["valid"] = True
    except (PackageValidationError, OSError, UnicodeError, json.JSONDecodeError, RecursionError) as error:
        report["errors"].append(str(error))
    return report


def main(argv: list[str] | None = None) -> int:
    """Print a JSON report and return valid, invalid or argument-error exit codes."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, required=True, help="Absolute inert package staging directory.")
    parser.add_argument("--profile", choices=tuple(ROOT_FILES), required=True, help="Explicit package layout profile.")
    args = parser.parse_args(argv)
    report = validate_package(args.root, args.profile)
    print(json.dumps(report, ensure_ascii=True, indent=2))
    return 0 if report["valid"] else 1


if __name__ == "__main__":
    sys.exit(main())
