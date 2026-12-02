"""Copy an explicit clean publish into a new structured staging directory; never install or launch it."""

from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import shutil
import stat
import sys
import uuid

import validate_package as policy


def _inside(child: Path, parent: Path) -> bool:
    """Compare normalized absolute paths using the platform's filename case rules."""
    child_text = os.path.normcase(os.path.abspath(child))
    parent_text = os.path.normcase(os.path.abspath(parent))
    return child_text == parent_text or child_text.startswith(parent_text.rstrip(os.sep) + os.sep)


def _source_files(root: Path, version: str) -> dict[str, Path]:
    """Preflight a clean pinned publish tree before creating any output directory."""
    policy._check_root(root)
    files: dict[str, Path] = {}
    seen: set[str] = set()
    pending = [root]
    count_directories = 0
    total_bytes = 0
    while pending:
        current = pending.pop()
        with os.scandir(current) as entries:
            for entry in entries:
                path = Path(entry.path)
                relative = path.relative_to(root).as_posix()
                parts = policy._path_parts(relative)
                if relative.casefold() in seen:
                    raise policy.PackageValidationError("The publish contains case-insensitive path aliases.")
                seen.add(relative.casefold())
                info = path.lstat()
                if policy._is_reparse(info):
                    raise policy.PackageValidationError("The publish contains a reparse point.")
                if path.name.casefold() == "d3dcompiler_47.dll":
                    raise policy.PackageValidationError(
                        "The publish contains the forbidden optional Windows compiler."
                    )
                package_parts = ("runtime", "app", version, *parts)
                if stat.S_ISDIR(info.st_mode):
                    count_directories += 1
                    if not policy._allowed_directory(package_parts) or count_directories > policy.MAX_DIRECTORIES:
                        raise policy.PackageValidationError("The publish contains an unapproved directory.")
                    pending.append(path)
                elif stat.S_ISREG(info.st_mode):
                    if (
                        not policy._allowed_file(package_parts, "development")
                        or info.st_nlink > 1 or info.st_size < 1 or info.st_size > policy.MAX_FILE_BYTES
                    ):
                        raise policy.PackageValidationError(
                            "The publish contains an unapproved, linked or invalid file."
                        )
                    files[relative] = path
                    total_bytes += info.st_size
                    if len(files) > policy.MAX_FILES or total_bytes > policy.MAX_TOTAL_BYTES:
                        raise policy.PackageValidationError("The publish exceeds its package bounds.")
                else:
                    raise policy.PackageValidationError("The publish contains a special filesystem entry.")
    required = (
        policy.APP_FILES | {"editor/index.html", "locales/en-US.pak", "locales/it.pak"}
        | {"ThirdParty/" + name for name in policy.NOTICE_FILES}
    )
    if not required.issubset(files):
        raise policy.PackageValidationError("The publish is incomplete; no staging directory was created.")
    policy._check_editor("", files)
    for relative, path in files.items():
        if relative.endswith(".exe"):
            policy._check_executable(path)
    return files


def stage_package(
    publish_root: Path, launcher: Path, output: Path, version: str, profile: str = "development",
    *, updater: Path | None = None, uninstaller: Path | None = None,
) -> dict:
    """Create only a new explicit output, preserve all source files, and validate the finished copied inventory."""
    if profile not in ("development", "final"):
        raise policy.PackageValidationError("The explicit staging profile is unsupported.")
    if profile == "final" and (updater is None or uninstaller is None):
        raise policy.PackageValidationError("The final layout requires both real maintenance executable inputs.")
    if profile == "development" and (updater is not None or uninstaller is not None):
        raise policy.PackageValidationError("Maintenance executables require the explicit final layout profile.")
    if not policy._valid_version(version):
        raise policy.PackageValidationError("The package version must be one safe version directory segment.")
    if not output.is_absolute() or not launcher.is_absolute() or not publish_root.is_absolute():
        raise policy.PackageValidationError("All staging inputs and the output must be absolute paths.")
    if output.exists() or output.is_symlink():
        raise policy.PackageValidationError("The staging output already exists and will not be replaced.")
    policy._check_root(output.parent)
    if _inside(output, publish_root) or _inside(publish_root, output):
        raise policy.PackageValidationError("The publish and staging directories must not overlap.")
    executables = {"StudyDesk.exe": launcher}
    if profile == "final":
        assert updater is not None and uninstaller is not None
        executables.update({"Updater.exe": updater, "Uninstaller.exe": uninstaller})
    for source in executables.values():
        if not source.is_absolute():
            raise policy.PackageValidationError("Each executable input must be an absolute path.")
        policy._check_root(source.parent)
        source_info = source.lstat()
        if (policy._is_reparse(source_info) or not stat.S_ISREG(source_info.st_mode)
                or source_info.st_nlink != 1 or not 0 < source_info.st_size <= policy.MAX_FILE_BYTES):
            raise policy.PackageValidationError("Each executable input must be one bounded ordinary unlinked file.")
        policy._check_executable(source)
    source_files = _source_files(publish_root, version)
    output.mkdir()
    app = output / "runtime" / "app" / version
    app.mkdir(parents=True)
    for relative, source in sorted(source_files.items()):
        target = app / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(source, target)
    for name, source in executables.items():
        shutil.copy2(source, output / name)
    (output / "README.md").write_text(_package_readme(version, profile), encoding="utf-8", newline="\n")
    state = output / "runtime" / "state"
    state.mkdir()
    (state / "installation.lock").write_bytes(b"")
    (output / "runtime" / "tools").mkdir()
    manifest = {
        "formatVersion": 1,
        "applicationId": "StudyDesk",
        "installationId": str(uuid.uuid4()),
        "profile": profile,
        "activeVersion": version,
        "files": [
            {"path": path.relative_to(output).as_posix(), "sha256": policy._hash_file(path)[0]}
            for path in sorted(output.rglob("*")) if path.is_file()
        ],
    }
    (output / policy.MANIFEST_PATH).write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    return policy.validate_package(output, profile)


