"""Exercise static packaging rules using private, inert temporary trees and no native execution."""

from __future__ import annotations

from contextlib import redirect_stdout
import hashlib
import importlib.util
import io
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest import mock

sys.dont_write_bytecode = True
VALIDATOR_PATH = Path(__file__).resolve().parents[2] / "packaging" / "validate_package.py"
SPEC = importlib.util.spec_from_file_location("studydesk_package_validator", VALIDATOR_PATH)
assert SPEC is not None and SPEC.loader is not None
VALIDATOR = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(VALIDATOR)


class PackageFixture:
    """Own one synthetic package whose PE headers are inert and never executed."""

    def __init__(self, parent: Path, profile: str = "development") -> None:
        """Populate the expected layout without reading installed apps or personal data."""
        self.root = parent / "StudyDesk"
        self.root.mkdir()
        self.profile = profile
        self.version = "0.1.0-preview.1"
        self.app = self.root / "runtime" / "app" / self.version
        self.app.mkdir(parents=True)
        self.write("README.md", "# StudyDesk\n\n## English\nInstructions.\n\n## Italiano\nIstruzioni.\n")
        for name in VALIDATOR.ROOT_FILES[profile]:
            if name.endswith(".exe"):
                self.write(name, self.pe())
        for name in VALIDATOR.APP_FILES:
            self.write(
                f"runtime/app/{self.version}/{name}",
                self.pe() if name.endswith(".exe") else b"Inert package fixture.\n",
            )
        for name in VALIDATOR.NOTICE_FILES:
            self.write(
                f"runtime/app/{self.version}/ThirdParty/{name}",
                "Synthetic notice fixture; not a redistributed license.\n",
            )
        self.write(f"runtime/app/{self.version}/locales/en-US.pak", b"Inert locale.\n")
        self.write(f"runtime/app/{self.version}/locales/it.pak", b"Inert locale.\n")
        self.write(f"runtime/app/{self.version}/editor/assets/index-test.js", "/* Inert script, never evaluated. */")
        self.write(f"runtime/app/{self.version}/editor/assets/index-test.css", "/* Inert stylesheet. */")
        self.write(f"runtime/app/{self.version}/editor/index.html", (
            '<!doctype html><html><head><script src="./assets/index-test.js"></script>'
            '<link rel="stylesheet" href="./assets/index-test.css"></head><body></body></html>'
        ))
        (self.root / "runtime" / "tools").mkdir()
        self.write(VALIDATOR.LOCK_PATH, b"")
        self.manifest_path = self.root / VALIDATOR.MANIFEST_PATH
        self.refresh_manifest()

    @staticmethod
    def pe() -> bytes:
        """Create only a recognizable basic x64 header, deliberately not a runnable binary."""
        content = bytearray(256)
        content[:2] = b"MZ"
        struct.pack_into("<I", content, 60, 128)
        content[128:134] = b"PE\0\0\x64\x86"
        return bytes(content)

    def write(self, relative: str, content: str | bytes) -> Path:
        """Write one explicitly controlled synthetic file inside the owned fixture."""
        path = self.root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(content.encode("utf-8") if isinstance(content, str) else content)
        return path

    def refresh_manifest(self) -> None:
        """Create complete test inventory hashes without using the validator's hashing code."""
        entries = []
        for path in sorted(self.root.rglob("*")):
            if path.is_file() and path != self.manifest_path:
                entries.append({
                    "path": path.relative_to(self.root).as_posix(),
                    "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
                })
        self.manifest = {
            "formatVersion": 1,
            "applicationId": "StudyDesk",
            "installationId": "00000000-0000-0000-0000-000000000001",
            "profile": self.profile,
            "activeVersion": self.version,
            "files": entries,
        }
        self.save_manifest()

    def save_manifest(self) -> None:
        """Persist the fixture's current manifest, including intentional invalid test values."""
        self.write(VALIDATOR.MANIFEST_PATH, json.dumps(self.manifest))

    def validate(self, profile: str | None = None) -> dict:
        """Call the public pure-validation entry point without executing packaged binaries."""
        return VALIDATOR.validate_package(self.root, profile or self.profile)


