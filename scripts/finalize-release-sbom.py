"""Finalize the SPDX SBOM for a Splunk .NET release."""

import argparse
import hashlib
import json
import os
import re
import stat
from pathlib import Path

SPLUNK_PACKAGE = "Splunk.OpenTelemetry.AutoInstrumentation"
UPSTREAM_PACKAGE = "OpenTelemetry.AutoInstrumentation"

VENDORED_PROTOBUF_NET_VERSION = "2.4.9"
VENDORED_PROTOBUF_NET_SOURCE = (
    Path(__file__).resolve().parents[1]
    / "src/Splunk.OpenTelemetry.AutoInstrumentation/Vendors/protobuf-net/WireType.cs"
)
VENDORED_PROTOBUF_NET = {
    "SPDXID": "SPDXRef-Splunk-Vendored-ProtobufNet",
    "name": "protobuf-net",
    "versionInfo": VENDORED_PROTOBUF_NET_VERSION,
    "downloadLocation": (
        "https://github.com/protobuf-net/protobuf-net/archive/"
        "f4bacb1a94c86e2e47de93e1a4627e3c37fd88ed.zip"
    ),
    "filesAnalyzed": False,
    "licenseDeclared": "Apache-2.0",
    "licenseConcluded": "NOASSERTION",
    "copyrightText": "NOASSERTION",
    "sourceInfo": "Vendored source compiled into the Splunk plugin.",
    "externalRefs": [
        {
            "referenceCategory": "PACKAGE-MANAGER",
            "referenceType": "purl",
            "referenceLocator": f"pkg:nuget/protobuf-net@{VENDORED_PROTOBUF_NET_VERSION}",
            "comment": "Corresponding upstream NuGet release for vulnerability matching.",
        }
    ],
}


def read_version(version_file: Path) -> str:
    with version_file.open(encoding="utf-8") as source:
        version = source.readline().strip()
    if not version:
        raise ValueError(f"Missing version in {version_file}")
    return version


def read_objects(document: dict, field: str) -> list[dict]:
    items = document.get(field, [])
    if not isinstance(items, list) or not all(isinstance(item, dict) for item in items):
        raise ValueError(f"Expected an array of objects in {field}")
    return items


def raise_walk_error(error: OSError) -> None:
    raise error


def validate_file_coverage(staged_directory: Path, sbom: dict) -> set[str]:
    sha256_by_path: dict[str, str] = {}
    for entry in read_objects(sbom, "files"):
        name = entry.get("fileName")
        if not isinstance(name, str):
            raise ValueError("Expected an SPDX file name")
        relative_path = name.removeprefix("./")
        for checksum in read_objects(entry, "checksums"):
            if checksum.get("algorithm") != "SHA256":
                continue
            digest = checksum.get("checksumValue")
            if (
                not isinstance(digest, str)
                or re.fullmatch(r"[0-9a-fA-F]{64}", digest) is None
                or digest == "0" * 64
            ):
                raise ValueError(f"Invalid SHA-256 for {json.dumps(relative_path)}")
            digest = digest.lower()
            if sha256_by_path.setdefault(relative_path, digest) != digest:
                raise ValueError(f"Conflicting SHA-256 digests for {json.dumps(relative_path)}")

    directory_paths = {""}
    for directory, _, filenames in os.walk(staged_directory, onerror=raise_walk_error):
        directory_path = Path(directory)
        directory_paths.add(directory_path.relative_to(staged_directory).as_posix())
        for filename in filenames:
            path = directory_path / filename
            if not stat.S_ISREG(path.lstat().st_mode):
                continue
            relative_path = path.relative_to(staged_directory).as_posix()
            if sha256_by_path.pop(relative_path, None) is None:
                raise ValueError(f"Missing SHA-256 for {json.dumps(relative_path)}")

    if sha256_by_path:
        unmatched_path = next(iter(sha256_by_path))
        raise ValueError(f"SHA-256 declared for a path without a staged regular file: {json.dumps(unmatched_path)}")

    return directory_paths


def remove_directory_records(sbom: dict, directory_paths: set[str]) -> None:
    files = sbom["files"]
    directory_ids = {
        entry["SPDXID"]
        for entry in files
        if entry["fileName"].removeprefix("./") in directory_paths
    }
    sbom["files"] = [entry for entry in files if entry["SPDXID"] not in directory_ids]
    sbom["relationships"] = [
        relationship
        for relationship in read_objects(sbom, "relationships")
        if relationship.get("spdxElementId") not in directory_ids
        and relationship.get("relatedSpdxElement") not in directory_ids
    ]


def load_release_sbom(staged_directory: Path, sbom_file: Path) -> tuple[dict, str]:
    with sbom_file.open(encoding="utf-8") as source:
        sbom = json.load(source)
    if not isinstance(sbom, dict) or sbom.get("spdxVersion") != "SPDX-2.3":
        raise ValueError("Expected an SPDX-2.3 JSON document")

    windows_distribution = staged_directory / "splunk-opentelemetry-dotnet-windows.zip"
    upstream_version = read_version(windows_distribution / "VERSION")
    splunk_version = read_version(windows_distribution / "SPLUNK_VERSION")
    packages = read_objects(sbom, "packages")
    for package_name, version in (
        (UPSTREAM_PACKAGE, upstream_version),
        (SPLUNK_PACKAGE, splunk_version),
    ):
        if not any(
            package.get("name") == package_name and package.get("versionInfo") == version
            for package in packages
        ):
            raise ValueError(f"Missing {package_name} {json.dumps(version)}")

    directory_paths = validate_file_coverage(staged_directory, sbom)
    remove_directory_records(sbom, directory_paths)
    return sbom, splunk_version