def _package_readme(version: str, profile: str) -> str:
    """Describe the actual copied layout and honest development qualification in both languages."""
    english_tools = (
        "Updater.exe verifies an offline signed update with a separately trusted public-key fingerprint. "
        "It preserves the previous binary version; this is not a rollback of personal data.\n"
        "Uninstaller.exe previews program files and requires confirmation. Personal and unknown files remain. "
        "Its own executable and the empty installation gate remain and are reported explicitly.\n"
        "If maintenance was interrupted, use its explicit recovery action before opening the app.\n"
        if profile == "final" else
        "This layout includes the launcher only; maintenance executables are not copied into this profile.\n"
    )
    italian_tools = (
        "Updater.exe verifica un pacchetto offline firmato con un'impronta di chiave pubblica attendibile "
        "ottenuta separatamente. Conserva i binari precedenti, senza promettere un ripristino dei dati personali.\n"
        "Uninstaller.exe mostra i file del programma e chiede conferma. I file personali e sconosciuti restano. "
        "Rimangono il suo eseguibile e il file vuoto di blocco, indicati esplicitamente nel risultato.\n"
        "Dopo una manutenzione interrotta usa il recupero esplicito prima di aprire l'app.\n"
        if profile == "final" else
        "Questo profilo contiene solo il launcher; gli eseguibili di manutenzione non vengono copiati.\n"
    )
    return (
        "# StudyDesk - development preview\n\n## English\n\n"
        "Made with AI assistance. This is a locally staged preview, not an installer or an authenticated release.\n"
        "Requires Windows x64, the installed .NET 10 Desktop Runtime x64 and a compatible Visual C++ runtime.\n"
        "Run StudyDesk.exe. Use StudyDesk.exe --diagnose with stdout redirected for static diagnostics.\n"
        + english_tools +
        "Do not move individual files inside runtime/app. Original notices are under runtime/app/" + version +
        "/ThirdParty. Private application data is not included in this package.\n"
        "Package hashes establish consistency, not publisher authenticity. Real-window, clean-machine and "
        "distribution qualification remain separate checks. No executable elevates privileges.\n"
        "The launcher scrubs the child environment; its own runtime starts before managed code can scrub it.\n\n"
        "## Italiano\n\n"
        "Realizzato con assistenza AI. Questa copia locale di sviluppo non è un installer o una release autenticata.\n"
        "Richiede Windows x64, .NET 10 Desktop Runtime x64 installato e un runtime Visual C++ compatibile.\n"
        "Avvia StudyDesk.exe. Usa StudyDesk.exe --diagnose con stdout reindirizzato per la diagnosi statica.\n"
        + italian_tools +
        "Non spostare singolarmente i file in runtime/app. Gli avvisi originali sono in runtime/app/" + version +
        "/ThirdParty. I dati privati dell'app non sono inclusi nel pacchetto.\n"
        "Gli hash dimostrano coerenza, non autenticità dell'autore. Restano controlli della finestra reale, "
        "PC pulito e distribuzione. Nessun eseguibile richiede elevazione.\n"
        "Il launcher pulisce l'ambiente del figlio; il proprio runtime parte prima di quel controllo gestito.\n"
    )


def main(argv: list[str] | None = None) -> int:
    """Require explicit source/output arguments and preserve a failed new staging tree for inspection."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--publish-root", type=Path, required=True)
    parser.add_argument("--launcher", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument("--profile", choices=("development", "final"), default="development")
    parser.add_argument("--updater", type=Path)
    parser.add_argument("--uninstaller", type=Path)
    args = parser.parse_args(argv)
    try:
        report = stage_package(args.publish_root, args.launcher, args.output, args.version, args.profile, updater=args.updater, uninstaller=args.uninstaller)
    except (policy.PackageValidationError, OSError, UnicodeError) as error:
        report = {
            "valid": False, "errors": [str(error)],
            "scope": "No install, launch, update or removal was performed.",
        }
    print(json.dumps(report, ensure_ascii=True, indent=2))
    return 0 if report["valid"] else 1


if __name__ == "__main__":
    sys.exit(main())
