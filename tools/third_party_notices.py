"""Writes src/LinkManager2/Assets/ThirdPartyNotices.txt, which the app shows in Settings > About > Licenses.

Run it after changing a package, once the app has been restored:

    uv run tools/third_party_notices.py

It lists the packages whose files go with the app, from obj/project.assets.json, and takes the license texts from
GitHub with `gh`. A package missing from COMPONENTS stops it: look up its license and copyright line in its repository.
"""

import json
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent / "src" / "LinkManager2"

MICROSOFT = "Copyright (c) Microsoft Corporation. All rights reserved."
DOTNET = "Copyright (c) .NET Foundation and Contributors"
SOURCEGEAR = "Copyright 2014-2026 SourceGear, LLC"

# The start of the package names, what they are part of, its license and its copyright line.
COMPONENTS = [
    ("Supabase", "supabase-csharp", "MIT", "Copyright (c) 2020 Joseph Schultz"),
    ("H.", "H.NotifyIcon", "MIT", "Copyright (c) 2020 havendv"),
    ("Velopack", "Velopack", "MIT", "Copyright (c) 2021 Caelan Sayler\nCopyright (c) 2024 Velopack Ltd."),
    ("BirdMessenger", "BirdMessenger", "MIT", "Copyright (c) 2018 Bruce Tian"),
    ("MimeMapping", "MimeMapping", "MIT", "Copyright (c) 2016 Matthew Little"),
    ("Websocket.Client", "Websocket.Client", "MIT", "Copyright (c) 2020 Mariusz Kotas"),
    ("System.Reactive", "Reactive Extensions for .NET", "MIT", DOTNET),
    ("System.", ".NET", "MIT", DOTNET),
    ("Microsoft.Bcl", ".NET", "MIT", DOTNET),
    ("Microsoft.Data.Sqlite", "Microsoft.Data.Sqlite", "MIT", DOTNET),
    ("Microsoft.IO.RecyclableMemoryStream", "RecyclableMemoryStream", "MIT", MICROSOFT),
    ("SQLitePCLRaw", "SQLitePCLRaw", "Apache-2.0", SOURCEGEAR),
    ("SQLite", "SQLite", "Public domain: https://sqlite.org/copyright.html", ""),
    ("Microsoft.Web.WebView2", "Microsoft Edge WebView2 SDK", "BSD-3-Clause", MICROSOFT),
    (
        "Microsoft.Windows",
        "Windows App SDK",
        "Microsoft Software License Terms: https://github.com/microsoft/WindowsAppSDK/blob/main/LICENSE",
        MICROSOFT,
    ),
]


def shipped() -> list[str]:
    """The packages with files that go with the app."""
    assets = json.loads((ROOT / "obj" / "project.assets.json").read_text("utf-8"))
    target = next(value for name, value in assets["targets"].items() if "/" in name)
    return [
        key.split("/")[0]
        for key, value in target.items()
        if value.get("type") == "package"
        and any(not file.endswith("_._") for kind in ("runtime", "native") for file in value.get(kind, {}))
    ]


def component(package: str) -> tuple[str, str, str]:
    for start, name, license_name, notice in COMPONENTS:
        if package.startswith(start):
            return name, license_name, notice
    raise SystemExit(f"{package} is not in COMPONENTS")


def license_text(key: str) -> str:
    command = ["gh", "api", f"licenses/{key}", "--jq", ".body"]
    return subprocess.run(command, capture_output=True, check=True, encoding="utf-8").stdout.strip()


def main() -> None:
    found = {component(package) for package in shipped()} | {component("System.")}
    font = (ROOT / "Assets" / "Fonts" / "JetBrainsMono-OFL.txt").read_text("utf-8").strip()
    parts = ["LinkManager is built on these components, each under its own license."]
    for name, license_name, notice in sorted(found, key=lambda entry: entry[0].lower()):
        parts.append("\n".join(filter(None, [name, license_name, notice])))
    parts.append("JetBrains Mono\nSIL Open Font License 1.1, below")
    for title, text in [
        ("MIT License", license_text("mit").split("\n\n", 2)[2]),
        ("Apache License 2.0", license_text("apache-2.0")),
        ("BSD 3-Clause License", license_text("bsd-3-clause").split("\n\n", 2)[2]),
        ("SIL Open Font License 1.1 (JetBrains Mono)", font),
    ]:
        parts.append(f"{title}\n\n{text}")
    target = ROOT / "Assets" / "ThirdPartyNotices.txt"
    target.write_text("\n\n".join(parts) + "\n", "utf-8", newline="\n")
    print(f"{target}: {len(found) + 1} components")


if __name__ == "__main__":
    main()
