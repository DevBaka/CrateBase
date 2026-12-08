"""Local beat/downbeat evidence. No network calls or source-file mutations at inference time."""
import json, os, sys, time
from pathlib import Path
import numpy as np
import soundfile as sf
import torch
from beat_this.inference import Audio2Frames
from beat_this.model.postprocessor import Postprocessor

job = json.loads(Path(sys.argv[1]).read_text(encoding='utf-8-sig'))
torch.set_num_threads(4)
device = 'cuda' if torch.cuda.is_available() and torch.cuda.mem_get_info()[0] > 1024**3 else 'cpu'
started = time.monotonic()
model_path=job.get('smallModel') if device=='cpu' and Path(job.get('smallModel','')).is_file() else job['model']
model = Audio2Frames(checkpoint_path=model_path, device=device, float16=device == 'cuda')
post = Postprocessor(type='minimal')
results = []
for item in job['files']:
    audio, rate = sf.read(item['audio'], dtype='float32', always_2d=False)
    if rate != 22050 or audio.ndim != 1 or len(audio) > rate*3600:
        raise ValueError('Expected bounded mono 22.05-kHz analysis audio')
    with torch.inference_mode():
        beat_logits, downbeat_logits = model(audio, rate)
        beats, downbeats = post(beat_logits, downbeat_logits)
    bp = torch.sigmoid(beat_logits).cpu().numpy()
    dp = torch.sigmoid(downbeat_logits).cpu().numpy()
    def probabilities(times, values):
        return [float(values[min(len(values)-1, max(0, int(round(t*50))))]) for t in times]
    result = {'version': 1, 'model': 'beat-this-small0' if model_path==job.get('smallModel') else 'beat-this-final0', 'device': device,
              'beatsMs': (np.asarray(beats)*1000).tolist(),
              'downbeatsMs': (np.asarray(downbeats)*1000).tolist(),
              'beatConfidence': probabilities(beats, bp),
              'downbeatConfidence': probabilities(downbeats, dp),
              'durationMs': len(audio)/rate*1000,
              'elapsedSeconds': time.monotonic()-started}
    target=Path(item['report']);temp=target.with_suffix('.partial')
    temp.write_text(json.dumps(result, allow_nan=False),encoding='utf-8');temp.replace(target)
    print(json.dumps({'file':item.get('id'), 'beats':len(beats),'downbeats':len(downbeats),'seconds':result['elapsedSeconds']}),flush=True)
