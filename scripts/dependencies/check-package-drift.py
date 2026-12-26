#!/usr/bin/env python3
"""Fails when a package is behind within its major version, has a newer major out, is deprecated,
or is on an Aspire line Microsoft no longer supports. A package nothing references directly is
checked too when Directory.Packages.props pins its version. Run after `dotnet restore`. Entries in
.package-drift-ignore are skipped until their date: `<package> until YYYY-MM-DD <reason>` skips the
package from every check, `<package>@<major> until YYYY-MM-DD <reason>` only that new major."""
import datetime
import json
import pathlib
import re
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
SOLUTION = "StarterApp.slnx"
ASPIRE = "Aspire.Hosting.AppHost"


def pinned():
    return set(re.findall(r'<PackageVersion\s+Include="([^"]+)"', (ROOT / "Directory.Packages.props").read_text()))


# CentralPackageTransitivePinningEnabled: a PackageVersion also sets the version of a package nothing references directly,
# and nothing else raises it. A transitive package with no pin moves with the package that brings it.
def listed(flag, *extra):
    out = subprocess.run(
        ["dotnet", "list", SOLUTION, "package", flag, *extra, "--include-transitive", "--format", "json"],
        cwd=ROOT, check=True, capture_output=True, text=True).stdout
    pins = pinned()
    found = {}
    for project in json.loads(out).get("projects", []):
        for framework in project.get("frameworks", []):
            for package in framework.get("transitivePackages", []):
                if package["id"] in pins:
                    found.setdefault(package["id"], package)
            for package in framework.get("topLevelPackages", []):
                found[package["id"]] = package
    return found


def ignored(today):
    path = ROOT / ".package-drift-ignore"
    names, expired = set(), []
    if not path.exists():
        return names, expired
    for line in path.read_text().splitlines():
        line = line.split("#")[0].strip()
        if not line:
            continue
        name, word, until, *reason = line.split()
        if word != "until" or not reason:
            sys.exit(f".package-drift-ignore: '{line}' is not '<package> until YYYY-MM-DD <reason>'")
        if datetime.date.fromisoformat(until) >= today:
            names.add(name)
        else:
            expired.append(f"{name}: its entry in .package-drift-ignore ended on {until}")
    return names, expired


# What `dotnet list` prints in place of latestVersion when no source answers for a package: it is gone, or NuGet did not reply.
def unanswered(package):
    return not package["latestVersion"][:1].isdigit()


def major(version):
    return int(version.split(".")[0])


def dotnet_major():
    return major(json.loads((ROOT / "global.json").read_text())["sdk"]["version"])


# LTS only (owner, 28 November 2026, .github/dependabot.yml): a Microsoft package on the SDK's .NET major is not offered an odd, non-LTS one.
def waits_for_lts(name, pinned, latest):
    return name.startswith("Microsoft.") and major(pinned) == dotnet_major() and major(latest) % 2 == 1


def supported_aspire_major():
    url = f"https://api.nuget.org/v3-flatcontainer/{ASPIRE.lower()}/index.json"
    # curl, because some Python installs on macOS carry no CA bundle.
    index = subprocess.run(["curl", "-fsS", "--max-time", "30", url], check=True, capture_output=True, text=True).stdout
    stable = [v for v in json.loads(index)["versions"] if "-" not in v]
    return max(int(v.split(".")[0]) for v in stable)


def main():
    skip, problems = ignored(datetime.date.today())

    minors, majors = listed("--outdated", "--highest-minor"), listed("--outdated")
    for name in sorted({name for found in (minors, majors) for name, package in found.items() if unanswered(package)} - skip):
        problems.append(f"{name}: NuGet gave no version for it; run the check again, and if it says so twice, see whether the package was withdrawn")

    for name, package in sorted(minors.items()):
        if name not in skip and not unanswered(package):
            problems.append(f"{name}: {package['resolvedVersion']} is behind {package['latestVersion']}")

    for name, package in sorted(majors.items()):
        if unanswered(package):
            continue
        pinned, latest = package["resolvedVersion"], package["latestVersion"]
        if major(latest) <= major(pinned) or name in skip or f"{name}@{major(latest)}" in skip:
            continue
        if not waits_for_lts(name, pinned, latest):
            problems.append(f"{name}: {pinned} has a new major out, {latest}")

    for name, package in sorted(listed("--deprecated").items()):
        if name not in skip:
            reasons = ", ".join(package.get("deprecationReasons", [])) or "deprecated"
            problems.append(f"{name}: {package['resolvedVersion']} is deprecated on NuGet ({reasons})")

    props = (ROOT / "Directory.Packages.props").read_text()
    pinned = props.split(f'Include="{ASPIRE}" Version="')[1].split('"')[0]
    latest_major = supported_aspire_major()
    if major(pinned) < latest_major and "Aspire" not in skip:
        problems.append(f"Aspire: {pinned} is not the supported line; Microsoft supports only the latest release ({latest_major}.x, https://aspire.dev/support/)")

    if problems:
        print("Package drift:\n" + "\n".join(f"- {problem}" for problem in problems))
        print("\nRaise the version in Directory.Packages.props, run `dotnet restore --force-evaluate`, and commit the props file with the lock files. "
              "A package that cannot move yet gets a dated line in .package-drift-ignore, as `<package>@<major>` when only its new major waits. "
              "A pin on a package nothing references directly is removed instead when the package that brings it now asks for a version with the fix.")
        return 1
    print("No package is behind within its major version, on an older major than it need be, deprecated or unsupported.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
