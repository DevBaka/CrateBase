"""Per-user dependency installer; no global Python/PATH or NI data changes."""
import argparse, hashlib, io, json, os, shutil, subprocess, sys, uuid, zipfile
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
BASE = Path(os.environ['LOCALAPPDATA']) / 'Cratebase'
LAB = BASE / 'traktor-lab'
SCRIPTS = ROOT / 'experiments/TraktorLiveStemsLab/scripts'

RUBBERBAND_SHA256 = 'F2D47FC64DBB42F6CC62EDF7933AC4FA89D8F0EF8B9CF97B6AFC263A7FE05644'
RUBBERBAND_URL = 'https://breakfastquay.com/files/releases/rubberband-4.0.0-gpl-executable-windows.zip'


def install_rubberband():
    folder = BASE / 'tools/rubberband-4.0.0'
    hashes = {'rubberband.exe': 'D26D81E20F48EA33070E638F58BDEB6A61CE7F0946D8F2629F30441CAA2905D1',
              'sndfile.dll': '4E3BD2DE8E1485110EAEBEF8E1239471F73D608773831C323BF528E05645655E'}
    if all((folder / name).is_file() and hashlib.sha256((folder / name).read_bytes()).hexdigest().upper() == digest
           for name, digest in hashes.items()) and (folder / 'COPYING.txt').is_file():
        return
    print('Installiere private Offline-Tempo-Laufzeit (Rubber Band 4.0.0) ...', flush=True)
    with urllib.request.urlopen(RUBBERBAND_URL, timeout=120) as response:
        package = response.read(20000001)
    if len(package) > 20000000 or hashlib.sha256(package).hexdigest().upper() != RUBBERBAND_SHA256:
        raise RuntimeError('Offline-Tempo-Laufzeit: SHA-256-Pruefung fehlgeschlagen')
    folder.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(io.BytesIO(package)) as archive:
        for name in (*hashes, 'COPYING.txt', 'README.txt'):
            # Only exact known entries are extracted; no archive-supplied paths.
            content = archive.read('rubberband-4.0.0-gpl-executable-windows/' + name)
            temporary = folder / (name + '.' + uuid.uuid4().hex + '.partial')
            try:
                temporary.write_bytes(content)
                temporary.replace(folder / name)
            finally:
                temporary.unlink(missing_ok=True)


def run(*args, capture=False):
    result = subprocess.run([str(a) for a in args], check=True, text=True,
                            stdout=subprocess.PIPE if capture else None)
    return result.stdout.strip() if capture else None


def environment(uv, folder, requirements, probe, index=None):
    python = folder / 'Scripts/python.exe'
    stamp = folder / 'cratebase-requirements.json'
    identity = json.dumps([requirements, index])
    healthy = False
    config = folder / 'pyvenv.cfg'
    if python.exists() and config.exists():
        entries=dict(line.split('=',1) for line in config.read_text(encoding='utf-8').splitlines() if '=' in line)
        home=next((value.strip() for key,value in entries.items() if key.strip()=='home'),None)
        # Check before invoking uv's trampoline: pythonw otherwise displays an
        # OS dialog instead of returning useful diagnostics to our installer.
        if home and (Path(home)/'python.exe').is_file():
            try:
                run(python, '-I', '-c', 'import sys, encodings; assert sys.version_info[:2] == (3,11)', capture=True)
                healthy=True
            except (OSError,subprocess.CalledProcessError) as e:
                print(f'Python-Check fehlgeschlagen: {e}', flush=True)
    if not healthy:
        if folder.exists():
            resolved=folder.resolve()
            if resolved.parent not in (LAB.resolve(),(BASE/'bootstrap').resolve()):
                raise RuntimeError('Reparatur ausserhalb verwalteter Laufzeitordner verweigert: '+str(resolved))
            backup=resolved.with_name(resolved.name+'.broken-'+uuid.uuid4().hex)
            print('Repariere Python-Laufzeit; bisherige Dateien gesichert unter '+str(backup),flush=True)
            resolved.rename(backup)
        # Never delete paths obtained from optional environment variables.
        # Path('') is the current working directory, NOT an absent cache.
        # uv repairs/downloads its managed interpreter when creating this venv;
        # other environments can still be using the shared interpreter/cache.
        print(f'Erstelle Python-Umgebung in {folder} ...', flush=True)
        run(uv, '--no-config', 'venv', '--python', '3.11', '--managed-python', folder)
        run(python, '-I', '-c', 'import sys, encodings; assert sys.version_info[:2] == (3,11)', capture=True)
    if stamp.exists() and stamp.read_text() == identity:
        try:
            run(python, '-I', '-c', probe, capture=True)
            return python
        except subprocess.CalledProcessError:
            pass
    command = [uv, '--no-config', 'pip', 'install', '--python', python]
    if index:
        run(*command, '--index-url', index, *requirements[0])
        run(*command, *requirements[1])
    else:
        run(*command, *requirements)
    run(python, '-I', '-c', probe)
    stamp.write_text(identity)
    return python


