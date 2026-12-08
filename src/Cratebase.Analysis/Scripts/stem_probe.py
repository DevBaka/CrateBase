"""Bounded DJ pre-analysis; keeps energy envelopes, never writes audio beside originals."""
import json, os, sys, time
from pathlib import Path
import numpy as np
import soundfile as sf
import torch
import contextlib
from demucs.pretrained import get_model
from demucs.apply import apply_model

job = json.loads(Path(sys.argv[1]).read_text(encoding='utf-8-sig'))
torch.set_num_threads(4)
device = 'cuda' if torch.cuda.is_available() else 'cpu'
if device == 'cuda':
    free, total = torch.cuda.mem_get_info()
    if free < 1536 * 1024**2:
        raise RuntimeError('Zu wenig freier GPU-Speicher fuer einen sicheren Stem-Vocalcheck; normale Wiedergabe bleibt aktiv')
started = time.monotonic()
print(json.dumps({'phase': 'model-loading', 'device': device}), flush=True)
model = get_model('htdemucs').to(device).eval()
print(json.dumps({'phase': 'model-ready', 'seconds': time.monotonic()-started}), flush=True)
if list(model.sources) != ['drums', 'bass', 'other', 'vocals']:
    raise RuntimeError('Unexpected stem order')
result = []
for window in job['windows']:
    if 'reuseIndex' in window:
        result.append(result[window['reuseIndex']])
        continue
    if window.get('cached'):
        cached = json.loads(Path(window['cached']).read_text(encoding='utf-8-sig'))
        result.append(cached['Windows'][0] if 'Windows' in cached else cached['windows'][0])
        print(json.dumps({'phase': 'reused-window', 'window': len(result)-1}), flush=True)
        continue
    print(json.dumps({'phase': 'separating', 'window': len(result), 'seconds': time.monotonic()-started}), flush=True)
    audio, rate = sf.read(window['file'], dtype='float32', always_2d=True)
    if rate != 44100 or len(audio) > 44100 * 128 or audio.shape[1] != 2:
        raise ValueError('Probe must be bounded stereo 44.1 kHz audio')
    tensor = torch.from_numpy(audio.T.copy())
    reference = tensor.mean(0)
    mean, std = reference.mean(), reference.std().clamp_min(1e-5)
    precision = torch.autocast('cuda', dtype=torch.float16) if device == 'cuda' else contextlib.nullcontext()
    with torch.no_grad(), precision:
        separated = apply_model(model, ((tensor-mean)/std)[None], device=device,
                                shifts=0, overlap=.1, split=True, segment=4, progress=False)[0]
    separated = separated*std+mean
    drum = separated[0].float().mean(0)[None, None]
    taps = torch.arange(257, device=drum.device, dtype=torch.float32)-128
    kernel = 2*180/rate*torch.sinc(2*180/rate*taps)*torch.hann_window(257, periodic=False, device=drum.device)
    kernel = (kernel/kernel.sum())[None, None]
    filtered = torch.nn.functional.conv1d(drum, kernel, stride=64)
    envelope = torch.nn.functional.avg_pool1d(filtered.square(), 4, stride=4).sqrt().flatten().cpu().numpy()
    # Broadband attacks corroborate the low kick envelope. A sub-bass rebound
    # alone must not become a second/offbeat kick.
    attack = torch.nn.functional.avg_pool1d((drum[:, :, 1:]-drum[:, :, :-1]).square(), 256, stride=256).sqrt().flatten().cpu().numpy()
    attack = np.interp((np.arange(len(envelope))*256+224-128)/256, np.arange(len(attack)), attack)
    separated = separated.cpu().numpy()
    if not np.isfinite(separated).all():
        raise ValueError('Invalid stem samples')
    if window.get('vocalsFile'):
        sf.write(window['vocalsFile'], separated[3].T, rate, subtype='FLOAT')
    hop = 11025  # 250 ms; analysis envelopes, not playback stems
    energy = []
    for start in range(0, len(audio), hop):
        part = separated[:, :, start:start+hop]
        energy.append(np.sqrt(np.mean(part.astype(np.float64)**2, axis=(1, 2))).tolist())
    result.append({'startMs': window['startMs'], 'stepMs': 250, 'energy': energy,
                   'drumStartMs': window['startMs']+224/rate*1000,
                   'drumStepMs': 256/rate*1000, 'drumEnvelope': envelope.tolist(), 'drumAttack': attack.tolist()})
report = {'version': 1, 'model': 'htdemucs', 'device': device,
          'elapsedSeconds': time.monotonic()-started, 'windows': result}
destination = Path(job['report'])
temporary = destination.with_suffix('.partial')
temporary.write_text(json.dumps(report, allow_nan=False), encoding='utf-8')
temporary.replace(destination)
print(json.dumps({'device': device, 'seconds': report['elapsedSeconds']}), flush=True)