class PackageLayoutTests(unittest.TestCase):
    """Verify completeness, bounded paths, integrity, linked-file rejection and read-only behavior."""

    def setUp(self) -> None:
        """Allocate a private temporary directory owned only by this test."""
        self.temporary = tempfile.TemporaryDirectory(prefix="studydesk-package-tests-")
        self.addCleanup(self.temporary.cleanup)
        self.parent = Path(self.temporary.name).absolute()
        self.files = PackageFixture(self.parent)

    def assert_invalid(self, report: dict, message: str | None = None) -> None:
        """Require an explicit failure report instead of an exception or misleading valid result."""
        self.assertFalse(report["valid"])
        self.assertTrue(report["errors"])
        if message:
            self.assertIn(message, report["errors"][0])

    def test_development_layout_passes_without_maintenance_placeholders(self) -> None:
        """Accept exactly the temporary two-file root and a complete versioned app."""
        report = self.files.validate()
        self.assertTrue(report["valid"], report["errors"])
        self.assertEqual(len(self.files.manifest["files"]), report["filesChecked"])
        self.assertGreater(report["bytesHashed"], 0)
        self.assertIn("do not authenticate", report["scope"])
        self.assertFalse((self.files.root / "Updater.exe").exists())
        self.assertFalse((self.files.root / "Uninstaller.exe").exists())

    def test_final_layout_requires_both_maintenance_entries(self) -> None:
        """Keep the four-file final requirement separate from the temporary development profile."""
        self.files.manifest["profile"] = "final"
        self.files.save_manifest()
        self.assert_invalid(self.files.validate("final"), "Required root files")

    def test_final_structure_is_not_claimed_as_functional_qualification(self) -> None:
        """Accept synthetic final structure only with the report's explicit qualification limitation."""
        final_parent = self.parent / "final"
        final_parent.mkdir()
        files = PackageFixture(final_parent, "final")
        report = files.validate()
        self.assertTrue(report["valid"], report["errors"])
        self.assertIn("maintenance behavior", report["scope"])
        self.assertIn("not qualified", report["scope"])

    def test_development_rejects_maintenance_executables(self) -> None:
        """Refuse maintenance files in the declared temporary two-file profile."""
        self.files.write("Updater.exe", PackageFixture.pe())
        self.assert_invalid(self.files.validate(), "unapproved package file")

    def test_profile_mismatch_is_rejected(self) -> None:
        """Require the caller to choose the same explicit profile as the manifest."""
        self.assert_invalid(self.files.validate("final"), "profile does not match")

    def test_missing_root_readme_is_rejected(self) -> None:
        """Do not let a regenerated inventory conceal missing user instructions."""
        (self.files.root / "README.md").unlink()
        self.files.refresh_manifest()
        self.assert_invalid(self.files.validate(), "Required root files")

    def test_readme_requires_both_language_sections(self) -> None:
        """Require the one root document to contain English and Italian instructions."""
        self.files.write("README.md", "# StudyDesk\n## English\nOnly one language.\n")
        self.files.refresh_manifest()
        self.assert_invalid(self.files.validate(), "English and Italiano")

    def test_missing_pinned_binary_is_rejected(self) -> None:
        """Detect an omitted CEF library even when all remaining hashes are correct."""
        (self.files.app / "libcef.dll").unlink()
        self.files.refresh_manifest()
        self.assert_invalid(self.files.validate(), "libcef.dll")

    def test_every_current_notice_is_required(self) -> None:
        """Reject each independently missing current production notice after inventory refresh."""
        for name in sorted(VALIDATOR.NOTICE_FILES):
            with self.subTest(name=name):
                path = self.files.app / "ThirdParty" / name
                content = path.read_bytes()
                path.unlink()
                self.files.refresh_manifest()
                self.assert_invalid(self.files.validate(), name)
                path.write_bytes(content)
        self.files.refresh_manifest()

    def test_both_required_locale_files_are_checked(self) -> None:
        """Detect either missing locale rather than accepting the existence of any locale."""
        for name in ("en-US.pak", "it.pak"):
            with self.subTest(name=name):
                path = self.files.app / "locales" / name
                content = path.read_bytes()
                path.unlink()
                self.files.refresh_manifest()
                self.assert_invalid(self.files.validate(), name)
                path.write_bytes(content)

    def test_missing_editor_asset_is_rejected(self) -> None:
        """Detect an entry-page reference whose asset was omitted from a hash-consistent package."""
        (self.files.app / "editor" / "assets" / "index-test.js").unlink()
        self.files.refresh_manifest()
        self.assert_invalid(self.files.validate(), "missing bundled asset")

    def test_remote_and_escaping_editor_references_are_rejected(self) -> None:
        """Refuse URLs, root-relative paths and traversal rather than opening them."""
        sources = (
            "https://example.invalid/script.js", "//example.invalid/script.js",
            "./assets/../other.js", "./assets/x.js?token=marker",
        )
        for source in sources:
            with self.subTest(source=source):
                self.files.write(
                    f"runtime/app/{self.files.version}/editor/index.html",
                    f'<script src="{source}"></script>'
                    '<link rel="stylesheet" href="./assets/index-test.css">',
                )
                self.files.refresh_manifest()
                self.assert_invalid(self.files.validate())

    def test_editor_needs_explicit_script_and_stylesheet(self) -> None:
        """Reject an empty editor entry point despite the presence of unrelated asset files."""
        self.files.write(f"runtime/app/{self.files.version}/editor/index.html", "<!doctype html><html></html>")
        self.files.refresh_manifest()
        self.assert_invalid(self.files.validate(), "at least one script")

    def test_editor_repeated_attributes_are_rejected(self) -> None:
        """Avoid ambiguous entry-page attribute interpretation."""
        self.files.write(f"runtime/app/{self.files.version}/editor/index.html",
                         '<script src="./assets/index-test.js" src="https://example.invalid/x.js"></script>')
        self.files.refresh_manifest()
        self.assert_invalid(self.files.validate(), "repeated HTML attributes")

    def test_windows_optional_compiler_is_rejected_anywhere(self) -> None:
        """Refuse stale forbidden FXC rather than silently ignoring or deleting it."""
        self.files.write(f"runtime/app/{self.files.version}/d3dcompiler_47.dll", b"Inert stale marker.")
        self.assert_invalid(self.files.validate(), "must not be bundled")

    def test_unknown_root_files_and_nested_directories_are_rejected(self) -> None:
        """Keep the visible root and reserved tools directory under an explicit allowlist."""
        extra = self.files.write("extra.dll", b"Inert extra file.")
        self.assert_invalid(self.files.validate(), "unapproved package file")
        extra.unlink()
        (self.files.root / "runtime" / "tools" / "unreviewed").mkdir()
        self.assert_invalid(self.files.validate(), "unapproved package directory")

    def test_development_runtime_configuration_and_private_files_are_rejected(self) -> None:
        """Prevent development machine lookup paths, databases or secrets from entering distribution."""
        names = ("StudyDesk.runtimeconfig.dev.json", ".env", "workspace.sqlite3", "device-token.bin", "private.key")
        for name in names:
            with self.subTest(name=name):
                path = self.files.write(f"runtime/app/{self.files.version}/{name}", b"Inert sensitive-file marker.")
                self.assert_invalid(self.files.validate(), "unapproved package file")
                path.unlink()

    def test_manifest_must_exist_and_parse_strictly(self) -> None:
        """Turn missing, malformed, duplicate-field and nonstandard JSON into explicit invalid reports."""
        original = self.files.manifest_path.read_bytes()
        self.files.manifest_path.unlink()
        self.assert_invalid(self.files.validate(), "manifest is missing")
        for raw in (b"{broken", b'{"formatVersion":1,"formatVersion":2}', b'{"formatVersion":NaN}', b"[]"):
            with self.subTest(raw=raw):
                self.files.manifest_path.write_bytes(raw)
                self.assert_invalid(self.files.validate())
        self.files.manifest_path.write_bytes(original)

    def test_unknown_fields_identity_and_future_schema_are_rejected(self) -> None:
        """Reject ambiguous or unsupported metadata before hashing any inventory path."""
        original = dict(self.files.manifest)
        cases = (("unexpected", True), ("formatVersion", 2), ("formatVersion", True),
                 ("applicationId", "Other"), ("installationId", "00000000-0000-0000-0000-000000000000"),
                 ("installationId", "not-a-uuid"), ("activeVersion", "../outside"))
        for name, value in cases:
            with self.subTest(name=name, value=value):
                self.files.manifest = original | {name: value}
                self.files.save_manifest()
                self.assert_invalid(self.files.validate())

    def test_unsafe_manifest_paths_never_reach_file_hashing(self) -> None:
        """Refuse absolute, escaping, stream, device and noncanonical paths without reading their targets."""
        paths = ("../outside", "/outside", "C:/outside", r"C:\outside", r"\\server\share\x",
                 "runtime/app/0.1.0/../outside", "./README.md", "runtime//file", "",
                 "runtime/state/file:stream", "CON", "con.txt", "COM1.log", "LPT².txt",
                 "runtime/state/ending.", "runtime/state/ending ", "runtime/state/a\x00b")
        for path in paths:
            with self.subTest(path=path):
                self.files.refresh_manifest()
                self.files.manifest["files"].append({"path": path, "sha256": "0" * 64})
                self.files.save_manifest()
                with mock.patch.object(VALIDATOR, "_hash_file") as hashing:
                    self.assert_invalid(self.files.validate())
                    hashing.assert_not_called()

    def test_case_insensitive_manifest_collisions_are_rejected(self) -> None:
        """Reject aliases that could refer to one file on Windows."""
        path = f"runtime/app/{self.files.version}/editor/assets/INDEX-TEST.css"
        self.files.manifest["files"].append({"path": path, "sha256": "0" * 64})
        self.files.save_manifest()
        self.assert_invalid(self.files.validate(), "case-insensitive path collisions")

    def test_manifest_inventory_is_exhaustive(self) -> None:
        """Reject both unlisted installed files and listed missing files."""
        original = list(self.files.manifest["files"])
        self.files.manifest["files"] = original[1:]
        self.files.save_manifest()
        self.assert_invalid(self.files.validate(), "exactly match")
        self.files.manifest["files"] = original + [{
            "path": f"runtime/app/{self.files.version}/editor/assets/missing.js",
            "sha256": "0" * 64,
        }]
        self.files.save_manifest()
        self.assert_invalid(self.files.validate(), "exactly match")

    def test_manifest_cannot_hash_itself_or_add_entry_fields(self) -> None:
        """Keep the approved schema finite and avoid a self-referential digest."""
        self.files.manifest["files"].append({"path": VALIDATOR.MANIFEST_PATH, "sha256": "0" * 64})
        self.files.save_manifest()
        self.assert_invalid(self.files.validate(), "self-referential")
        self.files.refresh_manifest()
        self.files.manifest["files"][0]["extra"] = "ignored"
        self.files.save_manifest()
        self.assert_invalid(self.files.validate(), "only path and sha256")

    def test_wrong_or_malformed_hash_is_rejected(self) -> None:
        """Detect modified content and malformed digests without trusting filenames alone."""
        self.files.write(f"runtime/app/{self.files.version}/libcef.dll", b"Changed inert library fixture.")
        self.assert_invalid(self.files.validate(), "SHA-256 digest")
        self.files.refresh_manifest()
        self.files.manifest["files"][0]["sha256"] = "short"
        self.files.save_manifest()
        self.assert_invalid(self.files.validate(), "64 hexadecimal")

    def test_plain_text_executable_and_wrong_architecture_are_rejected(self) -> None:
        """Do not accept an ordinary placeholder renamed to EXE or a basic x86 image."""
        path = self.files.root / "StudyDesk.exe"
        path.write_text("This is an inert text marker, not an executable.", encoding="utf-8")
        self.files.refresh_manifest()
        self.assert_invalid(self.files.validate(), "basic PE header")
        content = bytearray(PackageFixture.pe())
        content[132:134] = b"\x4c\x01"
        path.write_bytes(content)
        self.files.refresh_manifest()
        self.assert_invalid(self.files.validate(), "not an x64")

    def test_empty_assets_and_oversized_manifest_are_rejected(self) -> None:
        """Bound package parsing and reject zero-length files."""
        asset = self.files.app / "editor" / "assets" / "index-test.css"
        asset.write_bytes(b"")
        self.files.refresh_manifest()
        self.assert_invalid(self.files.validate(), "empty")
        asset.write_bytes(b"Inert stylesheet.")
        self.files.refresh_manifest()
        with mock.patch.object(VALIDATOR, "MAX_MANIFEST_BYTES", 20):
            self.assert_invalid(self.files.validate(), "manifest exceeds")

    def test_file_count_directory_count_and_size_limits_are_enforced(self) -> None:
        """Exercise finite scan bounds without allocating giant files."""
        limits = (("MAX_FILES", 3), ("MAX_DIRECTORIES", 2), ("MAX_FILE_BYTES", 100), ("MAX_TOTAL_BYTES", 300))
        for constant, value in limits:
            with self.subTest(constant=constant):
                with mock.patch.object(VALIDATOR, constant, value):
                    self.assert_invalid(self.files.validate())

    def test_all_retained_versions_must_be_complete(self) -> None:
        """Check rollback candidates rather than validating only the currently selected version."""
        previous = self.files.app.parent / "0.0.9"
        shutil.copytree(self.files.app, previous)
        self.files.refresh_manifest()
        self.assertTrue(self.files.validate()["valid"])
        (previous / "libcef.dll").unlink()
        self.files.refresh_manifest()
        self.assert_invalid(self.files.validate(), "0.0.9")

    def test_hard_links_are_rejected_without_touching_outside_data(self) -> None:
        """Reject a file alias to data outside staging and leave the target unchanged."""
        outside = self.parent / "outside.txt"
        outside.write_bytes(b"Outside marker.")
        target = self.files.app / "editor" / "assets" / "linked.css"
        os.link(outside, target)
        self.assert_invalid(self.files.validate(), "Hard-linked")
        self.assertEqual(b"Outside marker.", outside.read_bytes())

    def test_symbolic_links_and_linked_root_are_rejected(self) -> None:
        """Verify actual links when supported, without using a link as a deletion or execution target."""
        outside = self.parent / "outside.txt"
        outside.write_bytes(b"Outside marker.")
        link = self.files.app / "editor" / "assets" / "linked.css"
        try:
            os.symlink(outside, link)
        except OSError as error:
            if os.name == "nt" and getattr(error, "winerror", None) == 1314:
                self.skipTest("Windows symbolic-link permission is unavailable; reparse-flag test still runs.")
            raise
        self.assert_invalid(self.files.validate(), "Reparse points")
        link.unlink()
        root_link = self.parent / "package-link"
        os.symlink(self.files.root, root_link, target_is_directory=True)
        self.assert_invalid(VALIDATOR.validate_package(root_link, "development"), "ancestors")
        self.assertEqual(b"Outside marker.", outside.read_bytes())

    def test_windows_junction_flag_is_rejected_before_descending(self) -> None:
        """Cover any Windows reparse kind even when symlink creation is unavailable on a test machine."""
        self.assertTrue(VALIDATOR._is_reparse(SimpleNamespace(st_mode=0o040700, st_file_attributes=0x400)))
        self.assertFalse(VALIDATOR._is_reparse(SimpleNamespace(st_mode=0o040700, st_file_attributes=0)))

    def test_unreadable_input_is_reported_and_relative_roots_are_rejected(self) -> None:
        """Return failure for missing roots and propagated file errors instead of reporting success."""
        self.assert_invalid(VALIDATOR.validate_package(self.parent / "missing", "development"))
        self.assert_invalid(VALIDATOR.validate_package(Path("relative"), "development"), "absolute")
        with mock.patch.object(VALIDATOR, "_hash_file", side_effect=PermissionError("Synthetic read failure.")):
            self.assert_invalid(self.files.validate(), "Synthetic read failure")

    def test_validation_changes_no_package_bytes_names_or_write_timestamps(self) -> None:
        """Prove read-only behavior on a valid package and its complete manifest."""
        paths = [path for path in self.files.root.rglob("*") if path.is_file()]
        before = {
            path.relative_to(self.files.root).as_posix(): (path.read_bytes(), path.stat().st_mtime_ns)
            for path in paths
        }
        self.assertTrue(self.files.validate()["valid"])
        after = {path.relative_to(self.files.root).as_posix(): (path.read_bytes(), path.stat().st_mtime_ns)
                 for path in self.files.root.rglob("*") if path.is_file()}
        self.assertEqual(before, after)

    def test_cli_reports_json_from_unrelated_current_directory(self) -> None:
        """Run only Python validation from a different CWD, never a packaged fixture executable."""
        completed = subprocess.run(
            [sys.executable, "-B", str(VALIDATOR_PATH), "--root", str(self.files.root), "--profile", "development"],
            cwd=self.parent, capture_output=True, text=True, check=False, timeout=20,
        )
        self.assertEqual(0, completed.returncode, completed.stderr)
        self.assertTrue(json.loads(completed.stdout)["valid"])
        self.assertEqual("", completed.stderr)

    def test_cli_failure_and_argument_exit_codes_are_distinct(self) -> None:
        """Verify machine-readable invalid-package output and conventional usage failures."""
        output = io.StringIO()
        with redirect_stdout(output):
            code = VALIDATOR.main(["--root", str(self.parent / "missing"), "--profile", "development"])
        self.assertEqual(1, code)
        self.assertFalse(json.loads(output.getvalue())["valid"])
        with redirect_stdout(io.StringIO()), mock.patch("sys.stderr", new_callable=io.StringIO):
            with self.assertRaises(SystemExit) as raised:
                VALIDATOR.main(["--root", str(self.files.root), "--profile", "unknown"])
        self.assertEqual(2, raised.exception.code)