def choose_backend(requested):
    if requested != 'auto':
        return requested
    query = ('Get-CimInstance Win32_VideoController | '
             'Select-Object -ExpandProperty PNPDeviceID')
    adapters = run('powershell.exe', '-NoProfile', '-Command', query, capture=True).upper()
    if 'VEN_10DE' in adapters:
        return 'cuda'
    if 'VEN_8086' in adapters or 'VEN_1002' in adapters:
        return 'directml'
    return 'cpu'


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--target', choices=['desktop', 'beatport', 'live', 'sync','relay'], required=True)
    parser.add_argument('--backend', choices=['auto', 'cuda', 'directml', 'cpu'], default='auto')
    parser.add_argument('--uv', type=Path, required=True)
    args = parser.parse_args()
    if args.target=='relay':return
    LAB.mkdir(parents=True, exist_ok=True)
    if args.target in ('desktop', 'beatport'):
        python = environment(args.uv, BASE / 'bootstrap/media-python',
                             ['imageio-ffmpeg==0.6.0'], 'import imageio_ffmpeg')
    else:
        requirements = ['psutil==7.2.2']
        probe = 'import psutil, tkinter'
        if args.target == 'live':
            requirements += ['frida==17.24.3', 'numpy==2.4.6', 'soundfile==0.14.0',
                             'ziglang==0.16.0', 'imageio-ffmpeg==0.6.0']
            probe += ', frida, numpy, soundfile, ziglang, imageio_ffmpeg'
        python = environment(args.uv, LAB / 'python', requirements, probe)
    if args.target != 'sync' and not (BASE / 'tools/ffmpeg.exe').exists():
        executable = run(python, '-I', '-c', 'import imageio_ffmpeg; print(imageio_ffmpeg.get_ffmpeg_exe())', capture=True)
        (BASE / 'tools').mkdir(exist_ok=True)
        shutil.copy2(executable, BASE / 'tools/ffmpeg.exe')
    if args.target == 'desktop':
        install_rubberband()
    if args.target != 'live':
        return
    run(python, SCRIPTS / 'setup_portable_profile.py')
    backend = choose_backend(args.backend)
    print('Stem-Backend:', backend, flush=True)
    common = ['demucs==4.0.1', 'numpy==1.26.4', 'soundfile==0.13.1']
    if backend == 'directml':
        wheels = ['torch==2.4.1', 'torchaudio==2.4.1', 'torchvision==0.19.1']
        common += ['torch-directml==0.2.5.dev240914']
        probe = 'import torch, torchaudio, demucs, torch_directml; assert torch_directml.device_count()>0'
        index = 'https://download.pytorch.org/whl/cpu'
    else:
        wheels = ['torch==2.5.1', 'torchaudio==2.5.1']
        probe = 'import torch, torchaudio, demucs'
        if backend == 'cuda':
            probe += '; assert torch.cuda.is_available(), "CUDA-Treiber nicht verfuegbar"'
        index = 'https://download.pytorch.org/whl/' + ('cu124' if backend == 'cuda' else 'cpu')
    inference = environment(args.uv, LAB / (backend + '-python'), [wheels, common], probe, index)
    native = ROOT / 'experiments/TraktorLiveStemsLab/native/live_bridge.c'
    digest = hashlib.sha256(native.read_bytes()).hexdigest()[:16]
    dll = LAB / 'native' / ('live_bridge-' + digest + '.dll')
    dll.parent.mkdir(exist_ok=True)
    if not dll.exists():
        zig = run(python, '-I', '-c', 'import ziglang; from pathlib import Path; print(Path(ziglang.__file__).parent/"zig.exe")', capture=True)
        temporary = dll.with_suffix('.building.dll')
        run(zig, 'cc', '-w', '-O2', '-shared', native, '-o', temporary, '-lkernel32')
        temporary.replace(dll)
    # Validate the actual accelerator before declaring setup complete.
    os.environ['TORCH_HOME'] = str(LAB / 'models')
    # Suppress UserWarnings during backend check (e.g., DirectML fallback warnings)
    try:
        run(inference, '-W', 'ignore::UserWarning', SCRIPTS / 'check_stem_backend.py', '--backend', backend)
    except subprocess.CalledProcessError:
        # If warning suppression fails, try without it
        run(inference, SCRIPTS / 'check_stem_backend.py', '--backend', backend)
    manifest = {'backend': backend, 'inference_python': str(inference), 'native_bridge': str(dll)}
    temporary = LAB / 'runtime-install.partial'
    temporary.write_text(json.dumps(manifest, indent=2), encoding='utf-8')
    temporary.replace(LAB / 'runtime-install.json')
    print('Einrichtung abgeschlossen.', flush=True)


if __name__ == '__main__':
    main()
