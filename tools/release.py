#!/usr/bin/env python3
"""Bir uygulamanın sürümünü derler, Windows paketini hazırlar ve doğrular.

Python 3.10+ standart kitaplığı. Kaynaklar ve sürüm numarası Kaynak/ altında.
Komutsuz kullanım: .NET dahil. --shared: makinedeki .NET 10 kullanılır.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / 'Kaynak'
APP = next(p.stem for p in SRC.glob('*.sln'))
PROJECT = SRC / APP / f'{APP}.csproj'
VERSION = ET.parse(PROJECT).findtext('.//Version')
if APP not in ('Dize', 'Luma', 'Orbit') or not re.fullmatch(r'\d+\.\d+\.\d+', VERSION or ''):
    raise ValueError('Proje veya sürüm numarası geçersiz.')
ARCHIVE = f'{APP}-v{VERSION}-Windows-x64.zip'
PROGRAM = f'{APP}.exe'
CHECKSUMS = 'SHA256SUMS.txt'


def require(ok: bool, message: str):
    if not ok:
        raise ValueError(message)


def digest(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def check_project():
    manifest = ET.parse(PROJECT.parent / 'app.manifest')
    require(manifest.find('{*}assemblyIdentity').get('version') == VERSION + '.0', 'Manifest sürümü farklı.')
    if APP == 'Dize':
        for file in ('package.json', 'package-lock.json'):
            meta = json.loads((SRC / 'Arayuz' / file).read_text(encoding='utf-8-sig'))
            require(meta['version'] == VERSION, f'{file} sürümü farklı.')


def command(args: list[str], cwd: Path):
    exe = shutil.which(args[0])
    if not exe:
        raise FileNotFoundError(f'Gerekli program bulunamadı: {args[0]}')
    subprocess.run([exe, *args[1:]], cwd=cwd, check=True)


def publish(where: Path, shared: bool, ui: bool) -> Path:
    check_project()
    if ui:
        require(APP == 'Dize', '--ui yalnızca Dize arayüzü içindir.')
        command(['npm', 'ci', '--ignore-scripts', '--no-audit', '--no-fund'], SRC / 'Arayuz')
        command(['npm', 'run', 'build'], SRC / 'Arayuz')
    args = ['dotnet', 'publish', str(PROJECT), '-c', 'Release', '-p:RuntimeIdentifier=win-x64',
            '-p:RestoreLockedMode=true', '--self-contained', 'false' if shared else 'true', '-o', str(where)]
    if shared:
        args.append('-p:EnableCompressionInSingleFile=false')
    command(args, SRC)
    require({p.name for p in where.iterdir()} == {PROGRAM}, 'Tek EXE bekleniyordu.')
    return where / PROGRAM


def quick_start(shared: bool) -> bytes:
    runtime = ('Bu sürüm [Microsoft .NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0) '
               'gerektirir. Windows için **.NET Desktop Runtime → x64** seçin. SDK kurmanız gerekmez.'
               if shared else 'Bu tek dosyalı sürüme .NET 10 dahildir; ayrıca .NET kurmayın.')
    hint = {
        'Dize': 'Metin ve kod dosyaları için `.txt`, `.md` ve `.json` gibi uzantıları seçebilirsiniz.',
        'Orbit': '3B dosyaları için `.glb`, `.obj` ve `.fbx` gibi uzantıları seçebilirsiniz. ZIP arşivleri listeye eklenmez.',
        'Luma': 'Resim ve videolar için `.jpg`, `.png` ve `.mp4` gibi uzantıları seçebilirsiniz.',
    }[APP]
    extra = ('VLC ve resim çözücüleri pakete dahildir.' if APP == 'Luma' else
             'Güncel [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/#download-section) gerekir. Windows’ta genellikle hazırdır.')
    stars = ('\n## Favoriler\n\nKalbe tıklayın veya `H` tuşuna basın. Liste her değişiklikte '
             '`%LOCALAPPDATA%\\Luma\\Favoriler.txt` dosyasına yazılır. `Ctrl+Shift+H` tüm klasörlerden '
             'favorileri açar. `Ctrl+H` albümü filtreler veya geri döner. **Ayarlar → Klasörü göster** ile '
             'kaydı bulabilirsiniz. Dosyayı yedeklerken kişisel dosya yolları içerdiğini unutmayın.\n' if APP == 'Luma' else '')
    text = f'''# {APP} {VERSION} · Windows x64

1. Arşivin **tümünü** kullanacağınız klasöre çıkarın. ZIP içinden çalıştırmayın.
2. {runtime}
3. {extra}
4. `{PROGRAM}` dosyasını açın. Bu dağıtım dijital imza içermez.

## Varsayılan uygulama

**Ayarlar** (`Ctrl+,`) → **Varsayılan uygulama** → **Windows’ta ayarla**.
{hint} Uygulama yalnızca mevcut kullanıcıya tanıtılır; son seçimi Windows’ta onaylayın.
Pencere doğrudan açılmazsa Windows Ayarları → Uygulamalar → Varsayılan uygulamalar bölümünde adı veya uzantıyı arayın.
EXE’yi taşırsanız aynı adımı yeni konumda tekrarlayın.
{stars}
## Paketin içeriği

- [Kullanım ve kısayollar](BENI%20OKU.txt)
- [Bileşen lisansları ve bildirimleri](Lisanslar/) — dağıtırken bu klasörü koruyun.
- [Dosya özetleri](SHA256SUMS.txt) — PowerShell: `Get-FileHash .\\{PROGRAM} -Algorithm SHA256`.

Kaynak kod, test notları ve yeniden derleme adımları ana proje paketinde bulunur.
'''
    return text.encode('utf-8')


def resources() -> dict[str, bytes]:
    license_dir = ROOT / 'Lisanslar'
    files = {p.relative_to(ROOT).as_posix(): p.read_bytes() for p in sorted(license_dir.rglob('*'))
             if p.is_file() and not p.is_symlink() and not p.name.startswith('.')}
    require('Lisanslar/NET-LICENSE.txt' in files, 'Lisanslar eksik.')
    files['BENI OKU.txt'] = (ROOT / 'BENI OKU.txt').read_bytes()
    return files


def zip_entry(z: zipfile.ZipFile, name: str, data: bytes):
    # Sabit zaman ve sıralama aynı girdiyle aynı paket özetini verir.
    entry = zipfile.ZipInfo(name, (2026, 12, 12, 0, 0, 0))
    entry.create_system = 3
    entry.external_attr = 0o100644 << 16
    z.writestr(entry, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=8)


def is_shared(exe: bytes) -> bool:
    require(exe[:2] == b'MZ', 'EXE başlığı geçersiz.')
    pos = struct.unpack_from('<I', exe, 60)[0]
    require(exe[pos:pos+6] == b'PE\0\0\x64\x86' and struct.unpack_from('<H', exe, pos+92)[0] == 2,
            'Windows x64 grafik uygulaması bekleniyordu.')
    require((APP+'.dll').encode() in exe[-100000:] and VERSION.encode('utf-16le') in exe,
            'Proje veya EXE sürümü uyuşmuyor.')
    return b'System.Private.CoreLib.dll' not in exe[-100000:]


def package(exe: Path, output: Path, shared: bool):
    files = resources()
    files['README.md'] = quick_start(shared)
    files[PROGRAM] = exe.read_bytes()
    require(is_shared(files[PROGRAM]) == shared, 'Çalışma zamanı türü beklenenden farklı.')
    files[CHECKSUMS] = ''.join(f'{digest(files[k])}  {k}\n' for k in sorted(files)).encode('utf-8')
    with zipfile.ZipFile(output / ARCHIVE, 'x') as z:
        for name, data in sorted(files.items()):
            zip_entry(z, name, data)
    (output / CHECKSUMS).write_bytes(f'{digest((output/ARCHIVE).read_bytes())}  {ARCHIVE}\n'.encode())


def verify(output: Path):
    check_project()
    archive = output / ARCHIVE
    expected = f'{digest(archive.read_bytes())}  {ARCHIVE}\n'
    require((output/CHECKSUMS).read_text(encoding='utf-8') == expected, 'ZIP özeti farklı.')
    docs = resources()
    with zipfile.ZipFile(archive) as z:
        names = z.namelist()
        require(len(set(names)) == len(names) and set(names) == set(docs) | {PROGRAM, 'README.md', CHECKSUMS},
                'Paket dosya listesi farklı.')
        checks = []
        shared = is_shared(z.read(PROGRAM))
        for name in sorted(names):
            data = z.read(name)
            if name in docs:
                require(data == docs[name], name + ' farklı.')
            if name == 'README.md':
                require(quick_start(shared) == data, 'Başlangıç notu farklı.')
            if name != CHECKSUMS:
                checks.append(f'{digest(data)}  {name}\n')
        require(z.read(CHECKSUMS) == ''.join(checks).encode('utf-8'), 'Paket içi özetler farklı.')
        print(f'{ARCHIVE}: {len(names)} dosya, {"ortak .NET" if shared else ".NET dahil"} · OK')


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument('--verify', action='store_true', help='Yalnızca hazır sürümü kontrol et')
    cli.add_argument('--out', type=Path, help='Çıktı veya doğrulama klasörü')
    cli.add_argument('--shared', action='store_true', help='Makinede .NET 10 gerektiren küçük sürüm')
    cli.add_argument('--ui', action='store_true', help='Önce Dize HTML arayüzünü üret')
    cli.add_argument('--replace', action='store_true', help='Var olan ZIP ve özetini değiştir')
    opt = cli.parse_args()
    if opt.verify:
        require(not (opt.ui or opt.shared or opt.replace), '--verify derleme seçenekleriyle birlikte kullanılamaz.')
        verify(opt.out or (ROOT/'releases'/('v'+VERSION)))
        return
    out = (opt.out or ROOT/'Yayin'/('ortak' if opt.shared else 'tam')).resolve()
    out.mkdir(exist_ok=True, parents=True)
    targets = [out / ARCHIVE, out / CHECKSUMS]
    require(opt.replace or not any(p.exists() for p in targets), 'Çıktı var. Başka --out seçin veya --replace kullanın.')
    with tempfile.TemporaryDirectory(prefix='.hazirla-', dir=out) as temp:
        stage = Path(temp)
        binary = publish(stage/'publish', opt.shared, opt.ui)
        package(binary, stage, opt.shared)
        verify(stage)
        for path in targets:
            os.replace(stage/path.name, path)
    print(out / ARCHIVE)


if __name__ == '__main__':
    try:
        main()
    except (ValueError, OSError, zipfile.BadZipFile, subprocess.CalledProcessError) as exc:
        sys.exit(str(exc))