def record_nuget_archive(staged_directory: Path, sbom: dict, archive: Path, splunk_version: str) -> None:
    expected_name = f"{SPLUNK_PACKAGE}.{splunk_version}.nupkg"
    if archive.name != expected_name:
        raise ValueError(f"Expected NuGet archive {expected_name}, found {archive.name}")

    lock_files = sorted(staged_directory.glob("nuget-dependencies/*/packages.lock.json"))
    if not lock_files:
        raise ValueError("Missing staged NuGet lockfiles")

    files = sbom["files"]
    relationships = sbom["relationships"]
    release_packages = [
        package
        for package in sbom["packages"]
        if package.get("name") == SPLUNK_PACKAGE
        and package.get("versionInfo") == splunk_version
    ]
    packages_by_id = {}
    for lock_file in lock_files:
        relative_path = lock_file.relative_to(staged_directory).as_posix()
        lock_file_ids = {
            entry["SPDXID"]
            for entry in files
            if entry["fileName"].removeprefix("./") == relative_path
        }
        package_ids = {
            relationship.get("spdxElementId")
            for relationship in relationships
            if relationship.get("relatedSpdxElement") in lock_file_ids
        }
        packages = [package for package in release_packages if package["SPDXID"] in package_ids]
        if len(packages) != 1:
            raise ValueError(f"Expected one package entry for {relative_path}, found {len(packages)}")
        package = packages[0]
        package_id = package["SPDXID"]
        if package_id in packages_by_id:
            raise ValueError(f"NuGet lockfiles share a package entry for {relative_path}")
        packages_by_id[package_id] = package

    with archive.open("rb") as source:
        digest = hashlib.file_digest(source, "sha256").hexdigest()
    for package in packages_by_id.values():
        package["packageFileName"] = archive.name
        package["checksums"] = [
            checksum
            for checksum in read_objects(package, "checksums")
            if checksum.get("algorithm") != "SHA256"
        ] + [{"algorithm": "SHA256", "checksumValue": digest}]


def validate_vendored_protobuf_version(source_path: Path) -> None:
    match = re.search(
        r"^// Vendored from https://github\.com/protobuf-net/protobuf-net/archive/"
        r"refs/tags/([^/\s]+)\.zip[ \t]*$",
        source_path.read_text(encoding="utf-8"),
        flags=re.MULTILINE,
    )
    if match is None:
        raise ValueError(f"Missing protobuf-net version marker in {source_path}")

    source_version = match.group(1)
    if source_version != VENDORED_PROTOBUF_NET_VERSION:
        raise ValueError(
            f"Expected vendored protobuf-net {VENDORED_PROTOBUF_NET_VERSION} for the SBOM, "
            f"found {source_version} in {source_path}"
        )


def add_vendored_protobuf(sbom: dict, splunk_version: str) -> None:
    validate_vendored_protobuf_version(VENDORED_PROTOBUF_NET_SOURCE)
    packages = sbom["packages"]
    relationships = read_objects(sbom, "relationships")
    sbom["relationships"] = relationships

    vendored_id = VENDORED_PROTOBUF_NET["SPDXID"]
    existing = [package for package in packages if package.get("SPDXID") == vendored_id]
    if existing and existing != [VENDORED_PROTOBUF_NET]:
        raise ValueError(f"Conflicting package entries for {vendored_id}")
    if not existing:
        packages.append(VENDORED_PROTOBUF_NET)

    # Syft reports the NuGet release and DLLs separately. DLL versions include build metadata.
    for package in packages:
        version = package.get("versionInfo")
        if (
            package.get("name") != SPLUNK_PACKAGE
            or not isinstance(version, str)
            or version.partition("+")[0] != splunk_version
        ):
            continue

        package_id = package.get("SPDXID")
        if not isinstance(package_id, str) or not re.fullmatch(
            r"SPDXRef-[A-Za-z0-9.-]+", package_id
        ):
            raise ValueError(f"Invalid SPDX identifier for {SPLUNK_PACKAGE}")
        relationship = {
            "spdxElementId": package_id,
            "relationshipType": "CONTAINS",
            "relatedSpdxElement": vendored_id,
        }
        if relationship not in relationships:
            relationships.append(relationship)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("staged_directory", type=Path)
    parser.add_argument("sbom_file", type=Path)
    parser.add_argument("--output", type=Path, required=True, help="Write the finalized release SBOM")
    parser.add_argument("--nuget-package", type=Path, required=True, help="Record the published NuGet archive")
    args = parser.parse_args()

    try:
        sbom, splunk_version = load_release_sbom(args.staged_directory, args.sbom_file)
        record_nuget_archive(args.staged_directory, sbom, args.nuget_package, splunk_version)
        add_vendored_protobuf(sbom, splunk_version)
        with args.output.open("w", encoding="utf-8", newline="\n") as destination:
            json.dump(sbom, destination, indent=2)
            destination.write("\n")
    except (OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")


if __name__ == "__main__":
    main()
