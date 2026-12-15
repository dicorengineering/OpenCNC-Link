"""Inventory restored NuGet licenses; include actual package license/notice texts when supplied."""
import json
import shutil
import xml.etree.ElementTree as ET
from pathlib import Path

root = Path(__file__).resolve().parent.parent
packages = root / '.tools' / 'nuget'
entries = {}
for assets in (root / 'src').glob('*/obj/project.assets.json'):
    for name, info in json.loads(assets.read_text(encoding='utf-8-sig'))['libraries'].items():
        if info['type'] == 'package':
            entries[name] = info['path']
lines = ['# Third-party dependency notices', '', 'Generated from restored runtime projects. Project code is MIT; dependencies retain their own notices. Test-only and build tools are listed below. No proprietary CNC library or manual is bundled.', '', '| Package | Version | Declared license | Source |', '|---|---|---|---|']
for key, relative in sorted(entries.items(), key=lambda e: e[0].lower()):
    directory = packages / relative
    nuspec = next(directory.glob('*.nuspec'))
    tree = ET.parse(nuspec)
    metadata = next(e for e in tree.getroot() if e.tag.endswith('metadata'))
    values = {e.tag.split('}')[-1]: e for e in metadata}
    license_node = values.get('license')
    license_value = license_node.text if license_node is not None else 'See package license URL'
    source = values.get('projectUrl')
    source = source.text if source is not None else f'https://www.nuget.org/packages/{key.split("/")[0]}'
    package, version = key.split('/')
    lines.append(f'| {package} | {version} | {license_value} | [Upstream]({source}) |')
    target = root / 'licenses' / package
    target.mkdir(parents=True, exist_ok=True)
    shutil.copy2(nuspec, target / nuspec.name)
    if license_node is not None and license_node.attrib.get('type') == 'file':
        path = directory / license_value.replace('\\', '/')
        if path.is_file(): shutil.copy2(path, target / path.name)
    for pattern in ['*LICENSE*', '*License*', '*NOTICE*', '*Notice*', 'COPYING*']:
        for path in directory.glob(pattern):
            if path.is_file(): shutil.copy2(path, target / path.name)
lines += [
    '',
    '## Runtime and build tools',
    '',
    '* .NET 10 and WPF: MIT; self-contained distributions retain Microsoft third-party notices and runtime license files.',
    '* FluentFTP, CommunityToolkit.Mvvm, Serilog and Microsoft libraries: see package metadata and the copied upstream notices in `licenses/`.',
    '* SQLitePCLRaw / SourceGear SQLite native binaries: inspect the exact package notices above; SQLite itself is public domain. This release does not use SQLite encryption or proprietary extensions.',
    '* xUnit 2.9.3 and test adapter: Apache-2.0; Microsoft.NET.Test.Sdk: MIT (test-only).',
    '* pyftpdlib 2.1.0: MIT (test-only, not shipped).',
    '* CPython 3.14.10 Windows x64 embeddable package: Python Software Foundation License and bundled component notices in `Runtimes/LSV2/LICENSE.txt`. [Upstream](https://www.python.org/downloads/release/python-31410/).',
    '* pyLSV2 1.8.0: MIT; license in `Runtimes/LSV2/pylsv2-1.8.0.dist-info/licenses/LICENSE`. [Upstream](https://pypi.org/project/pyLSV2/1.8.0/).',
    '* Notepad++ 8.9.9.1: GPL version 3 with the upstream clarifications and exceptions. Copyright Don Ho and contributors. The Windows x64 editor executable is unmodified. `Runtimes/NotepadPlusPlus` includes `license.txt` and `npp.8.9.9.1-source.zip` with the corresponding source and build instructions. The OpenCNC editor integration DLL uses GPL-3.0-or-later; its source and build script are in `OpenCncEditor-source`. [Upstream release](https://github.com/notepad-plus-plus/notepad-plus-plus/releases/tag/v8.9.9.1).',
    '* NSIS 3.13 compiler distributed by NSIS-Tool 3.13.0: zlib/libpng, with component licenses in its COPYING file. Installer uses zlib compression. NSIS is a build tool; its installer stub retains the upstream license in `licenses/NSIS`.',
    '',
    'Review the inventory when upgrading dependencies. No claim of an independent legal audit is made.',
    '',
    'FANUC FOCAS2 is proprietary to FANUC Corporation. The public installer’s FANUC component verifies or downloads the signed runtime during setup. See the [native CNC setup guide](docs/native-cnc.md) for runtime provenance and licensed offline builds.',
]
(root / 'THIRD-PARTY-NOTICES.md').write_text('\n'.join(lines) + '\n', encoding='utf-8')