class StagingTests(unittest.TestCase):
    """Exercise explicit new-output staging using inert publish fixtures only."""

    def setUp(self) -> None:
        """Load the staging tool and create independent synthetic source/output boundaries."""
        self.temporary = tempfile.TemporaryDirectory(prefix="studydesk-staging-tests-")
        self.addCleanup(self.temporary.cleanup)
        self.parent = Path(self.temporary.name).absolute()
        self.files = PackageFixture(self.parent)
        self.output = self.parent / "output"
        spec = importlib.util.spec_from_file_location(
            "studydesk_stage_package", VALIDATOR_PATH.parent / "stage_package.py",
        )
        assert spec is not None and spec.loader is not None
        self.stage = importlib.util.module_from_spec(spec)
        previous = sys.modules.get("validate_package")
        sys.modules["validate_package"] = VALIDATOR
        try:
            spec.loader.exec_module(self.stage)
        finally:
            if previous is None:
                del sys.modules["validate_package"]
            else:
                sys.modules["validate_package"] = previous

    def run_stage(self, **changes) -> dict:
        """Stage a fixture with optional deliberately invalid arguments."""
        arguments = {
            "publish_root": self.files.app, "launcher": self.files.root / "StudyDesk.exe",
            "output": self.output, "version": "0.1.0",
        }
        arguments.update(changes)
        return self.stage.stage_package(**arguments)

    def test_staging_copies_complete_publish_and_preserves_sources(self) -> None:
        """Verify a new package has the exact temporary visible layout and independently valid hashes."""
        before = {path: path.read_bytes() for path in self.files.app.rglob("*") if path.is_file()}
        self.assertTrue(self.run_stage()["valid"])
        self.assertEqual({"README.md", "StudyDesk.exe", "runtime"}, {path.name for path in self.output.iterdir()})
        self.assertTrue(VALIDATOR.validate_package(self.output, "development")["valid"])
        self.assertEqual(before, {path: path.read_bytes() for path in before})
        self.assertFalse((self.output / "Updater.exe").exists())
        self.assertFalse((self.output / "Uninstaller.exe").exists())

    def test_final_layout_requires_and_copies_both_real_tool_inputs(self) -> None:
        """Require explicit executable inputs and preserve the four requested visible filenames."""
        updater = self.parent / "actual-updater.exe"
        uninstaller = self.parent / "actual-uninstaller.exe"
        updater.write_bytes(PackageFixture.pe())
        uninstaller.write_bytes(PackageFixture.pe())
        self.assertTrue(self.run_stage(profile="final", updater=updater, uninstaller=uninstaller)["valid"])
        self.assertEqual(
            {"README.md", "StudyDesk.exe", "Updater.exe", "Uninstaller.exe", "runtime"},
            {path.name for path in self.output.iterdir()},
        )
        self.assertEqual(b"", (self.output / VALIDATOR.LOCK_PATH).read_bytes())
        self.assertTrue(VALIDATOR.validate_package(self.output, "final")["valid"])

    def test_empty_gate_is_the_only_empty_inventory_file(self) -> None:
        """Refuse an empty program file even though the explicit cooperative gate is empty."""
        self.files.write(f"runtime/app/{self.files.version}/StudyDesk.dll", b"")
        self.files.refresh_manifest()
        self.assertFalse(self.files.validate()["valid"])

    def test_missing_gate_cannot_be_hidden_by_a_consistent_inventory(self) -> None:
        """Require the fixed gate even when an altered manifest exhaustively covers all other files."""
        (self.files.root / VALIDATOR.LOCK_PATH).unlink()
        self.files.refresh_manifest()
        self.assertFalse(self.files.validate()["valid"])

    def test_existing_output_is_never_replaced_or_deleted(self) -> None:
        """Keep an unrelated existing directory and its sentinel unchanged."""
        self.output.mkdir()
        sentinel = self.output / "sentinel.txt"
        sentinel.write_bytes(b"Keep this marker.")
        with self.assertRaisesRegex(VALIDATOR.PackageValidationError, "already exists"):
            self.run_stage()
        self.assertEqual(b"Keep this marker.", sentinel.read_bytes())
        self.assertEqual([sentinel], list(self.output.iterdir()))

    def test_source_and_output_overlap_is_rejected(self) -> None:
        """Do not recurse into a newly staged tree inside the source publish."""
        nested = self.files.app / "nested-output"
        with self.assertRaisesRegex(VALIDATOR.PackageValidationError, "overlap"):
            self.run_stage(output=nested)
        self.assertFalse(nested.exists())

    def test_stale_or_incomplete_publish_fails_before_output_creation(self) -> None:
        """Refuse a stale development configuration or missing native asset without partial staging."""
        stale = self.files.app / "StudyDesk.runtimeconfig.dev.json"
        stale.write_text("{}", encoding="utf-8")
        with self.assertRaises(VALIDATOR.PackageValidationError):
            self.run_stage()
        self.assertFalse(self.output.exists())
        stale.unlink()
        (self.files.app / "libcef.dll").unlink()
        with self.assertRaises(VALIDATOR.PackageValidationError):
            self.run_stage()
        self.assertFalse(self.output.exists())

    def test_profile_version_and_absolute_path_requirements_are_explicit(self) -> None:
        """Do not invent final maintenance tools or accept ambiguous path/version arguments."""
        for change in ({"profile": "final"}, {"version": "../outside"}, {"output": Path("relative")}):
            with self.subTest(change=change):
                with self.assertRaises(VALIDATOR.PackageValidationError):
                    self.run_stage(**change)
                self.assertFalse(self.output.exists())

    def test_copy_failure_preserves_only_new_output_for_inspection(self) -> None:
        """Propagate failed copying without repairing or deleting any existing source tree."""
        with mock.patch.object(self.stage.shutil, "copy2", side_effect=OSError("Synthetic copy failure.")):
            with self.assertRaisesRegex(OSError, "Synthetic copy failure"):
                self.run_stage()
        self.assertTrue(self.output.is_dir())
        self.assertTrue((self.files.app / "libcef.dll").is_file())

    def test_source_reparse_point_is_rejected_before_copying(self) -> None:
        """Reject a publish link instead of copying bytes from another location."""
        outside = self.parent / "outside.txt"
        outside.write_bytes(b"Outside marker.")
        linked = self.files.app / "editor" / "assets" / "linked.css"
        os.symlink(outside, linked)
        with self.assertRaisesRegex(VALIDATOR.PackageValidationError, "reparse"):
            self.run_stage()
        self.assertFalse(self.output.exists())
        self.assertEqual(b"Outside marker.", outside.read_bytes())


if __name__ == "__main__":
    unittest.main()
